const fs=require('node:fs'),assert=require('node:assert/strict');
(async()=>{
 const [profile,output]=process.argv.slice(2),port=fs.readFileSync(profile+'/DevToolsActivePort','utf8').split(/\r?\n/)[0];
 const targets=await(await fetch('http://127.0.0.1:'+port+'/json/list')).json(),target=targets.find(t=>t.type==='page'&&t.url.startsWith('http://127.0.0.1:8807/'));assert(target);
 const socket=new WebSocket(target.webSocketDebuggerUrl);await new Promise((resolve,reject)=>{socket.addEventListener('open',resolve,{once:true});socket.addEventListener('error',reject,{once:true});});
 try{const response=new Promise((resolve,reject)=>{const timer=setTimeout(()=>reject(new Error('STATUS_TIMEOUT')),10000);socket.addEventListener('message',event=>{const m=JSON.parse(event.data);if(m.id===1){clearTimeout(timer);m.error?reject(new Error(JSON.stringify(m.error))):resolve(m.result);}});});
 socket.send(JSON.stringify({id:1,method:'Runtime.evaluate',params:{expression:'({status:document.querySelector("#status")?.textContent,report:document.querySelector("#report")?.textContent})',returnByValue:true}}));
 const result=await response;assert(!result.exceptionDetails);const value=result.result.value;let report;try{report=JSON.parse(value.report);}catch{}fs.writeFileSync(output,JSON.stringify({status:value.status,report},null,2));console.log(JSON.stringify({status:value.status,errors:report?.errors,stack:report?.failureStack,checks:report?.checks?.length,captures:report?.captures?.length,gpu:report?.gpu}));
 }finally{socket.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
