import {School} from '/school.js'
import {prepare} from '/gpu/device.mjs'
import {stats} from './measure.mjs'
import {status,summary} from '/measure/common.mjs'

const query = new URLSearchParams(location.search)
const measure = query.get('measure')==='1'
const lag = query.get('lag')==='0'?0:1
function notice(data) {
  window.result = data
  const box = document.createElement('pre')
  box.style.cssText = 'position:fixed;z-index:10;top:0;right:0;background:#001829dd;color:white;padding:12px;max-width:48vw;max-height:60vh;overflow:auto;white-space:pre-wrap'
  const {samples,...text} = data
  box.textContent = JSON.stringify(text,null,2)
  document.body.append(box)
}
function install(gpu) {
  let sim, pending, busy=false, ended=false, tick=-180, skipped=0, last
  const schools = [], samples = [], changes=[{tick,...status()}]
  const frame = [], interval = [], wait = []
  const warm=64, ticks=600
  const changed = ()=>changes.push({tick,...status()})
  if(measure) {
    document.addEventListener('visibilitychange',changed)
    window.addEventListener('focus',changed)
    window.addEventListener('blur',changed)
  }
  function fail(e) {
    if(ended) return
    ended = true
    notice({ok:false,mode:'gpu',tick,error:String(e),stack:e.stack,...status()})
    console.error(e)
  }
  const order = ['step','deposit','write']
  let cursor = 0, initial
  for(const name of order) {
    School.prototype[name] = function(...args) {
      const index = cursor%2
      if(order[cursor>>1]!==name || this.n!==[1600,8400][index]) throw Error('群れの順序が不正です')
      if(!sim) {
        schools.push(this)
        if(!index) { initial=args; cursor++; return }
        sim = gpu.create(schools)
        sim.begin()
        sim.method('step',0,initial)
      } else if(cursor===0) sim.begin()
      if(schools[index]!==this) throw Error('群れの参照が変わりました')
      sim.method(name,index,args)
      cursor = (cursor+1)%6
      if(cursor===0) {
        const i = tick++
        pending = sim.submit().then(row=>{
          if(measure && i>=warm && i<warm+ticks) samples.push(row)
        }).catch(fail)
      }
    }
  }
  window.fish = {
    waitNow:()=>tick<=0 || !lag,
    ready:()=>pending,
    async frame(ms,render) {
      if(ended) return
      if(busy) { skipped++; return }
      busy=true
      const i=tick, start=performance.now()
      try {
        await pending
        const ready=performance.now()
        await render(ms)
        const end=performance.now()
        if(tick!==i+1 || cursor!==0) throw Error('描画と tick の対応が不正です')
        if(measure && i>=warm && i<warm+ticks) {
          frame.push(end-start)
          interval.push(start-last)
          wait.push(ready-start)
          if(tick===warm+ticks) {
            await pending
            if(samples.length!==ticks || frame.length!==ticks) throw Error('計測数が不正です')
            const data=summary(samples)
            notice({ok:true,mode:'gpu',lag,initial:180,warm,ticks,changes,...status(),skipped,
              bytes:sim.bytes,adapter:gpu.info,stats:data,total:data.total,samples,
              frameMs:stats(frame),intervalMs:stats(interval),previousWaitMs:stats(wait),
              fps:1000*ticks/stats(interval).sum})
          }
        }
        last=start
      } catch(e) { fail(e) }
      finally { busy=false }
    }
  }
}

if(query.get('offload')!=='gpu') {
  await import('./page.mjs')
} else {
  let gpu
  try { gpu=await prepare(measure) }
  catch(e) {
    window.fishFallback=String(e)
    const reason={mode:'js',fallback:window.fishFallback}
    if(measure) {
      const box=document.createElement('div')
      box.style.cssText='position:fixed;left:0;top:0;color:white;background:#001829dd;z-index:10'
      box.textContent='JS で実行 '+reason.fallback
      document.body.append(box)
    } else notice(reason)
    await import('./fallback.mjs')
  }
  if(gpu) {
    install(gpu)
    try { await import('/async.js') }
    catch(e) { notice({ok:false,mode:'gpu',error:String(e),stack:e.stack});throw e }
  }
}
