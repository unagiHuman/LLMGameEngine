import {files,handle} from '../fish/serve.mjs'
import {createServer} from 'node:http'
import {readFileSync} from 'node:fs'

function replace(src,from,to) {
  if(src.split(from).length!==2) throw Error('挿入位置を確認してください '+from)
  return src.replace(from,to)
}
const entry = files.get('/index.js').toString().replaceAll('\r\n','\n')
const config = entry.slice(entry.indexOf('const TWO_PI ='),entry.indexOf('const shadeGrid ='))
if(!config.includes('count: 8400')) throw Error('small がありません')
files.set('/config.mjs',Buffer.from(`
  import {School} from '/school.js'
  export function make(count) {
    const view='default', VIEW_T0={default:14}
    ${replace(config,'count: 8400','count: count ?? 8400')}
    return count ? [small] : [big,small]
  }
`))

// Only the GPU response needs async boundaries. Leave the original entry intact.
let asyncEntry = replace(entry,'function simulate(dt, t)', 'async function simulate(dt, t)')
asyncEntry = replace(asyncEntry,'small.write(shadeGrid, dt);',
  'small.write(shadeGrid, dt); if (window.fish.waitNow()) await window.fish.ready();')
asyncEntry = replace(asyncEntry,'simulate(dt, tBase -','await simulate(dt, tBase -')
asyncEntry = replace(asyncEntry,'renderer.setAnimationLoop((ms) => {',
  'renderer.setAnimationLoop(ms => window.fish.frame(ms, async (ms) => {')
asyncEntry = replace(asyncEntry,'    simulate(dt, t);','    await simulate(dt, t);')
asyncEntry = replace(asyncEntry,'post.finish(renderer, camera, t);\n});',
  'post.finish(renderer, camera, t);\n}));')
files.set('/async.js',Buffer.from(asyncEntry))
const html = files.get('/index.html').toString()
files.set('/site/fallback.mjs',Buffer.from(files.get('/site/page.mjs').toString()
  .replace("query.get('offload') || 'js'","'js'")
  .replace('JSON.stringify(result,null,2)','JSON.stringify({...result,fallback:window.fishFallback},null,2)')))
files.set('/favicon.ico',Buffer.alloc(0))
for(const [url,script] of [['/index.html','site/main'],['/test.html','measure/test']])
  files.set(url,Buffer.from(replace(html,'site/page.mjs',script+'.mjs')))
for(const path of ['gpu/school.wgsl','gpu/device.mjs','site/main.mjs','measure/test.mjs',
  'measure/common.mjs','bench/run.mjs','check/run.mjs'])
  files.set('/'+path,readFileSync(new URL(path,import.meta.url)))
export const server = () => createServer(handle)
if(import.meta.main) console.log('配信準備確認',files.size)
