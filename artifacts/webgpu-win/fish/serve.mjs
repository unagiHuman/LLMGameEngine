import {createServer} from 'node:http'
import {readFileSync,readdirSync} from 'node:fs'
import {extname} from 'node:path'
import {bind} from './bindings.mjs'

const read = path => readFileSync(new URL(path,import.meta.url))
const names = path => readdirSync(new URL(path,import.meta.url))
const files = new Map()
const src = 'game/src/'
const site = 'out/browser-wasm/site/'
const page = read(src+'index.html').toString().replace(
  '<script type="module" src="./index.js"></script>',
  '<script type="importmap">{"imports":{"three":"/three/r174/build/three.module.js"}}</script>\n  <script type="module" src="/site/page.mjs"></script>')
files.set('/index.html',Buffer.from(page))
for (const name of names(src).filter(n=>n.endsWith('.js')))
  files.set('/'+name,Buffer.from(bind(name,read(src+name).toString())))
function mount(dir,paths) {
  for (const p of paths) files.set('/'+p,read(dir+p))
}
mount(src,names(src+'assets/ground').filter(n=>n.endsWith('.jpg')).map(n=>'assets/ground/'+n))
mount('', ['three/r174/build/three.module.js','three/r174/build/three.core.js','three/r174/LICENSE',
  'site/page.mjs','site/bridge.mjs','site/verify.mjs','site/measure.mjs'])
mount(site,['Fish.js','Fish.wasm','emscripten-LICENSE.txt'])
export {files}
const types = {'.js':'text/javascript','.mjs':'text/javascript','.wasm':'application/wasm',
  '.jpg':'image/jpeg','.html':'text/html; charset=utf-8'}
export function handle(req,res) {
  const path = req.url.split('?')[0]
  const key = path === '/' ? '/index.html' : path
  const file = files.get(key)
  if (!file || !['GET','HEAD'].includes(req.method)) { res.writeHead(404); res.end(); return }
  res.writeHead(200,{
    'Cross-Origin-Opener-Policy':'same-origin','Cross-Origin-Embedder-Policy':'require-corp',
    'Content-Type':types[extname(key)] || 'text/plain','Content-Length':file.length,'Cache-Control':'no-store'
  })
  res.end(req.method === 'HEAD' ? undefined : file)
}
if (import.meta.main) {
  const port = Number(process.argv[2] || 8080)
  createServer(handle).listen(port,'127.0.0.1',()=>console.log('http://127.0.0.1:'+port+'/?offload=verify&measure=1'))
}
