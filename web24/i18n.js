// Translate display strings only. Values, data keys and messages to the game reader stay unchanged.
const uiLanguage = (() => {
  const selector = document.querySelector('#uiLanguage')
  const available = ['zh-CN','zh-TW','en']
  const system = /^zh-(TW|HK|MO|Hant)/i.test(navigator.language) ? 'zh-TW' :
    /^zh/i.test(navigator.language) ? 'zh-CN' : 'en'
  let locale = localStorage.getItem('watchlog.ui')
  if (!available.includes(locale)) locale = system
  const originals = new WeakMap()
  const attrs = ['title','placeholder','aria-label','alt']
  const patterns = {}
  for (const [key,table] of Object.entries(messages)) {
    patterns[key] = new RegExp(Object.keys(table).sort((a,b)=>b.length-a.length).join('|'),'gu')
  }
  function translate(text) {
    if (locale==='zh-CN' || !/[\u3400-\u9fff]/.test(text) || /[A-Za-z]:[\\/]|\\\\|\.(mp4|mkv|webm|csv)\s*$/i.test(text)) return text
    const table=messages[locale]
    if (Object.hasOwn(table,text)) return table[text]
    return text.replace(/[\u3400-\u9fff，。、“”「」；：（）？！]+(?:76)?/gu, part=>{
      if(Object.hasOwn(table,part))return table[part]
      const out=part.replace(patterns[locale],token=>table[token])
      // Unknown names must not be partially translated.
      return locale==='en' && /[\u3400-\u9fff]/.test(out) ? part : out
    })
  }
  function update(node,attr) {
    const current=attr?node.getAttribute(attr):node.data
    if (current===null) return
    const saved=originals.get(node)
    const source=saved?.[attr]?.output===current?saved[attr].source:current
    if(!/[\u3400-\u9fff]/.test(source))return
    const output=translate(source)
    if(output!==current){
      if(attr)node.setAttribute(attr,output)
      else node.data=output
    }
    const cache=saved||{}
    cache[attr]={source,output}
    if(!saved)originals.set(node,cache)
  }
  function visit(node) {
    if(node.nodeType===3){if(node.parentElement&&!node.parentElement.closest('textarea,script,style,svg,#uiLanguage,[translate=no]'))update(node,'');return}
    if(node.nodeType!==1||node.matches('script,style,svg,#uiLanguage,[translate=no]'))return
    for(const attr of attrs)if(node.hasAttribute(attr))update(node,attr)
    if(node.tagName!=='TEXTAREA')for(let el=node.firstChild;el;el=el.nextSibling)visit(el)
  }
  const observer=new MutationObserver(batch=>{
    for(const m of batch){
      if(m.type==='attributes')update(m.target,m.attributeName)
      else if(m.type==='characterData')visit(m.target)
      else for(const n of m.addedNodes)if(n.isConnected)visit(n)
    }
  })
  function apply(){
    observer.disconnect()
    document.documentElement.lang=locale
    selector.value=locale
    selector.title=selector.ariaLabel=({'zh-CN':'界面语言','zh-TW':'介面語言',en:'Interface language'})[locale]
    visit(document.body)
    observer.observe(document.body,{childList:true,subtree:true,characterData:true,attributeFilter:attrs})
    window.chrome.webview.postMessage({cmd:'language',id:locale})
  }
  selector.addEventListener('change',()=>{
    locale=selector.value
    localStorage.setItem('watchlog.ui',locale)
    apply()
  })
  apply()
  return {translate}
})()
