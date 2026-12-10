const hostProviders = ['deepseek-official', 'deepseek-account']

async function target(llm) {
  if (!llm) throw new Error('DSH 的模型服务尚未就绪。')
  const registered = new Set(llm.listProviders().map(p => p.id))
  for (const provider of hostProviders) {
    if (!registered.has(provider)) continue
    const models = await llm.listModels(provider)
    const model = models.find(m => m.provider === provider && m.id && (!m.inputModalities || m.inputModalities.includes('text')))
    if (model) return { provider, model: model.id }
  }
  throw new Error('DSH 未提供可用的内置 DeepSeek 模型。请在 DSH 的模型设置中配置 DeepSeek API 或登录 DeepSeek 账号。')
}

async function hostChat(llm, system, prompt, signal) {
  const route = await target(llm)
  const messages = [{role:'user', content:[{type:'text',text:prompt}]}]
  const request = {...route, system, messages, signal}
  const blocks = new Map()
  let finish
  for await (const chunk of llm.stream(request)) {
    if (chunk.type === 'text-delta') blocks.set(chunk.index,(blocks.get(chunk.index) || '') + chunk.text)
    if (chunk.type === 'block-end' && chunk.block.type === 'text') blocks.set(chunk.index,chunk.block.text)
    if (chunk.type === 'finish') finish = chunk.reason
  }
  if (finish?.kind !== 'stop') {
    const code = String(finish?.failure?.code || finish?.kind || 'INCOMPLETE').replace(/[^A-Za-z0-9_-]/g,'').slice(0,50)
    throw new Error('DSH 内置 DeepSeek 请求未完成（'+code+'）。请检查宿主的模型设置与连接。')
  }
  const text = [...blocks.values()].join('').trim()
  if (!text) throw new Error('DSH 内置 DeepSeek 返回了空文本。')
  return {text,label: 'DSH · '+route.provider+' / '+route.model}
}

export function validMatches(text, candidates) {
  let output
  try { output = JSON.parse(text.trim().replace(/^\x60{3}(?:json)?\s*([\s\S]*?)\s*\x60{3}$/i,'$1')) } catch {}
  if (!Array.isArray(output?.matches)) throw new Error('模型未返回有效的色号列表，请重试。')
  const allowed = new Set(candidates.map(c => c.id))
  const matches = []
  for (const entry of output.matches) {
    if (!allowed.delete(entry?.id)) continue
    matches.push({id:entry.id,reason:typeof entry.reason === 'string' ? entry.reason.trim().slice(0,150) : ''})
    if (matches.length === 24) break
  }
  if (!matches.length && output.matches.length) throw new Error('模型返回的色号均不属于当前色库和色系。')
  return matches
}

export async function runAI(bridge, llm, action, input, signal) {
  const state = await bridge.call(action,input)
  if (state.mode === 'manual') return state
  if (state.mode !== 'host') throw new Error('请检查调色盘 API 设置。')
  const timeout = AbortSignal.timeout(120000)
  const deadline = signal ? AbortSignal.any([signal,timeout]) : timeout
  const test = action === 'test'
  const table = state.candidates.map(c => [c.id,c.name,c.hex,c.family].join('|')).join('\n')
  const instruction = test ? 'Reply briefly.' :
    '从以下传统色色卡按意图选择，默认 4 至 8 项，最多 24 项。只输出 JSON 对象 {"matches":[{"id":"表内ID","reason":"简短中文理由"}]}。无匹配时返回空列表。\nID|色名|HEX|色系\n'+table
  let answer
  try {
    answer = await hostChat(llm,instruction,test ? 'Reply OK.' : input.query,deadline)
  } catch (error) {
    // Only relay plugin-authored diagnostics. Provider exceptions can contain private endpoint data.
    if (/^(DSH |请在 DSH)/.test(error.message)) throw error
    throw new Error(deadline.aborted ? 'DeepSeek 请求超时或已取消。' : 'DSH 内置 DeepSeek 调用失败，请检查宿主模型设置。')
  }
  return test ? {mode:'host',label:answer.label,message:'测试成功，模型已响应。'} :
    {mode:'host',label:answer.label,matches:validMatches(answer.text,state.candidates)}
}
