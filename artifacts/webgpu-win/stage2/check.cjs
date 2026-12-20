// Exercise the real ABI and preview handler without opening a socket.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {Writable} = require('node:stream');
const {gzipSync} = require('node:zlib');
const {createHash} = require('node:crypto');
const site = path.join(__dirname,'site');
const hashes = require('./site/hashes.json');

async function abi() {
  const m = await require('./site/Boids.js')();
  const hash = () => m.UTF8ToString(m._boids_hash());
  const period = 1000/64;
  assert.equal(m._boids_update(0),-1);
  assert.equal(m._boids_frame(),0);
  assert.equal(m._boids_hash(),0);
  assert.equal(m._boids_init(1024),1);
  assert.equal(m._boids_update(100),0);
  const ptr = m._boids_frame();
  assert.ok(ptr>0 && ptr%4===0);
  const first = m.HEAPF32.slice(ptr/4,ptr/4+16);
  const initial = hash();
  for (const n of [-1,0,2048,32769,2147483647]) assert.equal(m._boids_init(n),0);
  for (const ms of [NaN,Infinity,-1,99,1e15]) assert.equal(m._boids_update(ms),-1);
  assert.equal(hash(),initial);
  assert.equal(m._boids_frame(),ptr);
  assert.equal(m._boids_update(100+period*1.5),1);
  assert.equal(m._boids_frame(),ptr);
  const half = m.HEAPF32.slice(ptr/4,ptr/4+16);
  assert.equal(m._boids_update(100+period*2),1);
  assert.equal(m._boids_frame(),ptr);
  const second = m.HEAPF32.slice(ptr/4,ptr/4+16);
  for (let i=12;i<15;i++) assert.equal(half[i],Math.fround((first[i]+second[i])/2));
  assert.notDeepEqual(half,first);
  assert.notDeepEqual(half,second);
  assert.equal(m._boids_update(100+period*12.5),4);
  assert.equal(m._boids_tick(),6);
  assert.equal(m._boids_dropped_ms(),6*period);
  assert.equal(m._boids_step_ms(-1),-1);
  assert.equal(m._boids_step_ms(4),-1);
  for (let i=0;i<4;i++) assert.ok(m._boids_step_ms(i)>0);
  assert.equal(m._boids_update(100+period*13),1);
  console.log('未初期化・不正入力・状態保持・中間位置・追いつき上限・端数保持に成功');
  for (const [key,expected] of Object.entries(hashes)) {
    const count = +key;
    assert.equal(m._boids_init(count),1);
    assert.equal(m._boids_update(0),0);
    const base = m._boids_frame();
    assert.ok(base>0 && base%4===0);
    for (let i=1;i<=448;i++) {
      assert.equal(m._boids_update((i+.5)*period),1);
      assert.equal(m._boids_frame(),base);
    }
    assert.equal(m._boids_tick(),448);
    assert.equal(hash(),expected);
    const data = m.HEAPF32.subarray(base/4,base/4+count*16);
    assert.equal(data.length,count*16);
    assert.ok(data.every(Number.isFinite));
    for (let i=0;i<data.length;i+=16) {
      assert.equal(data[i+15],1);
      for (let j=i;j<i+12;j+=4) {
        assert.equal(data[j+3],0);
        assert.ok(Math.abs(Math.hypot(data[j],data[j+1],data[j+2])-1)<1e-6);
      }
    }
    console.log(count,'匹、448 刻み一致、行列とアドレスを確認');
  }
  m._boids_dispose();
  m._boids_dispose();
  assert.equal(m._boids_tick(),-1);
  assert.equal(m._boids_frame(),0);
}

async function preview() {
  let handle;
  const fake = {createServer(fn) {handle=fn;return {listen(){}};}};
  const script=fs.readFileSync(path.join(__dirname,'../../../eng/webgpu-preview.cjs'),'utf8');
  require('node:vm').runInNewContext(script,{URL,process:{argv:['','',site]},
    require:id => id==='node:http' ? fake : require(id)});
  const files={};
  for (const name of fs.readdirSync(site)) {
    const data=fs.readFileSync(path.join(site,name));
    const gzip=gzipSync(data).length;
    const sha256=createHash('sha256').update(data).digest('hex');
    const url=name==='index.html' ? '/?count=4096&verify' : '/'+name;
    let status, mime;
    const received=[];
    await new Promise((ok,fail) => {
      const res=new Writable({write(buf,enc,done){received.push(buf);done();}});
      res.writeHead=(code,headers)=>{status=code;mime=headers?.['Content-Type'];};
      res.on('finish',ok).on('error',fail);
      handle({url},res);
    });
    assert.equal(status,200);
    assert.ok(Buffer.concat(received).equals(data));
    if (name.endsWith('.wasm')) assert.equal(mime,'application/wasm');
    if (name.endsWith('.js')||name.endsWith('.mjs')) assert.match(mime,/^text\/javascript/);
    files[name]={bytes:data.length,gzip,sha256,mime};
  }
  const sum=key=>Object.values(files).reduce((total,f)=>total+f[key],0);
  const total={bytes:sum('bytes'),gzip:sum('gzip')};
  fs.writeFileSync(path.join(__dirname,'inventory.json'),JSON.stringify({files,total},null,2)+'\n');
  console.log('配信処理のファイル照合と MIME 検査に成功',total);
}
abi().then(preview).catch(e=>{console.error(e);process.exitCode=1;});
