const fs=require('node:fs'),assert=require('node:assert/strict');
(async()=>{
 const [profile,url,output]=process.argv.slice(2),port=fs.readFileSync(profile+'/DevToolsActivePort','utf8').split(/\r?\n/)[0];
 const targets=await (await fetch('http://127.0.0.1:'+port+'/json/list')).json(),target=targets.find(t=>t.type==='page'&&t.url===url);assert(target,'isolated test page missing');
 const socket=new WebSocket(target.webSocketDebuggerUrl);await new Promise((resolve,reject)=>{socket.addEventListener('open',resolve,{once:true});socket.addEventListener('error',reject,{once:true});});
 try{
  let result;
  for(let id=1;id<=40;id++){
   const reply=new Promise((resolve,reject)=>{const timer=setTimeout(()=>reject(new Error('GPU_PROBE_TIMEOUT')),10000);const listener=event=>{const message=JSON.parse(event.data);if(message.id===id){clearTimeout(timer);socket.removeEventListener('message',listener);message.error?reject(new Error(JSON.stringify(message.error))):resolve(message.result);}};socket.addEventListener('message',listener);});
   socket.send(JSON.stringify({id,method:'Runtime.evaluate',params:{expression:'(async()=>{if(!navigator.gpu)return {pending:true,url:location.href,secure:isSecureContext,ready:document.readyState};const adapter=await navigator.gpu.requestAdapter();if(!adapter)throw new Error("NO_ADAPTER");const info=adapter.info;return {vendor:info.vendor,architecture:info.architecture,device:info.device,description:info.description,isFallbackAdapter:info.isFallbackAdapter??adapter.isFallbackAdapter??null};})()',awaitPromise:true,returnByValue:true}}));
   result=await reply;if(!result.exceptionDetails&&!result.result?.value?.pending)break;await new Promise(resolve=>setTimeout(resolve,250));
  }
  assert(!result.exceptionDetails,JSON.stringify(result.exceptionDetails));const info=result.result.value;assert(!info.pending,JSON.stringify(info));assert.equal(info.isFallbackAdapter,false,'software fallback adapter');fs.writeFileSync(output,JSON.stringify({status:'passed',...info},null,2));
 }finally{socket.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
