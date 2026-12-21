import {files} from '../serve.mjs'
import {gzipSync} from 'node:zlib'
import {createHash} from 'node:crypto'
import {writeFileSync} from 'node:fs'
const total = {bytes:0,gzip:0}, assets = {}
for (const [path, data] of files) {
  const bytes = data.length, gzip = gzipSync(data,{level:9}).length
  assets[path] = {bytes,gzip,sha256:createHash('sha256').update(data).digest('hex')}
  total.bytes += bytes
  total.gzip += gzip
}
writeFileSync(process.argv[2],JSON.stringify({total,assets},null,2)+'\n')
console.log({total, wasm:assets['/Fish.wasm']})
