import { homedir } from 'node:os'
import { join } from 'node:path'
import { PaletteBridge } from './bridge.js'
import { runAI } from './host.js'

export const name = 'ai-palette'
export const inject = ['connection']
const routes = {ping:'GET', library:'GET', status:'GET', search:'POST', pick:'POST', orb:'POST', handoff:'POST',
  configure:'POST', reset:'POST', recommend:'POST', test:'POST'}
const limit = 32 * 1024
function json(data,status=200) {
  return Response.json(data,{status,headers:{'cache-control':'no-store','x-content-type-options':'nosniff'}})
}

export function handler(bridge,getLlm) {
  return async (route,req) => {
    if (!Object.hasOwn(routes,route)) return json({error:'未知接口。'},404)
    if (req.method !== routes[route]) return json({error:'请求方法无效。'},405)
    if (req.headers.get('sec-fetch-site') === 'cross-site') return json({error:'请求来源无效。'},403)
    try {
      let input = {}
      if (req.method === 'POST') {
        if (req.headers.get('x-ai-palette') !== '1' || !req.headers.get('content-type')?.startsWith('application/json')) return json({error:'请求格式无效。'},403)
        const raw = await req.text()
        if (Buffer.byteLength(raw)>limit) return json({error:'输入过长。'},413)
        const data = JSON.parse(raw)
        for (const key of ['module','family','id','query']) if (data[key] != null) {
          if (typeof data[key] !== 'string' || data[key].length > (key === 'query' ? 4000 : 64)) return json({error:'输入无效。'},400)
          input[key] = data[key]
        }
      }
      if (route === 'ping') return json({plugin:name})
      if (route === 'recommend' || route === 'test') return json(await runAI(bridge,getLlm(),route,input,req.signal))
      return json(await bridge.call(route,input))
    } catch (e) {return json({error:e instanceof SyntaxError ? '无效的 JSON。' : e.message || '请求失败。'},e instanceof SyntaxError ? 400 : 422)}
  }
}

export function apply(ctx) {
  const store = join(process.env.DSH_HOME || join(homedir(),'.dsh'),'ai-palette','manual-api.bin')
  const bridge = new PaletteBridge(store)
  const handle = handler(bridge,()=>ctx.get('llm'))
  const connection = ctx.get('connection')
  for (const [route,method] of Object.entries(routes)) {
    connection.fetch.register({
      path:'/api/ai-palette/'+route, methods:[method], requestBody:'buffered',
      fetch:req=>handle(route,req)
    })
  }
  ctx.effect(()=>()=>bridge.close(),'ai-palette: dispose')
}