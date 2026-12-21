import {prepare} from '/gpu/device.mjs'
import {status} from './common.mjs'
const q = new URLSearchParams(location.search)
const kind = q.get('kind')
const start = status()
try {
  const gpu = await prepare(kind!=='check')
  let data = {}
  if(kind!=='probe') data = await (await import('/'+kind+'/run.mjs')).run(gpu,q)
  window.result = {ok:true,kind,start,...status(),adapter:gpu.info,...data}
  gpu.device.destroy()
} catch(e) {
  window.result = {ok:false,kind,start,...status(),error:String(e),stack:e.stack}
}
