'use strict';
window.faults=[];window.onerror=(m,f,n)=>faults.push([m,n]);window.onunhandledrejection=e=>faults.push(String(e.reason))
const host=window.chrome.webview, send=(cmd,data={})=>host.postMessage({cmd,...data}), $=s=>document.querySelector(s), $$=s=>Array.from(document.querySelectorAll(s))
const esc=v=>String(v??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c])),ic=k=>IC[k]?.replace("icon icon-tabler","glyph icon-tabler")||'',goBtn=(act,label,icon='',cls='btn',key='')=>`<button type="button" class="${cls}" data-do="${act}" data-key="${esc(key)}">${ic(icon)}${esc(label)}</button>`
const icon=(act,k,alt,key='')=>`<button type="button" class="icon" data-do="${act}" data-key="${esc(key)}" title="${alt}" aria-label="${alt}">${ic(k)}</button>`
const pad=x=>String(x).padStart(2,'0'),dur=n=>{n=Math.max(0,Math.floor(+n||0));return (n>=3600?pad(Math.floor(n/3600))+':':'')+pad(Math.floor(n/60)%60)+':'+pad(n%60)},size=n=>n>=1073741824?(n/1073741824).toFixed(1)+' GB':(n/1048576).toFixed(1)+' MB'
const day=(d=new Date())=>`${d.getFullYear()}-${pad(d.getMonth()+1)}-${pad(d.getDate())}`,now=()=>day()+' '+new Date().toTimeString().slice(0,8)
const date=t=>!t?'':(t.startsWith(day())?'今天':t.slice(5,10).replace('-','/'))+' '+t.slice(11,16)
const line=(k,t)=>`<span class="line">${ic(k)}${esc(t)}</span>`,head=(t,extra='')=>`<div class="head"><h2>${esc(t)}</h2>${extra}</div>`
const sw=(act,on,name,key='')=>`<button role="switch" aria-label="${name}" aria-checked="${on}" data-do="${act}" data-key="${key}" class="switch ${on?'on':''}"></button>`
const blank=(k,h,p,action='')=>`<div class="filler">${ic(k)}<h3>${h}</h3><p>${p}</p>${action}</div>`
const opts=(xs,v)=>xs.map(s=>`<option ${String(v)===String(s)?'selected':''} value="${esc(s)}">${esc(s)}</option>`).join('')
const seg=(key,xs,cur)=>`<div class="segment">${xs.map(x=>goBtn(key,x,'',x===cur?'sel':'',x)).join('')}</div>`
const mapImage=n=>art[n]?'maps/'+art[n]+'.jpg':S?.artUrls?.[n]
const face=name=>S?.artUrls?.[name]&&!art[name]?'<img class="face" src="'+esc(S.artUrls[name])+'" alt="">':art[name]?`<img class="face" src="portraits/${art[name]}.png" alt="">`:ic('user')
let S=null,rows=[],movies=[],route='home',back='home',current='',range='近 30 天',kind='全部',term='',heroFilter='',mapFilter='',resultFilter='全部',order='最近优先',pendingCut=false,dirty=false,scope='场次',flashTimer,clipOnly=false
const labels=['消灭','助攻','死亡','伤害','治疗','减伤'],pages={home:['总览','layout-dashboard'],matches:['对局记录','swords'],stats:['数据分析','chart-line'],videos:['录像库','movie'],clips:['精彩时刻','bolt'],settings:['设置','settings'],player:['回放与剪辑','player-play']}
const one=(id=current)=>movies.find(t=>t.id===id),rec=t=>rows.find(r=>t.folder&&r.folder===t.folder),info=t=>{if(t.ownLabel)return {hero:t.hero,map:t.map};const origin=movies.find(x=>x.kind==='原片'&&x.folder===t.folder);return {hero:rec(t)?.hero||t.hero||origin?.hero,map:rec(t)?.map||t.map||origin?.map}},tape=r=>movies.find(t=>r.folder&&t.folder===r.folder&&t.kind==='原片')
const originals=()=>movies.filter(t=>t.kind==='原片'),clips=()=>movies.filter(t=>t.kind!=='原片'),total=()=>movies.reduce((a,t)=>a+t.size,0)
const norm=n=>Number.isFinite(+n)&&n!==''&&n!=null?Number(n).toLocaleString('zh-CN'):'—',ok=r=>r.result==='胜利',color=r=>ok(r)?'win':r.result==='失败'?'loss':'muted',avg=(a,i)=>{let v=a.map(r=>r.nums[i]).filter(x=>x!==''&&x!=null);return v.length?+(v.reduce((s,x)=>s+Number(x),0)/v.length).toFixed(i<3?1:0):null}
function summary(a){const w=a.filter(ok).length,l=a.filter(r=>r.result==='失败').length,d=a.length-w-l,p=w+l?Math.round(w*1000/(w+l))/10:null;return {w,l,d,p,rate:p===null?'—':p+'%'}}
const inRange=r=>range==='全部'||range==='今天'&&r.time.startsWith(day())||range.startsWith('近')&&r.time>=day(new Date(Date.now()-(range.includes('30')?29:6)*86400000))
const ranges=()=>seg('range',['今天','近 7 天','近 30 天','全部'],range)
function toast(t){clearTimeout(flashTimer);$('#toast').textContent=t;flashTimer=setTimeout(()=>$('#toast').textContent='',3600)}
let shownTools="",shownDisk=""
function status(){
 let state=S.live.includes('抓屏全黑')?S.live:S.paused?'已暂停':S.ending?'正在保存录像':S.starting?'启动录像中':S.recording?'录像中':S.playing?'对局中':S.live.includes('等待')?'等待游戏':S.live
 const toolsKey=JSON.stringify([state,S.info||S.msg,S.recording,S.paused])
 if(shownTools!==toolsKey){
 shownTools=toolsKey
 $('#tools').innerHTML=`<span class="line" title="${esc(S.info||S.msg)}"><i class="dot ${S.recording?'rec':S.paused||state==='等待游戏'?'idle':''}"></i>${esc(state)}</span><div class="divider"></div>${goBtn('pause',S.paused?'继续记录':'暂停记录',S.paused?'player-play':'player-pause','quiet')}${icon('tray','arrow-down','最小化到托盘')}`
 }
 const diskKey=total()+'-'+S.free
 if(diskKey===shownDisk)return
 shownDisk=diskKey
 $('#disk').innerHTML=`<div class="between">${line('database','录像占用')}<b>${size(total())}</b></div><div class="bar"><i style="width:${Math.max(1,100*total()/(total()+S.free*1048576))}%"></i></div><div class="between"><span>可用 ${size(S.free*1048576)}</span>${goBtn('videosDir','','folder-open','textbtn')}</div>`
}
function nav(){
 $('#page').innerHTML=`<h1>${route==='home'?'战绩总览':pages[route][0]}</h1>${route==='home'?`<small>${day().replaceAll('-',' / ')}</small>`:''}`
 $('#nav').innerHTML=Object.entries(pages).filter(([id])=>id!=='player').map(([id,[t,k]])=>`${{home:'<small>战绩中心</small>',videos:'<small>媒体</small>',settings:'<small>偏好</small>'}[id]||''}<button title="${t}" data-do="nav" data-key="${id}" class="${(route==='player'?back:route)===id?'active':''}">${ic(k)}<span>${t}</span>${id==='videos'&&movies.length?`<em>${movies.length}</em>`:''}</button>`).join('')
 status()
}
function cardMetrics(a){
 let q=summary(a),last=a.find(r=>r.rank)?.rank||'—',result=q.w+' 胜 / '+q.l+' 负'+(q.d?' / '+q.d+' 平':'')
 return `<div class="metrics card">${[['swords','比赛场次',a.length,'局'],['trophy','胜率',q.rate,result],['crosshair','场均消灭',norm(avg(a,0)),''],['crown','最近段位',last,'']].map(([k,t,n,u],i)=>`<div class="metric"><div>${ic(k)}${t}</div><b class="data ${i===1&&q.w?'win':''}" ${i===3&&n.length>3?'style="font:600 17px/2 Segoe UI,Microsoft YaHei UI"':''} title="${esc(n)}">${esc(n)}<small>${esc(u)}</small></b></div>`).join('')}</div>`}
