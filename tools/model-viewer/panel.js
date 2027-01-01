// HTML overlay on the game's one full-window canvas. Layout also defines the exact capture rect.
export function panel(s, names, book, actions) {
  const panel = '#101e2b', edge = '#243746', ink = '#e1edf4', muted = '#92acbd', mint = '#71e4cc'
  const body = document.body, canvas = document.querySelector('canvas')
  function el(tag, parent, text = '', css = '') {
    const e = document.createElement(tag)
    e.style.cssText = 'position:absolute;box-sizing:border-box;font:14px sans-serif;color:'+ink+';'+css
    if (text) e.textContent = text
    parent.append(e)
    return e
  }
  function rect(e,x,y,w,h) {
    Object.assign(e.style,{left:x+'px',top:y+'px',width:w+'px',height:h+'px'})
    return e
  }
  function text(p,str,x,y,w,css='') {
    return rect(el('div',p,str,'pointer-events:none;'+css),x,y,w,23)
  }
  function mark(b,on) {
    b.style.backgroundColor = on ? '#174440' : '#0a1622'
    b.style.color = on ? mint : ink
    b.style.borderColor = on ? '#38867d' : edge
  }
  function button(p,str,x,y,w,h,fn) {
    const b = rect(el('button',p,str,'border:1px solid #243746;border-radius:6px;cursor:pointer'),x,y,w,h)
    mark(b,false)
    b.addEventListener('click', async () => {
      try { await fn(); changed() } catch (e) { help.textContent = String(e); console.error(String(e)) }
    })
    return b
  }
  const header = el('div',body,'','background:#0c1824;border-bottom:1px solid '+edge)
  const side = el('div',body,'','background:'+panel+';border-left:1px solid '+edge+';overflow:auto')
  const foot = el('div',body,'','background:#0c1824;border-top:1px solid '+edge+';overflow:auto')
  const title = text(header,'MODEL   /   VIEW',20,17,170,'font:bold 17px sans-serif;color:'+mint)
  const name = text(header,'',195,16,240,'font:bold 18px sans-serif')
  const help = text(body,'',0,0,0,'color:'+muted+';font:12px sans-serif;text-align:center')
  const left = text(body,'',0,0,0,'color:'+muted+';text-align:center')
  const right = text(body,'',0,0,0,'color:'+mint+';text-align:center')
  const line = el('div',body,'','background:'+edge+';pointer-events:none')
  const compare = button(header,'旧版と比較',0,10,118,34,async () => {
    const list = model.variants || []
    await actions.select(s.name,list[list.indexOf(s.compare)+1] || '')
  })
  const reset = button(header,'視点リセット',0,10,118,34,() => {
    Object.assign(s,{zoom:1,yaw:0,pitch:15,view:'orbit',center:null})
  })
  const save = button(header,'撮影条件を保存',0,10,140,34,actions.save)
  const tabs = names.map(n => button(foot,n,0,10,1,40,() => actions.select(n,'')))
  const phase = el('div',side)
  const controls = el('div',side)
  let model, states, phases, duration, area, dragging, notice
  function heading(p,str,y) { text(p,str,0,y,155,'color:'+mint+';font:bold 14px sans-serif') }
  text(side,'動作',18,20,70,'color:'+mint+';font:bold 14px sans-serif')
  const clock = text(side,'',0,20,212,'text-align:right;color:'+muted+';font:13px monospace')
  const pause = button(controls,'停止',0,0,102,35,() => { s.playing = !s.playing })
  const slow = button(controls,'0.25 倍速',110,0,102,35,() => { s.slow = !s.slow })
  function slider(label,y,min,max,update) {
    text(controls,label,0,y,110,'color:'+muted)
    const val = text(controls,'',110,y,102,'text-align:right;font:13px monospace')
    const e = rect(el('input',controls,'','accent-color:'+mint),0,y+22,212,20)
    e.type = 'range'; e.min = String(min); e.max = String(max)
    e.addEventListener('input', () => { update(Number(e.value)); changed() })
    return (v,str) => { e.value = String(Math.round(v)); val.textContent = str }
  }
  const time = slider('再生位置',48,0,1000,v => { s.playing = false; s.time = Math.min(duration-1e-7,v*duration/1000) })
  heading(controls,'カメラ',112)
  const orbit = button(controls,'自由視点',0,140,102,34,() => { s.view = 'orbit'; s.center = null })
  const game = button(controls,'本編視点',110,140,102,34,() => { s.view = 'game' })
  const zoom = slider('ズーム',187,30,400,v => { s.zoom = v/100; s.view = 'orbit' })
  heading(controls,'照明',252)
  const light = slider('主光の強さ',282,0,250,v => s.light = v/100)
  const angle = slider('光の方向',340,-180,180,v => s.angle = v)
  button(controls,'照明をリセット',0,400,212,34,() => {s.angle=0; s.light=1})
  function layout() {
    const w=innerWidth,h=innerHeight,a=Math.max(2,w-252),bottom=h-62
    area={width:a,top:54,height:Math.max(2,bottom-54)}
    rect(header,0,0,w,54); rect(side,a,54,252,h-54); rect(foot,0,bottom,a,62)
    rect(compare,w-414,10,118,34); rect(reset,w-288,10,118,34); rect(save,w-162,10,144,34)
    title.hidden=w<820; name.style.left=w<820?'16px':'195px'
    const slot=Math.max(100,(a-24)/tabs.length)
    tabs.forEach((tab,i)=>rect(tab,12+i*slot,10,slot-6,42))
    rect(help,0,bottom-29,a,22); rect(left,0,70,a/2,24); rect(right,a/2,70,a/2,24)
    rect(line,Math.floor(a/2),54,1,area.height-34)
    clock.style.left='18px'
  }
  function changed() {
    actions.changed()
    if (!notice) help.textContent = s.view === 'game' ? '本編視点   /   ドラッグで自由視点に戻る' : 'ドラッグで回転      /      ホイールで拡大縮小'
  }
  function populate(item) {
    model=item.model; states=item.states; duration=states[s.state]
    name.textContent=model.name || s.name
    tabs.forEach((tab,i)=>{ tab.textContent=book[names[i]].label || names[i]; mark(tab,names[i]===s.name) })
    compare.hidden=!model.variants?.length
    game.hidden=!model.gameCamera
    phase.innerHTML=''
    phases=Object.keys(states).map((key,i)=>button(phase,model.labels?.[key] || key,i%2*110,Math.floor(i/2)*40,102,34,()=>{
      s.state=key; s.time=0; duration=states[key]
    }))
    const height=Math.ceil(phases.length/2)*40
    rect(phase,18,50,212,height); rect(controls,18,54+height,212,455)
    left.hidden=right.hidden=line.hidden=!s.compare
    left.textContent=model.variantLabels?.[s.compare] || '旧版   /   '+s.compare
    right.textContent='現行'
    mark(compare,!!s.compare); mark(save,true)
    layout(); changed()
  }
  function sync(t,d) {
    clock.textContent=t.toFixed(2)+' / '+d.toFixed(2)+' s'
    pause.textContent=s.playing?'Ⅱ    停止':'▶    再生'
    mark(pause,!s.playing); mark(slow,s.slow); mark(game,s.view==='game'); mark(orbit,s.view==='orbit')
    Object.keys(states).forEach((k,i)=>mark(phases[i],k===s.state))
    time(t/d*1000,Math.round(t*60)+' f')
    zoom(s.zoom*100,s.view==='game'?'固定':Math.round(s.zoom*100)+'%')
    light(s.light*100,Math.round(s.light*100)+'%'); angle(s.angle,s.angle+'°')
  }
  canvas.addEventListener('pointerdown',e=>{ dragging=[e.clientX,e.clientY] })
  window.addEventListener('pointerup',()=>dragging=null)
  window.addEventListener('pointercancel',()=>dragging=null)
  window.addEventListener('blur',()=>dragging=null)
  window.addEventListener('pointermove',e=>{
    if (!dragging) return
    if (s.view==='game') s.center=null
    s.view='orbit'; s.yaw-=(e.clientX-dragging[0])*.5
    s.pitch=Math.min(85,Math.max(-85,s.pitch+(e.clientY-dragging[1])*.5))
    dragging=[e.clientX,e.clientY]; changed()
  })
  canvas.addEventListener('wheel',e=>{
    if (s.view==='game') return
    s.zoom=Math.max(.3,Math.min(4,s.zoom*Math.exp(-e.deltaY*.0015))); changed()
  })
  function saved(file) {
    help.textContent='engine model "'+file+'" -Shot .cache/models/shot.json -Out check.png'
    clearTimeout(notice); notice=setTimeout(()=>{ notice=null; changed() },8000)
  }
  return {layout,populate,sync,saved,area:()=>area}
}
