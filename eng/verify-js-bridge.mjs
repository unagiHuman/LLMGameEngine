// node eng/verify-js-bridge.mjs <CoreCLR js-three folder> (GPU)
import {spawnSync} from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import assert from 'node:assert/strict';
const product=process.argv[2], dir=fs.mkdtempSync(path.join(os.tmpdir(),'bridge-'));
try {
  const exe=fs.readdirSync(product).find(f=>f.endsWith('.exe'));
  for(const f of fs.readdirSync(product)) if(!['src','.cache'].includes(f)) fs.cpSync(path.join(product,f),path.join(dir,f),{recursive:true});
  fs.mkdirSync(path.join(dir,'src'));
  fs.writeFileSync(path.join(dir,'src/index.html'),'<script type="module" src="./index.js"></script>');
  const cases=['contact','query','rate','shapes','offline-values','motion-dispose'];
  for(const c of cases) fs.copyFileSync(new URL('./verify-js-'+c+'.js',import.meta.url),path.join(dir,'src',c+'.js'));
  fs.writeFileSync(path.join(dir,'src/index.js'),cases.map(c=>"import './"+c+".js';").join('\n'));
  const r=spawnSync(path.join(dir,exe),['--capture',path.join(dir,'check.png'),'--size','400x400','--frames','5','--physics-threads','1'],{cwd:dir,encoding:'utf8',env:{...process.env,ENGINE_JS_CHECK_MOTION:'1'},timeout:30000});
  const log=r.stdout+r.stderr; console.log(log);
  assert.equal(r.status,0); assert.doesNotMatch(log,/FAIL/);
  assert.equal(log.match(/PASS /g)?.length,8);
  assert.match(log,/JS_MOTION_DISPOSE copies=[1-9]\d* kept=0/);
}finally{fs.rmSync(dir,{recursive:true,force:true});}