function banner(t){
 const {hero,map}=t?info(t):{},cover=hero==='卡西迪'?'cassidy.jpg':t&&map&&mapImage(map)?mapImage(map):t?t.thumb:'tracer.jpg'
 return `<section class="hero card" style="--art:url('${esc(cover)}')"><div class="eyebrow">${t?'最近录像':'守望先锋'}</div><h2>${esc(t?map||hero||'对局回放':'准备就绪')}</h2>${t?`<div class="meta">${hero?line('user',hero):''}${line('calendar',date(t.time))}${line('clock',dur(t.seconds))}</div><div class="actions">${goBtn('play','播放录像','player-play','primary',t.id)}${goBtn('trim','剪辑','scissors','btn',t.id)}</div>${rec(t)?'':`<span class="stamp">${ic('info-circle')} 未关联战绩</span>`}`:`<p class="small">进入游戏即可开始识别。也可以导入已有的记分板截图。</p><div class="actions">${goBtn('image','导入记分板','photo','primary')}${goBtn('nav','录像设置','settings','btn','settings')}</div>`}</section>`
}
function quick(){
 const o=S.options
 return `<section class="box control"><div class="between"><h2>自动录像</h2>${sw('record',S.recordEnabled,'自动录像')}</div><div class="line muted">${ic(S.recordEnabled?'video':'video-off')}${S.paused?'已暂停战绩与录像':S.ending?'正在封装和剪辑':S.starting?'正在启动编码器':S.recordEnabled?S.recording?'正在录制游戏窗口':S.free<5120?'剩余空间不足 5 GB':!S.hasTool?'未找到视频组件':S.playing&&S.info.includes('未开启')?'启动失败，请检查组件':'等待对局开始':'已关闭，仍可记录战绩'}</div><hr><div class="kv">${[['记分板',esc(S.captureNote)],['视频质量',o.height+'p  /  '+o.fps+' FPS'],['音频',[o.audio?o.system?'设备混音':'游戏声音':'',o.mic?'麦克风':''].filter(Boolean).join(' + ')||'静音'],['自动高光',o.clips?(o.only?'只录高光':'整局与高光'):'已关闭']].map(([k,v])=>`<div class="between"><span>${k}</span><b ${k==='记分板'?'id="captureNote"':''}>${v}</b></div>`).join('')}</div>${goBtn('nav','录像设置','adjustments-horizontal','btn','settings')}</section>`}
function matchRow(r){
 let t=tape(r)
 return `<div class="minirow">${face(r.hero)}<button class="grow between" data-do="edit" data-key="${esc(r.time)}" style="text-align:left"><div><strong>${esc(r.map||'地图未识别')}</strong><div class="meta">${esc(r.hero||'未知英雄')} · ${esc(r.queue||"模式未知")} · ${date(r.time)}</div></div><div class="statsPair"><span class="num">${r.nums.slice(0,3).map(norm).join(' / ')}</span><b class="result ${color(r)}">${r.result}</b></div></button>${t?icon('play','player-play','播放录像',t.id):icon('edit','chevron-right','战绩详情',r.time)}</div>`}
function leaders(a,key='hero'){
 const names=[...new Set(a.map(r=>r[key]).filter(Boolean))]
 return names.map(name=>{let q=a.filter(r=>r[key]===name);return {name,n:q.length,...summary(q),avg:avg(q,0)}}).sort((a,b)=>b.n-a.n)}
function rankList(a,key='hero',limit=6){
 const all=leaders(a,key)
 return all.length?all.slice(0,limit).map(h=>`<button class="minirow" data-do="by${key}" data-key="${esc(h.name)}">${key==='hero'?face(h.name):mapImage(h.name)?`<img src="${mapImage(h.name)}" class="face">`:ic('map-pin')}<div class="grow"><div class="between"><b>${esc(h.name)}</b><span>${h.rate}</span></div><div class="bar" style="margin:7px 0;height:4px"><i style="width:${h.p||0}%;background:var(--win)"></i></div><small>${h.n} 局　${h.w} 胜 ${h.l} 负 ${h.d?h.d+' 平':''}</small></div></button>`).join(''):blank('chart-bar','暂无统计','识别到结算后，这里会显示胜率。')}
function liveIdentity(){
 return `<div class="pilot">${face(S.hero)}<div><small>当前英雄</small><h2>${esc(S.hero||'等待英雄识别')}</h2></div></div>
 <div class="arena"><span class="queue">${esc(S.queue||'对局类型待识别')}</span><strong>${esc(S.map||'地图待识别')}</strong><small>${esc(S.rule||'')}</small></div>`
}
function liveSurface(){
 const back=mapImage(S.map)
 return `<section id="live-stats" class="box liveSurface">
 <div class="arenaCover" style="background-image:url('${back||''}')"></div>
 <div class="between"><span class="liveFlag"><i></i> 对局中 <b id="elapsed"></b></span>
 <div class="row"><span class="muted" id="backend">${esc(S.recording?S.info:S.starting?'正在开录':S.recordEnabled?S.info:'仅记录战绩')}</span>${S.recording&&S.options.clips&&eventRule(10).enabled?goBtn('mark',S.hotkey?'标记高光 · F'+S.options.key:'标记高光','bookmark'):''}</div></div>
 <div class="liveIdentity">${liveIdentity()}</div>
 <div class="metrics">${labels.map((l,j)=>`<div class="metric"><div>${l}</div><b class="data">${norm(S.stats?.[j])}</b></div>`).join('')}</div>
 <div id="statsSource" class="muted">${syncText()}</div></section>`
}
function syncText(){return S.stats&&S.statsTime?'记分板更新于 '+S.statsTime+'　·　再次显示记分板时自动刷新':'等待记分板　·　游戏内按 Tab，记分板出现后自动读取六项数据'}
let liveClock
function tickLive(){
 const el=$('#elapsed')
 if(!el||!S?.playing){clearInterval(liveClock);liveClock=null;return}
 const ms=Date.now()-Date.parse(S.started.replace(' ','T'))
 el.textContent=Number.isFinite(ms)?dur(Math.max(0,ms/1000)):''
}
function home(){


 const a=rows.filter(inRange),t=originals()[0]||movies[0],i=t?info(t):{}
 let orphan=t&&!rec(t)&&inRange(t)
 const extra=orphan?`<div class="map-row" style="--map:url('${mapImage(i.map)?mapImage(i.map):esc(t.thumb)}')">${face(i.hero)}<div class="grow"><b>${esc(i.hero||'待确认')}　·　${esc(i.map||'本地录像')}</b><p>${date(t.time)}　未识别到结算</p></div>${goBtn('link','补录战绩','plus','btn',t.id)}</div>`:''
 return `<div class="grid">${S.playing?liveSurface():banner(t)}${quick()}</div><div class="between"><h2>对局概览</h2>${ranges()}</div>${cardMetrics(a)}<div class="grid"><section class="card">${head('最近对局',goBtn('nav','全部记录 →','','textbtn','matches'))}${extra}${a.length?a.slice(0,5).map(matchRow).join(''):orphan?`<div class="compact between"><span class="tip">${ic('info-circle')} 未结算的录像不计入胜率</span>${goBtn('image','导入记分板','photo','textbtn')}</div>`:blank('swords','还没有已结算的对局','可导入截图，或在游戏里查看记分板后等待结算。',goBtn('image','导入记分板','photo'))}</section><section class="card">${head(a.length?'常用英雄':'本地媒体',goBtn('nav',a.length?'查看分析 →':'进入录像库 →','','textbtn',a.length?'stats':'videos'))}${a.length?rankList(a,'hero',4):`<div class="pad kv">${[['video','录像原片',originals().length+' 个'],['scissors','高光与剪辑',clips().length+' 个'],['clock','录像总时长',dur(originals().reduce((s,m)=>s+m.seconds,0))]].map(([k,label,n])=>`<div class="between">${line(k,label)}<strong>${n}</strong></div>`).join('')}</div>`}</section></div>`
}


