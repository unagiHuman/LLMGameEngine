const fs=require('node:fs'),path=require('node:path');
const [site]=process.argv.slice(2);if(!fs.existsSync(path.join(site,'SurfaceGame.wasm')))throw Error('Actual game required');
fs.writeFileSync(path.join(site,'light-reload-check.html'),'<!doctype html><meta charset="utf-8"><title>Light Reload check</title><style>body{background:#101a27;color:white;font:16px system-ui}canvas{display:block;width:960px;height:540px}pre{white-space:pre-wrap}</style><h1>Light Reload / 実GPU確認</h1><button id="run">実行</button><canvas width="960" height="540"></canvas><pre id="report">待機中</pre><script src="./SurfaceGame.js"></script><script type="module" src="./light-reload-check.mjs"></script>');
fs.writeFileSync(path.join(site,'light-reload-check.mjs'),String.raw`
import {WasmGameHost} from './game-host.mjs';
import {HostLabRenderer} from './gpu-scene.mjs';
const canvas=document.querySelector('canvas'),output=document.querySelector('#report');
document.querySelector('#run').onclick=async()=>{
  document.querySelector('#run').disabled=true;const report={status:'running',checks:[]};let host,renderer;
  const check=(ok,name)=>{if(!ok)throw Error(name);report.checks.push(name);};
  const post=async data=>{const r=await fetch('/evidence',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data)});if(!r.ok)throw Error('Evidence '+r.status);};
  try{
    const module=await createHostLab();host=new WasmGameHost(module);renderer=new HostLabRenderer(module);await renderer.initialize(canvas);host.view(0);await renderer.draw();
    const saved=host.save(),view=JSON.stringify([host.state().eye,host.state().yaw,host.state().pitch]),before=await renderer.capture();
    await post({kind:'capture',label:'reload-before',png:before,state:host.state()});
    const generation=await renderer.reload('./reloads/candidate/');await renderer.draw();const accepted=await renderer.capture();
    check(accepted!==before,'Cook light values change actual pixels');
    const fill=()=>renderer.text('_host_scene_lights').lights.find(l=>l.id==='fill');
    check(JSON.stringify(fill().position)==='[6,3,3]'&&fill().linearColor[0]===1,'C# basis uses accepted cooked position and color');
    check(host.save()===saved&&JSON.stringify([host.state().eye,host.state().yaw,host.state().pitch])===view,'Host checkpoint and camera retained');
    await post({kind:'capture',label:'reload-after',png:accepted,state:{...host.state(),fill:fill()}});
    let rejected=false;try{await renderer.reload('./reloads/gpu-invalid-original/');}catch(e){rejected=true;report.gpuRejection=e.message;}
    check(rejected&&renderer.generation===generation,'different-basis invalid WGSL candidate rejects without generation change');await renderer.draw();
    check(JSON.stringify(fill().position)==='[6,3,3]'&&fill().linearColor[0]===1,'failed GPU preparation restores previous C# light basis');
    const retained=await renderer.capture();check(retained===accepted,'accepted canvas PNG retained exactly after GPU rejection');
    await post({kind:'capture',label:'reload-gpu-rejected',png:retained,state:{...host.state(),fill:fill()}});
    rejected=false;try{await renderer.reload('./reloads/invalid/');}catch{rejected=true;}await renderer.draw();
    check(rejected&&await renderer.capture()===accepted,'corrupt receipt retains actual pixels');check(renderer.errors.length===0,'no unhandled GPU errors');
    report.acceptedGeneration=generation;report.fill=fill();await renderer.dispose();host.dispose();
    check(renderer.report.ownedResources===0&&renderer.report.logicalGpuBytes===0,'all accepted and failed GPU resources released');report.status='passed';report.gpu=renderer.report;
    await post({kind:'report',label:'browser-reload',report});
  }catch(e){report.status='failed';report.error=e.stack;await renderer?.dispose().catch(()=>{});host?.dispose();await post({kind:'report',label:'browser-failure',report}).catch(()=>{});}
  output.textContent=JSON.stringify(report,null,2);
};
`);
console.log('Light Reload diagnostic page prepared');
