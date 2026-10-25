const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict'),crypto=require('node:crypto');
const [root]=process.argv.slice(2),base=JSON.parse(fs.readFileSync(path.join(root,'CoreCLR-verification.json.scene.json'),'utf8')),results=[];
for(const runtime of ['CoreCLR','NativeAOT','Wasm']){
  const proof=JSON.parse(fs.readFileSync(path.join(root,runtime+'-verification.json.scene.json'),'utf8'));
  assert.equal(proof.status,'passed');assert.equal(proof.checks.length,25);
  assert.equal(crypto.createHash('sha256').update(proof.packet.sceneCanonicalJson).digest('hex'),proof.packet.sceneSha256);
  let maximumAbsoluteDifference=0,signedZeroComparisons=0;
  function compare(a,b,key='root'){
    if(typeof a==='number'&&typeof b==='number'){const delta=Math.abs(a-b);if(a===0&&b===0&&!Object.is(a,b))signedZeroComparisons++;maximumAbsoluteDifference=Math.max(maximumAbsoluteDifference,delta);assert(delta<=.00003+Math.max(Math.abs(a),Math.abs(b))*.000003,key+': numeric difference');return;}
    if(a&&b&&typeof a==='object'&&typeof b==='object'){assert.deepEqual(Object.keys(a),Object.keys(b),key);for(const k of Object.keys(a)){if(k==='sceneSha256')continue;compare(k==='sceneCanonicalJson'?JSON.parse(a[k]):a[k],k==='sceneCanonicalJson'?JSON.parse(b[k]):b[k],key+'.'+k);}return;}
    assert.deepEqual(a,b,key);
  }
  compare(base,proof);results.push({runtime,checks:proof.checks.length,maximumAbsoluteDifference,signedZeroComparisons});
}
const report={status:'passed',results,scope:'Actual per-runtime SceneGraph / Primitive mesh / material / camera / transformed light / LOD packets; individual hashes verified; numeric tolerance 3e-5 absolute + 3e-6 relative.'};
fs.writeFileSync(path.join(root,'scene-comparison.json'),JSON.stringify(report,null,2),{flag:'wx'});console.log(JSON.stringify(report));
