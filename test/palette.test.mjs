import test from 'node:test'
import assert from 'node:assert/strict'
import { mkdtemp, rm, readFile, writeFile } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { createServer } from 'node:http'
import { execFileSync } from 'node:child_process'
import { PaletteBridge } from '../bridge.js'
import { runAI } from '../host.js'
import { handler } from '../index.js'

async function fixture(t) {
  const dir=await mkdtemp(join(tmpdir(),'dsh-palette-test-'))
  const file=join(dir,'manual.bin')
  const bridge=new PaletteBridge(file)
  t.after(async()=>{bridge.close();await rm(dir,{recursive:true,force:true})})
  return {bridge,file}
}
const sample={module:'chinese-colors',family:'白',query:'柔和的白色'}
function llm(output, seen, finish='stop') {
  return {
    listProviders:()=>[{id:'other'},{id:'deepseek-official'}],
    listModels:async provider=>[{provider,id:'host-model'}],
    async *stream(req) {
      seen.push(req)
      yield {type:'reasoning-delta',text:'ignore',index:0}
      yield {type:'text-delta',index:1,text:output}
      yield {type:'block-end',index:1,block:{type:'text',text:output}}
      yield {type:'finish',reason:{kind:finish}}
    }
  }
}
test('local catalog, exact/fuzzy search, shade and module isolation',async t=>{
  const {bridge}=await fixture(t)
  const lib=await bridge.call('library')
  assert.deepEqual(lib.map(m=>m.colors.length),[526,250])
  for(const module of lib) {
    const c=module.colors[0]
    for (const query of [c.name,c.latin,c.hex,c.rgb.join(','),c.cmyk.join(','),'色阶 200 '+c.shades['200']]) {
      const hits=await bridge.call('search',{module:module.slug,query})
      assert.ok(hits.some(h=>h.id===c.id))
      assert.ok(hits.every(h=>module.colors.some(v=>v.id===h.id)))
    }
  }
  assert.equal((await bridge.call('pick',{id:'cn-001'})).selected,'cn-001')
})
test('default host, scoped candidates, drop duplicates and hallucinated IDs',async t=>{
  const {bridge}=await fixture(t), calls=[]
  const {candidates}=await bridge.call('recommend',sample)
  const id=candidates[0].id
  const model=llm(JSON.stringify({matches:[{id},{id},{id:'jp-001'}]}),calls)
  const result=await runAI(bridge,model,'recommend',sample)
  assert.deepEqual(result.matches,[{id,reason:''}])
  assert.equal(calls[0].provider,'deepseek-official')
  assert.ok(candidates.every(c=>c.family==='白' && c.id.startsWith('cn-')))
  assert.doesNotMatch(calls[0].system,/jp-001/)
  assert.equal((await bridge.call('status')).mode,'host')
})
test('host failure never selects a third-party provider',async t=>{
  const {bridge}=await fixture(t),calls=[]
  await assert.rejects(runAI(bridge,llm('partial',calls,'error'),'test',{}),/请求未完成/)
  assert.equal(calls.length,1)
  await assert.rejects(runAI(bridge,{listProviders:()=>[{id:'other'}]},'test',{}),/未提供/)
})
test('saved manual profile survives relaunch, uses own endpoint, reset restores DSH',async t=>{
  const {bridge,file}=await fixture(t)
  let requests=0
  const server=createServer((req,res)=>{
    assert.equal(req.url,'/v1/chat/completions')
    requests++
    req.resume()
    res.writeHead(200,{'content-type':'application/json'})
    res.end(JSON.stringify({choices:[{message:{content:'OK'}}]}))
  })
  await new Promise(resolve=>server.listen(0,'127.0.0.1',resolve))
  t.after(()=>server.close())
  const profile={Active:'自定义',Profiles:{'自定义':{BaseUrl:'http://127.0.0.1:'+server.address().port+'/v1',Key:'',Model:'local-test'}}}
  const env={...process.env,PALETTE_TEST_JSON:JSON.stringify(profile),PALETTE_TEST_PATH:file}
  execFileSync('powershell.exe',['-NoProfile','-NonInteractive','-Command',
    'Add-Type -AssemblyName System.Security; $bytes=[Text.Encoding]::UTF8.GetBytes($env:PALETTE_TEST_JSON);[IO.File]::WriteAllBytes($env:PALETTE_TEST_PATH,[Security.Cryptography.ProtectedData]::Protect($bytes,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser))'],{env,windowsHide:true})
  assert.ok(!(await readFile(file)).includes('local-test'))
  assert.equal((await bridge.call('status')).mode,'manual')
  const calls=[]
  const model=llm('OK',calls)
  assert.equal((await runAI(bridge,model,'test',{})).mode,'manual')
  assert.equal(requests,1);assert.equal(calls.length,0)
  const second=new PaletteBridge(file)
  try{assert.equal((await second.call('status')).mode,'manual')}finally{second.close()}
  await bridge.call('reset')
  assert.equal((await runAI(bridge,model,'test',{})).mode,'host')
  assert.equal(requests,1);assert.equal(calls.length,1)
  await writeFile(file,'corrupt')
  await assert.rejects(runAI(bridge,model,'test',{}))
  assert.equal(calls.length,1)
})
test('settings mutations require a same-origin JSON action',async t=>{
  const {bridge}=await fixture(t), handle=handler(bridge,()=>null)
  const req=new Request('http://localhost/ai-palette/api/reset',{method:'POST',body:'{}',headers:{'sec-fetch-site':'cross-site',origin:'http://example.com','content-type':'application/json','x-ai-palette':'1'}})
  assert.equal((await handle('reset',req)).status,403)
})