function filtered(){
 return rows.filter(r=>(resultFilter==='全部'||r.result===resultFilter)&&(!heroFilter||r.hero===heroFilter)&&(!mapFilter||r.map===mapFilter)&&inRange(r)&&[r.map,r.hero,r.memo,r.time,r.rank,uiLanguage.translate(r.map||""),uiLanguage.translate(r.hero||"")].join(' ').toLowerCase().includes(term.toLowerCase()))
}
function matchTable(){
 const a=filtered()
 return a.length?`<div class="card table"><table><thead><tr>${['时间','结果','英雄','地图','消灭 / 助攻 / 死亡','伤害','治疗','减伤','段位变化','录像'].map(h=>'<th>'+h+'</th>').join('')}</tr></thead><tbody>${a.map(r=>`<tr data-do="edit" data-key="${esc(r.time)}"><td>${date(r.time)}${r.edited?' <small>已校对</small>':''}</td><td class="${color(r)}"><b>${esc(r.result)}</b></td><td><div class="row">${face(r.hero)} ${esc(r.hero||'—')}</div></td><td>${esc(r.map||"—")}<div class="muted">${esc(r.queue||"模式未知")}</div></td><td>${r.nums.slice(0,3).map(norm).join(' / ')}</td>${r.nums.slice(3).map(n=>'<td>'+norm(n)+'</td>').join('')}<td>${esc(r.rank||'—')}</td><td>${tape(r)?icon('play','player-play','回看',tape(r).id):'—'}</td></tr>`).join('')}</tbody></table></div><small>共 ${a.length} 场　·　点击一行查看详情或校对</small>`:`<div class="card">${blank('swords',rows.length?'没有符合筛选的战绩':'等待第一场结算',rows.length?'尝试调整时间范围或清空过滤条件。':'对局结束后会自动入账。也可以选择本地记分板截图或手动补录。',rows.length?goBtn('reset','重置筛选','refresh'):goBtn('image','导入记分板','photo'))}</div>`
}
function matches(){
 const filter=(key,n,name)=>`<select aria-label="${name}" id="${key}"><option value="">全部${name}</option>${opts([...new Set(rows.map(r=>r[n]).filter(Boolean))],n==='hero'?heroFilter:mapFilter)}</select>`
 return `<div class="between actions">${ranges()}<div class="actions">${goBtn('export','导出 CSV','download')}${goBtn('image','导入截图','photo')}${goBtn('edit','补录对局','plus','primary')}</div></div><div class="filter"><input id="search" placeholder="地图、英雄或备注" value="${esc(term)}">${seg('result',['全部','胜利','失败','平局'],resultFilter)}${filter('hf','hero','英雄')}${filter('mf','map','地图')}${goBtn('reset','重置','','quiet')}</div><div class="stack" id="list">${matchTable()}</div>`
}
function plot(a){
 if(scope==='段位进度')return rankPlot(a);
 const groups=[...new Set(a.map(r=>r.time.slice(0,10)))].sort().slice(-30).map(k=>{let set=a.filter(r=>r.time.startsWith(k));return {k,n:set.length,...summary(set)}})
 if(!groups.length)return blank('chart-line','暂无比赛数据','完成首场对局或补录战绩后即可查看变化。',goBtn('edit','补录对局','plus'))
 let rate=scope==='胜率',max=rate?100:Math.max(4,...groups.map(g=>g.n)),step=900/groups.length,bar=Math.min(48,step*.56)
 let pts=groups.map((g,i)=>[50+step*(i+.5),200-(rate?g.p||0:g.n)/max*170])
 return `<div class="plot pad"><svg viewBox="0 0 990 236" aria-label="每日${scope}">${[0,1,2,3,4].map(i=>`<line x1="48" y1="${200-i*42.5}" x2="957" y2="${200-i*42.5}" stroke="#343a45" stroke-dasharray="4 5"/><text x="5" y="${204-i*42.5}">${Math.round(max*i/4)}${rate?'%':''}</text>`).join('')}${rate?`<polyline points="${pts.map(p=>p.join(',')).join(' ')}" stroke="#ff9751" fill="none" stroke-width="3"/>`:''}${groups.map((g,i)=>{let [x,y]=pts[i];return `<g><title>${g.k}　${g.w} 胜 ${g.l} 负 ${g.d} 平</title>${rate?`<circle cx="${x}" cy="${y}" r="5" fill="#ff9955"/>`:`<rect x="${x-bar/2}" y="${y}" width="${bar}" height="${200-y}" fill="#ff9555" rx="4"/>`}${i%Math.ceil(groups.length/14)===0?`<text x="${x}" y="225" text-anchor="middle">${g.k.slice(5)}</text><text x="${x}" y="${y-12}" text-anchor="middle">${rate?g.rate:g.n}</text>`:''}</g>`}).join('')}</svg></div>`
}
function daily(a){
 const ds=[...new Set(a.map(r=>r.time.slice(0,10)))].sort().reverse()
 return `<section class="card">${head('每日战绩','<small>点击日期查看对局</small>')}<div class="table sr"><table><thead><tr>${['日期','场次','胜 / 负 / 平','胜率','场均消灭','场均伤害','场均治疗','最后段位'].map(l=>'<th>'+l+'</th>').join('')}</tr></thead><tbody>${ds.map(k=>{const list=a.filter(x=>x.time.startsWith(k)),q=summary(list);return `<tr data-do="byday" data-key="${esc(k)}"><td>${esc(k)}</td><td>${list.length}</td><td>${q.w} / ${q.l} / ${q.d}</td><td>${q.rate}</td><td>${norm(avg(list,0))}</td><td>${norm(avg(list,3))}</td><td>${norm(avg(list,4))}</td><td>${esc(list.find(t=>t.rank)?.rank||'—')}</td></tr>`}).join('')}</tbody></table></div></section>`
}
function rankPlot(a){
 const tiers=['青铜','白银','黄金','白金','钻石','大师','宗师','冠军']
 let data=a.map(r=>{let m=(r.rank||'').replace(/\s/g,'').replace('铂金','白金').match(/(青铜|白银|黄金|白金|钻石|大师|宗师|冠军)([1-5])(\d{1,3})[%％]/)
 if(!m||+m[3]>100)return null;return {y:tiers.indexOf(m[1])*500+(5-Number(m[2]))*100+Number(m[3]),time:r.time,rank:r.rank,name:m[1]+m[2],progress:+m[3]}}).filter(Boolean).slice(0,30).reverse()
 if(!data.length)return blank('crown','未读取到完整段位','需要段位、级别和当前百分比，例如白金 5 21%。')
 let low=Math.min(...data.map(t=>t.y))-20,high=Math.max(...data.map(t=>t.y))+20
 const points=data.map((d,i)=>[80+(data.length===1?410:i*815/(data.length-1)),185-(d.y-low)/(high-low)*149])
 return `<div class="plot pad"><svg viewBox="0 0 990 225">${[44,94,144,194].map(y=>`<line x1="41" x2="945" y1="${y}" y2="${y}" stroke="#393e49" stroke-dasharray="4 5"/>`).join('')}<polyline points="${points.map(p=>p.join(',')).join(' ')}" fill="none" stroke="#ff9453" stroke-width="3"/>${points.map(([x,y],i)=>`<g><title>${esc(data[i].time+' '+data[i].rank)}</title><circle cx="${x}" cy="${y}" r="4" fill="#ffac72"/>${i%Math.ceil(points.length/8)===0?`<text x="${x}" y="${y-14}" text-anchor="middle">${data[i].name} · ${data[i].progress}%</text><text x="${x}" y="218" text-anchor="middle">${esc(date(data[i].time))}</text>`:''}</g>`).join('')}</svg><small>最近 30 场有完整段位的记录，按时间合并展示，未区分职责。</small></div>`
}

