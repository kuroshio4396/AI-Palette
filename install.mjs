import fs from 'node:fs'
import { createHash, randomUUID } from 'node:crypto'
import { homedir } from 'node:os'
import { basename, dirname, join, resolve } from 'node:path'
import { fileURLToPath, pathToFileURL } from 'node:url'
const name = 'dsh-ai-palette'
const src = dirname(fileURLToPath(import.meta.url))
const payload = ['package.json','cordis.patch.yml','index.js','client.js','host.js','bridge.js','native','README.md','install.mjs','install.cmd','test']
const present = path => { try { return fs.lstatSync(path) } catch(e) { if(e.code==='ENOENT') return null; throw e } }
const norm = path => process.platform === 'win32' ? resolve(path).toLowerCase() : resolve(path)
const digest = path => createHash('sha256').update(fs.readFileSync(path)).digest('hex')
function files(root,list) {
  return list.flatMap(n => {
    const p = join(root,n), st = fs.lstatSync(p)
    if (st.isFile()) return [n]
    if (st.isDirectory()) return files(root,fs.readdirSync(p).map(elem=>join(n,elem)))
    throw new Error('不支持的文件类型：'+p)
  })
}
export function install(app,profile,check=false) {
  app=resolve(app); profile=resolve(profile)
  if (!fs.existsSync(join(app,'DeepSeek Harness.exe'))) throw new Error('找不到 DeepSeek Harness.exe：'+app)
  const dest=join(app,'plugins',name), pkg=join(profile,'package.json'), nm=join(profile,'node_modules'), link=join(nm,name)
  const original=fs.readFileSync(pkg,'utf8'), profilePkg=JSON.parse(original.replace(/^\uFEFF/,''))
  if (!Array.isArray(profilePkg.dsh?.profile?.bundles) || !fs.statSync(nm).isDirectory()) throw new Error('desktop profile 不完整。')
  const paths=files(src,payload), dep='link:'+dest.replaceAll('\\','/'), current=profilePkg.dependencies?.[name]
  if (current && current.replaceAll('\\','/').toLowerCase()!==dep.toLowerCase()) throw new Error('已有同名依赖指向别处，未改动：'+current)
  if (present(link) && (!fs.lstatSync(link).isSymbolicLink() || norm(fs.realpathSync(link))!==norm(dest))) throw new Error('同名插件或联接已存在，未改动：'+link)
  const exists=present(dest)
  if (exists && (!exists.isDirectory() || exists.isSymbolicLink() || paths.some(p=>!fs.existsSync(join(dest,p)) || digest(join(dest,p))!==digest(join(src,p))))) throw new Error('目标目录已有不同文件，未覆盖：'+dest)
  const changed=current!==dep || !profilePkg.dsh.profile.bundles.includes(name)
  if (check) return {dest,profile:pkg,files:paths.length,registered:!!(exists && present(link) && !changed)}
  const id=randomUUID(), stage=join(dirname(dest),'.ai-palette-install-'+id), next=pkg+'.palette-'+id+'.tmp'
  let madeLink=false, madeDest=false, backup
  try {
    if (!exists) {
      fs.mkdirSync(dirname(dest),{recursive:true});fs.mkdirSync(stage)
      for(const p of paths){const target=join(stage,p);fs.mkdirSync(dirname(target),{recursive:true});fs.copyFileSync(join(src,p),target,fs.constants.COPYFILE_EXCL)}
      fs.renameSync(stage,dest);madeDest=true
    }
    if(!present(link)){fs.symlinkSync(dest,link,process.platform==='win32'?'junction':'dir');madeLink=true}
    if(norm(fs.realpathSync(link))!==norm(dest)) throw new Error('插件联接验证失败。')
    if(changed) {
      if(fs.readFileSync(pkg,'utf8')!==original) throw new Error('profile 在安装期间发生了变化，请重试。')
      backup=pkg+'.bak-ai-palette-'+id
      fs.copyFileSync(pkg,backup,fs.constants.COPYFILE_EXCL)
      ;(profilePkg.dependencies ||= {})[name]=dep
      if(!profilePkg.dsh.profile.bundles.includes(name)) profilePkg.dsh.profile.bundles.push(name)
      fs.writeFileSync(next,JSON.stringify(profilePkg,null,2)+'\n',{flag:'wx'})
      fs.renameSync(next,pkg)
    }
    return { dest, profile:pkg, files:paths.length, registered:true, backup }
  } catch(e) {
    if(madeLink && fs.lstatSync(link).isSymbolicLink()) fs.unlinkSync(link)
    // Keep the verified package on a registration error; installation can be retried.
    if(madeDest) console.error('插件文件已保留：'+dest)
    throw e
  } finally {
    if(present(next)) fs.unlinkSync(next)
    if(present(stage) && dirname(stage)===dirname(dest) && basename(stage)==='.ai-palette-install-'+id) fs.rmSync(stage,{recursive:true})
  }
}
if(process.argv[1] && pathToFileURL(resolve(process.argv[1])).href===import.meta.url){
  try {
    const args=process.argv.slice(2)
    const value=(k,d)=>args.includes(k)?args[args.indexOf(k)+1]:d
    const result=install(value('--app','F:\\大肥鱼桌面版'),value('--profile',join(process.env.DSH_HOME||join(homedir(),'.dsh'),'profiles','desktop')),args.includes('--check'))
    console.log(JSON.stringify(result,null,2))
    if(!args.includes('--check')) console.log('安装成功。请完全退出并重新打开 DSH，在侧栏选择「AI调色盘」。')
  } catch(e) {console.error('安装失败：'+e.message);process.exitCode=1}
}
