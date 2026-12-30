import test from 'node:test';
import assert from 'node:assert/strict';
import vm from 'node:vm';
import fs from 'node:fs';
test('cancel settles pending reads once', async () => {
  const g = {};
  vm.runInNewContext(fs.readFileSync(new URL('../src/Engine.Js/js/jsc/web.js',import.meta.url),'utf8'),g);
  let calls=0;
  const reader = new g.ReadableStream({cancel(){calls++;}}).getReader();
  const reads=[reader.read(),reader.read()]; await reader.cancel(); await reader.cancel();
  const r=await Promise.race([Promise.all(reads),new Promise(resolve=>setTimeout(resolve,50,null))]);
  assert(r?.every(x=>x.done)); assert.equal(calls,1);
});