function stats(){
 const a=rows.filter(inRange)
 return `<div class="between">${ranges()}<small>按最近识别的英雄统计，平局不计胜率</small></div>${cardMetrics(a)}<section class="card">${head('每日走势',seg('scope',['场次','胜率','段位进度'],scope))}${plot(a)}</section><div class="split"><section class="card">${head('英雄表现')}${rankList(a,'hero',100)}</section><section class="card">${head('地图表现')}${rankList(a,'map',100)}</section></div>${a.length?`${daily(a)}<section class="card">${head('场均表现')}<div class="metrics" style="grid-template-columns:repeat(6,1fr)">${labels.map((l,j)=>`<div class="metric"><div>${l}</div><b class="data">${norm(avg(a,j))}</b></div>`).join('')}</div></section>`:''}`
}
function library(){
 let all=route==='clips'?clips():movies, visible=all.filter(t=>kind==='全部'||t.kind===kind)
 if(order==='最大优先')visible.sort((a,b)=>b.size-a.size)
 return `<div class="between actions">${seg('kind',route==='clips'?['全部','高光','剪辑']:['全部','原片','高光','剪辑'],kind)}<div class="actions">${seg('order',['最近优先','最大优先'],order)}${icon('scan','refresh','重新扫描本地录像')}${goBtn('videosDir','打开目录','folder')}</div></div><div class="meta">${visible.length} 个视频　/　${dur(visible.reduce((a,t)=>a+t.seconds,0))}　/　${size(visible.reduce((a,t)=>a+t.size,0))}</div>${visible.length?`<div class="gallery">${visible.map(t=>{let d=info(t);return `<div class="videoCell"><button class="tile card" data-do="play" data-key="${t.id}"><div class="thumb"><img loading="lazy" alt="" src="${esc(t.thumb)}"><span class="badge">${esc(t.queue?t.kind+" · "+t.queue:t.kind)}</span><span class="stamp">${dur(t.seconds)}</span></div><div class="compact"><h3 class="ellipsis">${esc([d.map,d.hero].filter(Boolean).join(' · ')||t.title)}</h3><div class="meta">${date(t.time)}　${size(t.size)}<span class="grow"></span>${ic('player-play')}</div></div></button>${icon('askRemove','trash','删除录像',t.id)}</div>`}).join('')}</div>`:`<section class="card">${blank('movie','暂无'+(kind==='全部'?'视频':kind),'可在录像设置中开启自动高光，也能打开原片，选取起止点保存剪辑。',originals().length?goBtn('trim','剪辑最近录像','scissors','btn',originals()[0].id):goBtn('nav','录像设置','settings','btn','settings'))}</section>`}`
}
function player(){
 const t=one();if(!t)return blank('video-off','视频不在当前索引中','请重新扫描录像目录。',goBtn('nav','返回录像库','','btn','videos'))
 const {hero,map}=info(t),marks=t.events||[],r=rec(t)
 return `<div class="between">${goBtn('nav','返回','arrow-left','quiet',back)}<div class="row">${goBtn('askRemove','删除','trash','btn danger',t.id)+goBtn('favorite',t.favorite?'已收藏':'收藏','star','btn',t.id)+goBtn('reveal','显示文件','folder','btn',t.id)}${r?goBtn('edit','对局详情','swords','btn',r.time):goBtn('link','补录战绩','plus','btn',t.id)}</div></div><div class="grid"><div class="stack"><section class="card"><div class="film"><video id="movie" controls playsinline preload="auto" poster="${esc(t.thumb)}" src="${esc(t.uri)}"></video></div><div class="compact"><div class="between"><h2>${esc([map,hero].filter(Boolean).join(' · ')||t.title)}</h2><span class="badge">${esc(t.queue?t.kind+" · "+t.queue:t.kind)}</span></div><div class="rail"><div class="meta">${t.time}　 ${size(t.size)}</div><div class="line">${icon('skip','player-skip-back','后退 5 秒','-5')}${icon('skip','player-skip-forward','前进 5 秒','5')}<select id="speed" aria-label="播放速度">${opts(['0.5×','0.75×','1×','1.25×','1.5×','2×'],'1×')}</select></div></div><div class="timeline" id="strip" title="点击缩略图跳转"></div><div class="jump"><input type="range" aria-label="跳转" id="seek" step=".05" min="0" max="${t.seconds}" value="0">${marks.map(m=>`<button data-do="jump" data-key="${m.Item1}" title="${esc(m.Item2)}" style="left:${Math.min(100,m.Item1/t.seconds*100)}%"></button>`).join('')}</div><div class="between" style="margin-top:12px"><small id="timer">00:00 / ${dur(t.seconds)}</small><small>空格播放　← → 快进退</small></div></div></section></div>
 <div class="stack"><section class="box clipbox"><h2 class="row">${ic('scissors')} 快速剪辑</h2><p style="font-size:12px;margin:9px 0 14px">拖动播放进度后设置起点和终点，或直接输入秒数。</p>${['起点','终点'].map((l,i)=>`<div class="rail"><span>${l}</span><input aria-label="${l}秒" type="number" min="0" max="${t.seconds}" step="0.1" id="c${i}" value="${i?Math.min(30,t.seconds):0}">${goBtn('point','设为当前','','btn',i)}</div>`).join('')}<div class="between" style="margin:20px 0">${goBtn('preview','预览','player-play','textbtn')}<small id="length"></small></div><div id="cut">${goBtn('cut',pendingCut?'正在导出…':'保存新片段','device-floppy','primary')}</div><small style="display:block;margin-top:12px">保留原片。无损剪辑起点可能稍早于选定时间。</small></section><section class="box"><h3>事件时间线　<small>${marks.length}</small></h3><div class="sr">${marks.length?marks.map(m=>`<button class="mark" data-do="jump" data-key="${m.Item1}"><small>${dur(m.Item1)}</small>${esc(m.Item2)}</button>`).join(''):'<p style="margin-top:12px;font-size:13px">这段录像没有事件标记，可自行剪辑。</p>'}</div></section></div></div>`
}
let previewEnd=null;const strips={};function paintStrip(){let p=$("#strip");if(!p||!one())return;p.innerHTML=(strips[current]||[]).map(src=>`<img alt="" src="${src}">`).join("")+`<i class="range"></i><i class="cursor"></i>`;lengthText();$('#movie')?.ontimeupdate?.();p.onclick=e=>{$("#movie").currentTime=e.offsetX/p.clientWidth*one().seconds;previewEnd=null}}
function lengthText(){
 let sel=$("#strip .range");if(sel&&one()){let total=one().seconds;sel.style.left=Math.max(0,Number($("#c0").value)*100/total)+"%";sel.style.right=Math.max(0,100-Number($("#c1").value)*100/total)+"%"}
 const n=+$('#c1').value-Number($('#c0').value);$('#length').textContent=n>0?('片段 '+n.toFixed(1)+' 秒'):'终点须晚于起点'
}
function setupVideo(autoplay){
 let v=$('#movie');if(!v)return
 previewEnd=null;paintStrip();if(!strips[current])send("film",{id:current})
 v.onerror=()=>toast('视频无法在应用内播放，可点击“显示文件”检查原片。')
 const seek=$('#seek'),timer=$('#timer'),strip=$('#strip')
 let target=null,scheduled=0,lastTime='',callback=0,stripWidth=strip.clientWidth
 const resize=new ResizeObserver(()=>{stripWidth=strip.clientWidth;draw()})
 function draw(){
  if(!v.isConnected)return
  const time=target??v.currentTime,length=Number.isFinite(v.duration)&&v.duration>0?v.duration:Number(seek.max)
  if(!length)return
  if(target===null&&Math.abs(+seek.value-time)>.024)seek.value=time
  const text=dur(time)+' / '+dur(length)
  if(lastTime!==text){lastTime=text;timer.textContent=text}
  const cursor=strip.querySelector('.cursor')
  if(cursor)cursor.style.transform='translateX('+Math.min(1,time/length)*stripWidth+'px)'
  if(previewEnd!==null&&time>=previewEnd){previewEnd=null;v.pause()}
 }
 // Collapse all drag events in one display frame into the last seek position.
 function commitSeek(){
  if(scheduled)cancelAnimationFrame(scheduled)
  scheduled=0
  if(target===null||!v.isConnected)return
  v.currentTime=target;target=null
 }
 seek.oninput=()=>{previewEnd=null;target=+seek.value;draw();if(!scheduled)scheduled=requestAnimationFrame(commitSeek)}
 seek.onchange=commitSeek
 function follow(){
  callback=0
  if(!v.isConnected||v.paused||v.ended)return
  draw()
  if(v.requestVideoFrameCallback&&!v.paused)callback=v.requestVideoFrameCallback(follow)
 }
 v.onplaying=()=>{if(!callback)follow()}
 v.onpause=()=>{if(callback)v.cancelVideoFrameCallback(callback);callback=0;draw()}
 v.onloadedmetadata=()=>{if(Number.isFinite(v.duration))seek.max=v.duration;draw()}
 v.ontimeupdate=draw
 v.onseeked=()=>{if(previewEnd!==null&&v.currentTime>previewEnd+.1)previewEnd=null;draw()}
 resize.observe(strip)
 releasePlayer=()=>{
  if(callback)v.cancelVideoFrameCallback(callback)
  if(scheduled)cancelAnimationFrame(scheduled)
  resize.disconnect();v.onpause=null;v.pause();v.removeAttribute('src');v.load()
  v.onerror=null;releasePlayer=null
 }
 if(autoplay)v.play().catch(()=>{})
}
function setting(label,p,widget){return `<div class="setting"><div><strong>${label}</strong><p>${p}</p></div>${widget}</div>`}
let framePreview="",tab='record',devices=null,probe='',meter='',openRules=false
const sections={record:['自动录像','video'],events:['高光事件','bolt'],quality:['视频画质','device-tv'],audio:['声音设备','headphones'],storage:['存储管理','folder'],vision:['游戏识别','focus-2'],history:['历史导入','history'],general:['常规与外观','adjustments-horizontal'],keys:['快捷键','keyboard'],privacy:['数据与隐私','shield-check'],diag:['运行诊断','activity']}
const eventList=['消灭','双杀','三杀','四杀及以上','团灭','终极技能','最佳镜头','胜利','死亡','被复活','手动标记']
const queues=['快速','竞技','街机','角斗领域','自定义','训练靶场','人机','热身','教程','未识别']
function eventRule(i,reset=false){
 const o=S.options
 return !reset&&o.rules[eventList[i]]||{enabled:i===7&&!reset?o.win:![5,8,9].includes(i),pre:!reset&&[0,10].includes(i)?o.before:[10,15,20,30,30,15,5,30,10,10,30][i],post:!reset&&[0,10].includes(i)?o.after:[5,8,10,10,10,10,25,10,5,10,10][i]}
}
function drawTheme(){document.documentElement.classList.toggle('day',S.options.light);document.documentElement.classList.toggle('thin',S.options.narrow)}
function radio(act,k,label,active,iconName='check',tone='var(--hot)'){
 return `<button class="pick" data-do="${act}" data-key="${k}" aria-pressed="${active}" style="--tone:${tone}">${ic(iconName)}${esc(label)}</button>`
}
function selectPref(k,list,unit=''){
 return `<select data-pref="${k}" aria-label="${k}">${list.map(item=>{let [v,l]=Array.isArray(item)?item:[item,item+unit];return `<option value="${esc(v)}" ${v===S.options[k]?'selected':''}>${esc(l)}</option>`}).join('')}</select>`
}
function sliders(){
 return eventList.map((name,i)=>{
 let r=eventRule(i)
 return `<div class="sliderRow ${r.enabled?'':'muted'}"><strong>${name}</strong>${['pre','post'].map(k=>`<label><output>${k==='pre'?'前':'后'} ${r[k]} 秒</output><input type="range" aria-label="${name} ${k}" data-rule="${i}" data-side="${k}" min="${k==='pre'?0:1}" max="${k==='pre'?90:60}" value="${r[k]}" ${r.enabled?'':'disabled'}></label>`).join('')}</div>`}).join('')
}
function eventsBox(){
 return `${S.options.only?setting("精选高光","优先保留多杀和团灭。每 100 秒最多选一段，不足 100 秒按一段计算。自动片段最多前 12 秒、后 6 秒，片头可能提前约 4 秒。手动标记保留完整设置。",sw("option",S.options.curated,"精选高光","curated")):""}<div class="prefGroup"><h3>高光包含</h3><p>根据准星骷髅和消灭提示估算多杀。关闭精选时，重叠事件会合并，连续交战可能产生长片段。</p><div class="picks">${eventList.map((n,i)=>radio('event',i,n,eventRule(i).enabled,['crosshair','bolt','flame','crown','users','sparkles','movie','trophy','flag','heart','bookmark'][i],['#e65f51','#ed873d','#da9e15','#a875eb','#ac70c9','#419de2','#2e9bb5','#27ab88','#8792a4','#da689a','#538eee'][i])).join('')}</div></div>
 <details id="eventDetails" ${tab==='events'||openRules?'open':''}><summary>${ic('adjustments-horizontal')} 独立调整前后时长 ${ic('chevron-down')}</summary>${sliders()}${goBtn('defaults','恢复默认事件与时长','zoom-reset','textbtn')}</details>`
}
function diagnostics(){
 let p=S.perf
 return [['录制组件',S.hasEncoder?'已安装':'缺少录制组件'],['录制空间',S.free>=5120?'可用':'不足 5 GB'],['画面尺寸与比例',p.screenInfo],['游戏显示器',p.screenName],['最近采集',p.lastFrame||'尚未采集'],['实际截图方式',p.captureType||'等待前台游戏'],['识别语言',p.languageUsed||'尚未调用 OCR'],['采集 / 本轮处理',p.lastFrame?p.grab+' / '+p.readMs+' ms':'—'],['检测间隔',S.paused?'暂停':p.interval+' ms'],['最近读数',S.captureNote||'等待记分板'],['模式与玩法',[S.queue,S.rule].filter(Boolean).join(' · ')||'待识别'],['英雄与地图',[S.hero,S.map].filter(Boolean).join(' · ')||'待识别'],['六项数据',S.stats?.join(' / ')||'等待记分板'],['硬件编码器',p.encoder||'未在录制'],['状态',S.info||S.live]].map(([a,b])=>`<div class="diag"><span>${a}</span><b>${esc(b)}</b></div>`).join('')
}
function inspector(){
 const o=S.options,p=S.perf,gb=(o.mbps+((o.audio||o.mic)?0.16:0))*1200/8/1024,space=Math.max(0,S.free/1024-5)
 return `<section class="box instrument"><h3>${ic('activity')} 运行状态</h3><div class="power"><div><small>主进程 CPU</small><b>${p.cpu<0?'—':p.cpu+'%'}</b></div><div><small>工作集</small><b>${p.ram} MB</b></div></div><p id="runtime-state">${esc(S.paused?'已暂停':S.live)}</p><p>${esc(S.info|| (S.recordEnabled?'等待对局开始':'自动录像已关闭'))}</p>${goBtn('section','查看诊断','chevron-right','textbtn','diag')}</section>
 <section class="box instrument"><h3>${ic('video')} 录制规格</h3><b>${o.height}p　${o.fps} FPS</b><p>${o.codec.toUpperCase()}　·　${o.mbps} Mbps</p><p>${esc(p.encoder||p.gpu)}</p><hr><p>${o.only?'只保存高光，容量随事件变化':'每 20 分钟约 '+gb.toFixed(2)+' GB'}</p><p>磁盘可用 ${size(S.free*1048576)}${o.only?'':'，约 '+Math.floor(space/gb)+' 局'}</p>${goBtn('section','管理存储','folder','textbtn','storage')}</section>`
}
function draftList(){return S.perf.drafts.map((d,i)=>setting(esc(d.map+' · '+d.result),esc(d.time||'待填写时间'),goBtn('draftView','校对','pencil','btn',i))).join('')||'<p>尚未发现可校对的历史记录。</p>'}
function settings(){
 const o=S.options,p=S.perf,sel=selectPref,check=(k,l)=>sw('option',o[k],l,k),row=setting
 let body=''
 switch(tab){
 case 'record':
 body=row('自动录制对局','仅采集守望先锋窗口。使用内置硬件编码，后台静默运行。',sw('record',S.recordEnabled,'自动录制'))+
 row('开始时机','跳过选人时等待战斗界面，最长等待 2 分钟。',sel('skip',[[false,'检测到对局'],[true,'跳过选人']]))+
 `<div class="prefGroup"><h3>录哪些模式</h3><p>勾选后自动录制。筛选时若模式未知，最多等待 12 秒，随后按「未识别」处理。</p><div class="picks">${queues.map(n=>radio('queue',n,n,!o.excluded.includes(n))).join('')}</div></div>`+
 row('保存内容',o.only?'分段循环缓存，赛后仅导出高光。片头可能提前约 4 秒。':'整局保存为 MP4。开启高光后额外生成独立片段。',`<select id="strategy" aria-label="保存内容">${opts(['完整对局','整局与高光','只录高光'],o.only?'只录高光':o.clips?'整局与高光':'完整对局')}</select>`)+(o.clips?eventsBox():'')
 break
 case 'events':body=row('自动高光','关闭后仅保留整局。调整时长将在下次录制生效。',check('clips','自动高光'))+(o.clips?eventsBox():'');break
 case 'quality':body=row('视频分辨率','完整画面等比缩放至 16∶9，其他比例会留黑边。',sel('height',[720,1080,1440,2160],'p'))+row('帧率','推荐 30 或 60 FPS。',sel('fps',[24,30,60,90,120],' FPS'))+row('视频码率','码率越高，文件越大。',sel('mbps',[4,6,8,12,16,20,24,32,48,64,80],' Mbps'))+row('编码格式','H.264 兼容性较好。HEVC 和 AV1 需显卡及播放器支持。',sel('codec',[['h264','H.264'],['hevc','HEVC'],['av1','AV1']]))+row('硬件测试',esc(probe||'使用合成画面测试当前编码器，不采集屏幕。'),goBtn('probe','测试编码','activity'));break
 case 'audio':{
 const dev=k=>sel(k,[['','Windows 默认'],...Object.entries(devices?.[k]||{}),...(o[k]&&!devices?.[k]?.[o[k]]?[[o[k],'已保存的设备（未检测到）']]:[])])
 body=(S.recording||S.starting?'<p>录制期间音频设置已锁定，停止录制后可调整。</p>':'')+row('录制播放声音','默认只采集游戏进程的声音。',check('audio','播放声音'))+(o.audio?row('声音来源','设备混音会录入该设备播放的其他软件声音。',sel('system',[[false,'仅游戏'],[true,'设备混音']]))+(o.system?row('播放设备','',dev('output')):''):'')+row('麦克风','开启后你的声音将混入录像。',check('mic','麦克风'))+(o.mic?row('输入设备','',dev('input'))+row('输入音量','超过 100% 时可能失真。',`<label><output>${o.gain}%</output><input data-pref="gain" aria-label="输入音量" type="range" min="0" max="200" value="${o.gain}"></label>`)+row('测试麦克风',esc(meter||'采样 2 秒显示峰值，不保存声音。'),goBtn('meter','测试','volume')):'')+goBtn('devices','刷新设备','refresh','textbtn');break}
 case 'storage':body=row('录像保存位置','更改后旧录像仍保留在原目录。',goBtn('videosDir','打开文件夹','folder'))+`<div class="savePath">${esc(S.videos)}</div><div class="folderControls">${S.recording||S.starting||S.ending?'结束录制后可更改':goBtn('location','更改位置','folder')+goBtn('defaultFolder','恢复默认','','textbtn')}</div>`+row('录像库',movies.length+' 个视频，已收藏 '+movies.filter(t=>t.favorite).length+' 个。低于 3 GB 停录。',size(total()))+row('超限自动清理','开启后每局结束会永久删除当前目录最旧的新版自动录像与高光。保护旧版文件、收藏及手动剪辑。',check('cleanup','自动清理'))+row('容量上限','仅在开启自动清理后生效。',`<div class="row"><input style="width:90px" aria-label="容量上限" data-pref="limit" type="number" min="5" max="5000" value="${o.limit}">GB</div>`);break
 case 'vision':body=row('游戏语言','使用 Windows 文字识别，缺少语言包时回退系统语言。',sel('lang',[['','自动'],['zh-Hans','简体中文'],['zh-Hant','繁體中文'],['en-US','English']]))+row('截图方式','仅在游戏前台采集。自动模式遇到黑屏会尝试窗口读取。',sel('grab',['自动','屏幕','窗口']))+row('校准预览','点击后切回游戏，读取下一帧。预览仅保留在内存中。',goBtn('previewFrame','获取游戏画面','camera'))+(framePreview?'<img style="width:100%;border-radius:8px" src="'+framePreview+'">'+goBtn('forgetFrame','清除预览','','textbtn'):'')+row('画面校准','按游戏区域自动缩放，记分板自动定位。可用完整截图检查识别结果。',goBtn('image','校验截图','photo-scan'))+`<div id="checks">${diagnostics()}</div>`;break
 case 'history':body=row('扫描历史对局','开启后切到游戏历史列表并缓慢翻页。3 分钟内暂停开局检测。仅提取同时包含地图与胜负的行，逐条校对后保存。',goBtn('historyScan',p.history?'停止扫描':'开始扫描','history'))+row('导入记分板','从本地截图补录单场数据。',goBtn('image','选择截图','photo'))+row('待校对','同地图、同结果且无时间的记录可能合并。',goBtn('clearDrafts','清空草稿','','textbtn'))+`<div id="drafts">${draftList()}</div>`;break
 case 'general':body=row('外观','即时切换应用配色。',sel('light',[[false,'深色'],[true,'浅色']]))+row('收起主导航','保留图标，腾出更多显示空间。',check('narrow','收起导航'))+row('启动到托盘','游戏在前台时始终静默启动。',check('compact','托盘启动'))+row('关闭时收起到托盘','空闲后释放面板，继续后台识别。',check('tray','关闭时收起'));break
 case 'keys':body=row('手动标记高光','在录制且启用手动标记时注册。请避开游戏已使用的按键。',sel('key',[6,7,8,9,10,11].map(n=>[n,'F'+n])))+row('注册状态','仅录制期间占用快捷键。',S.hotkey?'已注册':S.recording?'未启用或被占用':'待录制');break
 case 'privacy':body=row('本地文件','战绩、索引和设置保存在本机。',goBtn('files','打开目录','folder'))+row('屏幕识别','仅当前台窗口属于守望先锋时读取，识别帧不上传。','本机处理')+row('录制范围','录像只采集游戏窗口。',esc([o.audio?o.system?'设备混音':'游戏声音':'',o.mic?'麦克风':''].filter(Boolean).join(' + ')||'静音'));break
 case 'diag':body=`<div id="checks">${diagnostics()}</div>`+row('运行控制','暂停会结束当前录像。',goBtn('pause',S.paused?'恢复记录':'暂停记录'));break
 }
 return `<div class="studio"><div class="categories">${Object.entries(sections).map(([k,[title,glyph]],i)=>([0,5,7].includes(i)?`<small>${i===0?'录制与剪辑':i===5?'识别与导入':'应用'}</small>`:'')+goBtn('section',title,glyph,k===tab?'selected':'',k)).join('')}</div><section class="box pref"><div class="prefTitle"><h2>${sections[tab][0]}</h2><small>${ic('circle-check')} 自动保存</small></div>${body}</section><div class="stack infoRail">${inspector()}</div></div>`
}


