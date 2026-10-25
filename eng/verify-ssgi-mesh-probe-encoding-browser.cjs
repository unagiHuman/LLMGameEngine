const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
(async()=>{
 const [profile,url,output]=process.argv.slice(2),port=fs.readFileSync(path.join(profile,'DevToolsActivePort'),'utf8').split(/\r?\n/)[0];
 const targets=await(await fetch('http://127.0.0.1:'+port+'/json/list')).json(),target=targets.find(t=>t.type==='page'&&t.url===url);assert(target,'own encoding fixture tab missing');
 const socket=new WebSocket(target.webSocketDebuggerUrl);await new Promise((resolve,reject)=>{socket.addEventListener('open',resolve,{once:true});socket.addEventListener('error',reject,{once:true});});
 let id=0;const pending=new Map();socket.addEventListener('message',e=>{const m=JSON.parse(e.data),p=pending.get(m.id);if(p){pending.delete(m.id);clearTimeout(p.timer);m.error?p.reject(Error(JSON.stringify(m.error))):p.resolve(m.result);}});
 const send=(method,params)=>new Promise((resolve,reject)=>{const n=++id,timer=setTimeout(()=>reject(Error('encoding CDP timeout')),10000);pending.set(n,{resolve,reject,timer});socket.send(JSON.stringify({id:n,method,params}));});
 try{
  for(let i=0;i<300;i++){
   const result=await send('Runtime.evaluate',{expression:'document.querySelector("#report")?.textContent',returnByValue:true});assert(!result.exceptionDetails);
   const state=result.result.value;if(state){let report;try{report=JSON.parse(state);}catch{}
    if(report?.status==='passed'||report?.status==='failed'){fs.writeFileSync(output,JSON.stringify(report,null,2));assert.equal(report.status,'passed',JSON.stringify(report));assert.equal(report.checks.length,4);assert.equal(report.errors.length,0);console.log(JSON.stringify({status:report.status,checks:report.checks.length,maximumError:report.maximumError}));return;}
   }
   await new Promise(resolve=>setTimeout(resolve,100));
  }
  throw Error('encoding GPU fixture timeout');
 }finally{socket.close();for(const p of pending.values())clearTimeout(p.timer);}
})().catch(e=>{console.error(e);process.exitCode=1;});
