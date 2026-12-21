import {files,handle} from '../serve.mjs'
import {readFileSync} from 'node:fs'
import {createHash} from 'node:crypto'
import {verifier} from '../site/verify.mjs'
import assert from 'node:assert/strict'
const read = path => readFileSync(new URL('../'+path,import.meta.url))
let count = 0
for (const [,sha,path] of read('game/SOURCE.txt').toString().matchAll(/^([a-f0-9]{64}) \*([^\r\n]+)/gm)) {
  const actual = createHash('sha256').update(read(path)).digest('hex')
  if (path === 'game/SOURCE.txt') { console.log({path,sha,actual}); continue }
  assert.equal(actual,sha,path)
  count++
}
assert.equal(count,65)
const config = read('game/ts/index.ts').toString().split(/\r?\n/).slice(49,67).join('\n')
assert(read('node/scenario.mjs').toString().replaceAll('\r','').includes(config))
for (const [url,data] of files) {
  handle({url,method:'GET'},{
    writeHead(code,headers) {
      assert.equal(code,200)
      assert.equal(headers['Cross-Origin-Opener-Policy'],'same-origin')
      assert.equal(headers['Cross-Origin-Embedder-Policy'],'require-corp')
      if (url.endsWith('.wasm')) assert.equal(headers['Content-Type'],'application/wasm')
    },
    end(body){assert.equal(body,data)}
  })
  if (/\.m?js$/.test(url) && url!=='/Fish.js') {
    for (const [,path] of data.toString().matchAll(/(?:\bfrom\s*|\bimport\()['"]([^'"]+)['"]/g)) {
      const target = path==='three'?'/three/r174/build/three.module.js':new URL(path,'http://local'+url).pathname
      assert(files.has(target),url+' -> '+path)
    }
  }
}
assert(files.get('/index.html').toString().includes('src="/site/page.mjs"'))
assert.equal(files.get('/index.js').compare(read('game/src/index.js')),0)
assert(WebAssembly.validate(files.get('/Fish.wasm')))
const v = verifier(), o = {n:1,xs:new Float32Array([0]),vec:{x:0,y:0}}
v.check('test',7,o,[],function(){ this.xs[0]=1; this.vec.x=9 },()=>{
  assert.equal(o.xs[0],0)
  assert.equal(o.vec.x,0)
  o.xs[0]=2
  o.vec.x=9
})
assert.equal(v.result.first.jsHex,'0x3f800000')
assert.equal(v.result.first.wasmHex,'0x40000000')
assert.equal(o.xs[0],1)
assert.equal(o.vec.x,9)
console.log({count,files:files.size,negativeTest:v.result.first})
