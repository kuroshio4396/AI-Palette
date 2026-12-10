window.__ModuleLoader__.load({
  id:'dsh-ai-palette',
  factory(require) {
    const React = require('react')
    const {createElement:h, useState, useEffect, useRef} = React
    const css = `
    .dpal{--edge:color-mix(in srgb,currentColor 18%,transparent);--wash:color-mix(in srgb,currentColor 5%,transparent);
      height:100%;min-height:0;overflow:auto;padding:22px clamp(14px,3.2vw,46px) 48px;color:inherit;font:14px/1.5 "Segoe UI","Microsoft YaHei",sans-serif}
    .dpal *{box-sizing:border-box}.dpal h1,.dpal h2,.dpal p{margin:0}.dpal h1{font:600 28px/1.3 "Source Han Serif SC",SimSun,serif;letter-spacing:.06em}.dpal h2{font-size:16px}
    .dpal header,.dpal .row,.dpal .tabs,.dpal .controls{display:flex;align-items:center;gap:8px;flex-wrap:wrap}.dpal header{justify-content:space-between;margin-bottom:18px}
    .dpal button,.dpal input{font:inherit;color:inherit}.dpal button{border:1px solid var(--edge);border-radius:6px;background:transparent;padding:6px 11px;cursor:pointer}
    .dpal button:hover,.dpal button[aria-pressed=true]{background:var(--wash);border-color:currentColor}.dpal button:disabled{opacity:.5;cursor:default}
    .dpal .tabs{border-bottom:1px solid var(--edge);gap:18px;margin-bottom:16px}.dpal .tabs button{border:0;border-bottom:2px solid transparent;padding:8px 2px;border-radius:0}
    .dpal .tabs button[aria-pressed=true]{border-color:currentColor;font-weight:650;background:transparent}
    .dpal .controls{margin:12px 0 14px}.dpal input{min-width:150px;flex:1;padding:8px 12px;border:1px solid var(--edge);border-radius:6px;background:var(--wash)}
    .dpal .grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(min(146px,100%),1fr));gap:11px}
    .dpal .tile{display:block;text-align:left;overflow:hidden;padding:0;min-width:0}.dpal .paint{height:64px;display:flex;width:100%}.dpal .paint i{flex:1}
    .dpal .caption{padding:8px 10px;display:grid;gap:3px}.dpal .meta{opacity:.73;font-size:12px;overflow-wrap:anywhere}.dpal .code{font:12px/1.5 Consolas,monospace}
    .dpal .strip{display:flex;align-items:center;gap:12px;justify-content:space-between;margin:14px 0 10px}
    .dpal .detail,.dpal .settings{padding:14px;border:1px solid var(--edge);border-radius:8px;margin:12px 0;background:var(--wash)}
    .dpal .detail{display:grid;grid-template-columns:64px minmax(0,1fr);gap:12px}.dpal .sample{border:1px solid var(--edge);border-radius:5px;min-height:52px}
    .dpal .levels{display:flex;gap:2px;flex-wrap:wrap;margin:7px 0}.dpal .levels button{padding:0 0 2px;border-radius:3px;min-width:22px;overflow:hidden;font:11px Consolas,monospace}
    .dpal .levels i{display:block;height:14px;margin-bottom:2px}.dpal .settings p{margin:5px 0 10px}.dpal .status{margin:8px 0;overflow-wrap:anywhere}
    .dpal :focus-visible{outline:2px solid #4c93b0;outline-offset:2px}.dpal .more{margin-top:12px}
    `
    async function api(route,body,signal) {
      const path='/api/ai-palette'
      const options=body===undefined ? {signal} : {signal,method:'POST',headers:{'content-type':'application/json','x-ai-palette':'1'},body:JSON.stringify(body)}
      const response=await fetch(path+'/'+route,options)
      if(response.status===401 || response.status===403) throw new Error('请从已登录的 DSH 桌面工作区打开调色盘。')
      const data=await response.json()
      if (!response.ok) throw new Error(data.error || '请求失败。')
      return data
    }
    const button=(title,onClick,props={})=>h('button',{type:'button',onClick,...props},title)
    function Panel() {
      const [library,setLibrary]=useState([]), [module,setModule]=useState(0), [family,setFamily]=useState(null)
      const [query,setQuery]=useState(''),[prompt,setPrompt]=useState(''),[ai,setAI]=useState(false)
      const [results,setResults]=useState(null),[limit,setLimit]=useState(40),[status,setStatus]=useState(null)
      const [settings,setSettings]=useState(false),[note,setNote]=useState(''),[busy,setBusy]=useState(false)
      const [testNote,setTestNote]=useState(''),[testing,setTesting]=useState(false)
      const generation=useRef(0), pending=useRef(null)
      const scope=library[module]
      const selected=library.flatMap(p=>p.colors).find(c=>c.id===status?.selected)
      function invalidate() {
        generation.current++;pending.current?.abort();setBusy(false);setNote('');setResults(null);setLimit(40)
      }
      useEffect(()=>{
        let alive=true
        api('library').then(data=>{if(alive)setLibrary(data)}).catch(e=>{if(alive)setNote(e.message)})
        async function refresh(){
          try {const next=await api('status');if(alive)setStatus(next)} catch(e){if(alive)setNote(e.message)}
        }
        refresh()
        const timer=setInterval(()=>{if(!document.hidden)refresh()},2000)
        return ()=>{alive=false;clearInterval(timer);generation.current++;pending.current?.abort()}
      },[])
      useEffect(()=>{
        if (!scope || (!family && (!query.trim() || ai))) return
        const seq=generation.current
        const controller=new AbortController()
        const timer=setTimeout(async()=>{
          try {
            const rows=await api('search',{module:scope.slug,family,query:ai?'':query},controller.signal)
            if(seq===generation.current)setResults(rows)
          } catch(e){if(!controller.signal.aborted && seq===generation.current)setNote(e.message)}
        },100)
        return ()=>{clearTimeout(timer);controller.abort()}
      },[scope,family,query,ai])
      function chooseModule(i){invalidate();setModule(i);setFamily(null);setQuery('')}
      function chooseFamily(f){invalidate();setFamily(f)}
      async function submit() {
        if(!scope || !prompt.trim() || busy)return
        invalidate()
        const seq=generation.current, controller=new AbortController()
        pending.current=controller;setBusy(true);setNote('正在从'+scope.title+'中找色…')
        try {
          const data=await api('recommend',{module:scope.slug,family,query:prompt},controller.signal)
          if(seq===generation.current){setResults(data.matches);setNote(data.label+' · '+data.matches.length+' 项推荐')}
        } catch(e){if(seq===generation.current)setNote(e.message)}
        finally{if(seq===generation.current)setBusy(false)}
      }
      async function action(route,input={}) {
        try {const next=await api(route,input);setStatus(next);setTestNote('')}
        catch(e){setNote(e.message)}
      }
      async function test(){
        setTesting(true);setTestNote('正在测试当前连接…')
        try {const data=await api('test',{});setTestNote(data.label+' · '+data.message)}
        catch(e){setTestNote(e.message)}finally{setTesting(false)}
      }
      async function copy(value) {
        try {await navigator.clipboard.writeText(value);setNote('已复制 '+value)}
        catch {setNote('复制失败，可选中色值后按 Ctrl+C。')}
      }
      function familyTile(f) {
        const group=scope.colors.filter(c=>c.family===f).sort((a,b)=>b.lightness-a.lightness)
        if (!group.length)return null
        const n=Math.min(10,group.length)
        return h('button',{className:'tile',key:f,onClick:()=>chooseFamily(f)},
          h('span',{className:'paint'},Array.from({length:n},(_,i)=>h('i',{key:i,style:{background:group[Math.round(i*(group.length-1)/Math.max(1,n-1))].hex}}))),
          h('span',{className:'caption'},h('b',null,f+'色系'),h('span',{className:'meta'},group.length+' 色')))
      }
      function resultTile(hit) {
        const c=scope.colors.find(item=>item.id===hit.id)
        if (!c)return null
        return h('button',{className:'tile',key:c.id,'aria-pressed':c.id===status?.selected,onClick:()=>action('pick',{id:c.id})},
          h('span',{className:'paint',style:{background:c.hex}}),h('span',{className:'caption'},
          h('b',null,c.name),h('span',{className:'meta'},c.latin),h('span',{className:'code'},c.hex.toUpperCase()),
          h('span',{className:'meta'},hit.reason)))
      }
      return h('section',{className:'dpal','aria-label':'AI调色盘'},
        h('header',null,h('h1',null,'AI调色盘'),h('div',{className:'row'},
          button('悬浮球',()=>action('orb')),button('API 设置',()=>setSettings(!settings),{'aria-expanded':settings}))),
        settings && h('section',{className:'settings'},h('h2',null,'API 设置'),
          h('p',null,'当前服务 · '+(status?.label || '读取中…')),h('div',{className:'row'},
          button('测试连通性',test,{disabled:testing||!status}),button('手动配置…',()=>action('configure'),{disabled:status?.configuring || testing}),
          status?.mode && status.mode!=='host' && button('清除手动配置并恢复 DSH',()=>action('reset'),{disabled:status.configuring||testing})),
          (testNote || status?.dialogError || status?.configuring) && h('p',{role:'status'},testNote || status.dialogError || '请在 Windows 设置窗口中保存或取消。')),
        h('div',{className:'tabs'},library.map((p,i)=>button(p.title+' · '+p.colors.length,()=>chooseModule(i),{key:p.slug,'aria-pressed':i===module}))),
        scope && h('div',{className:'controls'},button(ai?'本地搜索':'AI 找色',()=>{invalidate();setAI(!ai)}),
          h('input',{value:ai?prompt:query,'aria-label':ai?'配色描述':'搜索颜色',placeholder:ai?'描述想要的配色，例如雨后的青绿色':'色名、拼音、罗马音、HEX、RGB、CMYK 或色阶',maxLength:4000,
            onChange:e=>{invalidate();(ai?setPrompt:setQuery)(e.target.value)},onKeyDown:e=>{if(ai&&e.key==='Enter'&&!e.nativeEvent.isComposing)submit()}}),
          ai && button(busy?'取消':'找色',busy?invalidate:submit,{disabled:!busy&&!prompt.trim()}),
          family && button(family+'色系 ×',()=>chooseFamily(null))),
        selected && h('section',{className:'detail'},h('div',{className:'sample',style:{background:selected.hex}}),
          h('div',null,h('div',{className:'row'},h('h2',null,selected.name),h('small',null,selected.latin),button('设计工具…',()=>action('handoff',{id:selected.id}))),
          h('div',{className:'row'},[selected.hex.toUpperCase(),'RGB '+selected.rgb.join(', '),'CMYK '+selected.cmyk.join(', ')].map(v=>button(v,()=>copy(v),{key:v,className:'code'}))),
          h('div',{className:'levels'},Object.entries(selected.shades).map(([level,hex])=>h('button',{key:level,onClick:()=>copy(hex.toUpperCase()),title:level+' · '+hex},h('i',{style:{background:hex}}),level))))),
        note && h('p',{className:'status',role:'status'},note),
        scope && h('div',{className:'strip'},h('h2',null,results===null?'基础色系':family?family+'色系':'候选颜色'),
          results!==null && h('small',null,results.length+' 色')),
        scope && h('div',{className:'grid'},results===null?scope.families.map(familyTile):results.slice(0,limit).map(resultTile)),
        results?.length===0 && h('p',null,'当前范围内没有匹配的颜色。'),
        results?.length>limit && button('显示更多',()=>setLimit(limit+40),{className:'more'}))
    }
    return {inject:['slots','layout'],apply(ctx){
      const slots=ctx.get('slots'),style=document.createElement('style')
      style.textContent=css;document.head.appendChild(style)
      const offs=[
        slots.inject('sidebar.panellist',()=>slots.register({name:'sidebar.panellist',id:'ai-palette',order:8,label:'AI调色盘'},()=>h('span',{'aria-hidden':true},'🎨'))),
        slots.inject('main',()=>slots.register({name:'main',key:'ai-palette'},Panel))]
      ctx.effect(()=>()=>{style.remove();offs.forEach(off=>off?.())},'ai-palette: panel')
    }}
  }
})
