import {school,world} from './load.mjs'
import {scenario} from './scenario.mjs'
import {install} from '../site/measure.mjs'
import {writeFileSync} from 'node:fs'
import {cpus} from 'node:os'

const [mode,file,n='1'] = process.argv.slice(2)
const threads = Number(n)
const wasm = mode === 'js' ? null : await (await import(
  threads > 1 ? '../out/threads/site/Fish.js' : '../out/browser-wasm/site/Fish.js'
)).default()
const run = install(mode,school,world,wasm,threads)
const tick = scenario()
const ticks = 600, warm = 64
for (let i=-180;i<warm+ticks;i++) {
  if (i === warm) run.start()
  tick(i)
  if (i === -180 || i === warm-1 || (i-warm+1)%100 === 0) console.log({i,ms:performance.now(),first:run.verify?.first})
}
const result = run.finish(ticks,true)
Object.assign(result,{pid:process.pid,initial:180,warm,node:process.version,cpu:cpus()[0].model,
  peakRSSBytes:process.resourceUsage().maxRSS*1024,wasmMemoryBytes:wasm?.HEAPU8.byteLength})
writeFileSync(file,JSON.stringify(result)+'\n')
console.log({mode,threads,total:result.total,first:run.verify?.first,calls:run.verify?.calls})
if (run.verify && (run.verify.calls !== (180+warm+ticks)*6 || !run.verify.pass)) process.exitCode = 1
if (threads > 1) process.exit(process.exitCode ?? 0)