let editing=null
function dismiss(){$('#popup').innerHTML='';editing=null}
function editor(source){
 const r=editing={time:now(),hero:'',map:'',rank:'',memo:'',result:'',folder:'',nums:Array(6).fill(''),...source}
 const original=rows.find(x=>x.time===r.time), field=(k,name,list='')=>`<label><span>${name}</span><input maxlength="48" id="e-${k}" value="${esc(r[k])}" ${list?`list="${list}"`:''}></label>`
 $('#popup').innerHTML=`<div class="backdrop"><div class="modal card" role="dialog" aria-modal="true">${head(original?'对局详情与校对':'补录对局',icon('close','x','关闭'))}<form class="pad" id="editor"><div class="form"><label><span>对局时间</span><input type="datetime-local" id="e-time" step="1" required ${original?'disabled':''} value="${esc(r.time.replace(' ','T'))}"></label><label><span>结果</span><select id="e-result" required><option value="">选择胜负</option>${opts(['胜利','失败','平局'],r.result)}</select></label>${field('hero','英雄','heroes')}${field('map','地图','maps')}<label><span>对局类型</span><select id="e-queue"><option value="">待识别</option>${opts(['快速','竞技','街机','自定义','人机','训练靶场','角斗领域','角斗领域 · 快速','角斗领域 · 竞技','热身','教程','其他'],r.queue)}</select></label>${field('rule','地图玩法')}<datalist id="heroes">${opts(S.heroes)}</datalist><datalist id="maps">${opts(S.maps)}</datalist></div><div class="form three">${labels.map((l,i)=>`<label><span>${l}</span><input id="n${i}" type="number" min="0" max="${i<3?999:999999}" placeholder="—" value="${esc(r.nums[i])}"></label>`).join('')}</div>${field('rank','段位与变化')}<label><span>复盘笔记</span><textarea id="e-memo" maxlength="240" placeholder="关键团战、英雄选择或想要改进的地方">${esc(r.memo)}</textarea></label>
 <div class="between">${r.edited?goBtn('restore','撤销补录或校对','arrow-back-up','textbtn',r.time):'<small>未确定的数据可以留空</small>'}<div class="actions">${goBtn('close','取消','','quiet')}<button type="submit" class="primary">${ic('check')} 保存战绩</button></div></div></form></div></div>`
 $('#editor').onsubmit=e=>{e.preventDefault();let time=$('#e-time').value.replace('T',' ');if(time.length===16)time+=':00';if(!original&&rows.some(x=>x.time===time)){toast('这个时间已有对局，请调整时间或打开原对局校对');return}
 const row={...r,time,nums:labels.map((l,i)=>$('#n'+i).value)};for(let k of ['hero','map','queue','rule','rank','memo','result'])row[k]=$('#e-'+k).value.trim();send('save',{row})}
}
let releasePlayer=null
function render(auto=false){
 if(releasePlayer)releasePlayer()
 if(!S)return;drawTheme();nav();$('main').innerHTML='<div class="content">'+({home,matches,stats,videos:library,clips:library,player,settings}[route]())+'</div>'
 if(route==='player')setupVideo(auto)
 tickLive();if($('#elapsed')&&!liveClock)liveClock=setInterval(tickLive,1000)
}
function navigate(id,auto=false){route=id;kind='全部';dismiss();render(auto);$('main').scrollTop=0}
function reset(){term='';heroFilter='';mapFilter='';range='全部';resultFilter='全部'}
function option(k,v){if((S.recording||S.starting)&&['audio','mic','gain','input','output','system'].includes(k)){render();return toast('请结束当前录制后再修改音频设置')}if(k==="clips"&&!v)S.options.only=false;if(["codec","height","fps"].includes(k))probe="";S.options[k]=v;send('options',{opt:S.options});render()}
document.addEventListener('click',e=>{
 if(e.target.classList.contains('backdrop'))return dismiss()
 let el=e.target.closest('[data-do]');if(!el)return
 const {do:act,key}=el.dataset,v=$('#movie');if(v&&act!=='preview')previewEnd=null
 switch(act){
 case 'forgetFrame':framePreview='';render();break;case 'section':tab=key;if(tab==='audio'&&!devices)send('devices');render();$('main').scrollTop=0;break
 case 'queue':option('excluded',S.options.excluded.includes(key)?S.options.excluded.filter(x=>x!==key):[...S.options.excluded,key]);break
 case 'event':{let r=eventRule(+key);option('rules',{...S.options.rules,[eventList[key]]:{...r,enabled:!r.enabled}});break}
 case 'defaults':option('rules',Object.fromEntries(eventList.map((n,i)=>[n,eventRule(i,true)])));break
 case 'devices':case 'clearDrafts':send(act);break
 case 'probe':probe='正在测试…';render();send(act);break
 case 'meter':meter='正在采样…';render();send(act);break
 case 'favorite':send(act,{id:key});break
 case 'historyScan':send('history',{enabled:!S.perf.history});break
 case 'draftView':{let d=S.perf.drafts[+key];editor({...d,time:rows.some(r=>r.time===d.time)?'':d.time})};break
 case 'toggleNav':option('narrow',!S.options.narrow);break
 case 'nav':if(key==='settings')tab='record';navigate(key);break
 case 'range':range=key;render();break
 case 'scope':scope=key;render();break
 case 'kind':kind=key;render();break
 case 'order':order=key;render();break
 case 'result':resultFilter=key;render();break
 case 'reset':reset();render();break
 case 'byday':term=key;heroFilter='';mapFilter='';resultFilter='全部';navigate('matches');break
 case 'byhero':case 'bymap':{let old=range;reset();range=old;}if(act==='byhero')heroFilter=key;else mapFilter=key;navigate('matches');break
 case 'record':send('record',{enabled:!S.recordEnabled});break
 case 'option':option(key,!S.options[key]);break
 case 'export':if(!filtered().length)toast('当前范围没有可导出的对局');else send('export',{ids:filtered().map(r=>r.time)});break
 case 'edit':editor(rows.find(r=>r.time===key));break
 case 'link':{const t=one(key);editor({...info(t),queue:t.queue,rule:t.rule,folder:t.folder,start:t.time,time:t.time});break}
 case 'restore':if(el.dataset.yes)send('restore',{id:key});else{el.dataset.yes='1';el.textContent='再次点击确认撤销'}break
 case 'askRemove':{
 const t=one(key);if(!t||pendingCut)return toast('请等待导出完成或刷新录像库')
 if(t.favorite)return toast('这段录像已收藏，请先在播放器取消收藏')
 if(v)v.pause()
 editing={removing:key}
 $('#popup').innerHTML=`<div class="backdrop"><section role="dialog" aria-modal="true" aria-label="删除录像" class="modal card removeBox"><h2>移到回收站？</h2><strong>${esc(t.title)}.mp4</strong><p>${esc(t.folder)}　·　${size(t.size)}　·　${dur(t.seconds)}</p><p>只移除这个视频。同场其他录像和战绩将保留。</p><div class="row">${goBtn('close','取消','','btn')}${goBtn('confirmRemove','移到回收站','trash','btn confirmRemove',key)}</div></section></div>`
 $('#popup [data-do=close]').focus();break}
 case 'confirmRemove':if(editing?.removing===key){dismiss();if(route==='player'&&current===key)navigate(back==='clips'?'clips':'videos');send('recycle',{id:key})}break
 case 'close':dismiss();break
 case 'play':case 'trim':current=key;back=route;navigate('player',act==='play');break
 case 'point':$('#c'+key).value=v.currentTime.toFixed(2);lengthText();break
 case 'skip':v.currentTime=Math.max(0,v.currentTime+Number(key));break
 case 'jump':v.currentTime=Math.max(0,+key-3);v.play().catch(()=>{});break
 case 'preview':case 'cut':{
 let start=+$('#c0').value,end=+$('#c1').value
 if(!Number.isFinite(end-start)||start<0||end-start<.45||end>one().seconds+.05)return toast('请选择不小于半秒的有效区间')
 if(act==='preview'){v.currentTime=start;previewEnd=end;v.play().catch(()=>{});break}
 if(!pendingCut){pendingCut=true;el.textContent='正在导出…';send('clip',{id:current,start,end})}
 break}
 case 'location':case 'defaultFolder':send(act);break
 case 'videosDir':send('videos');break
 default:send(act,{id:key});break
 }
})
document.addEventListener('input',e=>{
 let t=e.target
 if(t.id==='search'){term=t.value;$('#list').innerHTML=matchTable()}
 if(t.id==='c0'||t.id==='c1')lengthText()
})
document.addEventListener('change',e=>{
 let t=e.target
 if(t.id==='hf'){heroFilter=t.value;render()}
 if(t.id==='mf'){mapFilter=t.value;render()}
 if(t.id==='speed')$('#movie').playbackRate=parseFloat(t.value)
 if(t.id==='strategy'){S.options.only=t.selectedIndex===2;option('clips',t.selectedIndex!==0)}
 if(t.dataset.rule){let k=t.dataset.rule;option('rules',{...S.options.rules,[eventList[k]]:{...eventRule(+k),[t.dataset.side]:+t.value}})}
 if(t.dataset.pref){let k=t.dataset.pref;if(k==='limit'&&(!t.checkValidity()||!t.value)){t.value=S.options.limit;return toast('请输入 5 至 5000 的整数')}
 option(k,typeof S.options[k]==='number'?+t.value:typeof S.options[k]==='boolean'?t.value==='true':t.value)}
})
document.addEventListener('keydown',e=>{
 if(e.key==='Escape'){if(editing)dismiss();else if(route==='player')navigate(back)}
 if(editing||/INPUT|TEXTAREA|SELECT|BUTTON|VIDEO/.test(e.target.tagName))return
 const v=$('#movie');if(!v)return
 if(e.key===' '){e.preventDefault();v.paused?v.play().catch(()=>{}):v.pause()}
 if(e.key==='ArrowRight'||e.key==='ArrowLeft'){e.preventDefault();v.currentTime=Math.max(0,v.currentTime+(e.key==='ArrowRight'?5:-5))}
})
host.addEventListener('message',({data:{key,data}})=>{
 if(key==='removed'){delete strips[data];movies=movies.filter(t=>t.id!==data);toast('录像已移到回收站');return}if(key==='previewFrame'){framePreview=data;if(route==='settings'&&tab==='vision')render();return}if(key==='devices'||key==='probe'||key==='meter'){if(key==='devices')devices=data;if(key==='probe')probe=data;if(key==='meter')meter=data<0?'无法读取，请检查麦克风与系统权限':'峰值 '+data+'%';if(route==='settings')render();return}
 if(key==='film'){strips[data.id]=data.frames;if(route==='player'&&current===data.id)paintStrip();return}if(key==='state'){
 let prev=S;S=data;drawTheme()
 if(!prev){render();return}
 status()
 if(prev.captureNote!==S.captureNote&&$('#captureNote'))$('#captureNote').textContent=S.captureNote
 const controlsChanged=['videos','recordEnabled','playing','paused','recording','ending','starting','hotkey','hasEncoder','hasTool'].some(k=>prev[k]!==S[k])
  ||(prev.free<5120)!==(S.free<5120)||prev.info.includes('未开启')!==S.info.includes('未开启')
  ||JSON.stringify(prev.options)!==JSON.stringify(S.options)
 if(route==='settings'&&(prev.perf.history!==S.perf.history||controlsChanged))render()
 else if(route==='settings'){if($('.infoRail'))$('.infoRail').innerHTML=inspector();if($('#checks'))$('#checks').innerHTML=diagnostics();if($('#drafts')&&!editing)$('#drafts').innerHTML=draftList()}
 else if(route==='home'&&controlsChanged)render()
 else if(route==='settings'&&prev.live!==S.live){const label=$('#runtime-state');if(label)label.textContent=S.paused?'已暂停':S.live}
 else if(route==='home'&&S.playing){
  const live=$('#live-stats')
  if(live){
   if(['hero','map','queue','rule'].some(k=>prev[k]!==S[k])){
    live.querySelector('.liveIdentity').innerHTML=liveIdentity()
    live.querySelector('.arenaCover').style.backgroundImage=S.map&&mapImage(S.map)?"url('"+mapImage(S.map)+"')":'none'
   }
   if(S.statsTime!==prev.statsTime||!!prev.stats!==!!S.stats)$('#statsSource').textContent=syncText()
   if(S.info!==prev.info&&S.recordEnabled)$('#backend').textContent=S.info
   if(S.started!==prev.started)tickLive()
   live.querySelectorAll('.metric b').forEach((el,i)=>{
    if(prev.stats?.[i]!==S.stats?.[i])el.textContent=norm(S.stats?.[i])
   })
  }
 }
 if((S.info!==prev.info&&/异常|未开启|失败|已保存/.test(S.info))||(S.msg!==prev.msg&&/失败|已停/.test(S.msg)))toast(/失败|已停/.test(S.msg)?S.msg:S.info)
 }else if(key==='rows'){rows=data;if(route!=='player'&&!editing)render()}
 else if(key==='tapes'){movies=data;let b=$('[data-do=favorite]');if(b&&one())b.innerHTML=ic('star')+(one().favorite?'已收藏':'收藏');if(route!=='player'){if(document.activeElement?.id!=='search'&&!editing)render();else nav()}else nav()}
 else if(key==='draft')editor(data)
 else if(key==='saved'){dismiss();if(route!=='player')render();else{const r=rec(one());let b=document.querySelector('main [data-do=link],main [data-do=edit]');if(b)b.outerHTML=r?goBtn('edit','对局详情','swords','btn',r.time):goBtn('link','补录战绩','plus','btn',current)}toast(data)}
 else{
 if(key==='warn'||key==='cut'){pendingCut=false;if($('#cut button'))$('#cut button').textContent='保存新片段'}
 toast(data)
 }
})

document.addEventListener('toggle',e=>{if(e.target.id==='eventDetails')openRules=e.target.open},true)
document.addEventListener('input',e=>{let t=e.target;if(t.dataset.rule)t.previousElementSibling.textContent=(t.dataset.side==='pre'?'前 ':'后 ')+t.value+' 秒';if(t.dataset.pref==='gain')t.previousElementSibling.textContent=t.value+'%'})
$('#brand').insertAdjacentHTML('afterend',icon('toggleNav','chevron-left','收起或展开主导航'))
send('ready')






