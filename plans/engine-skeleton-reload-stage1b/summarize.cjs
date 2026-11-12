const fs=require('fs'),path=require('path');
const root='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-skeleton-reload/stage1b';
function lines(file){let p=path.join(root,file);return fs.existsSync(p)?fs.readFileSync(p,'utf8').replace(/^\uFEFF/,'').split(/\r?\n/).filter(Boolean).map(JSON.parse):[]}
function detail(start,end,samples){
 let hit=samples.filter(s=>Date.parse(s.utc)>=start&&Date.parse(s.utc)-(s.sampleSeconds||0)*1000<=end);
 let ss=hit.length?hit:samples.length?[samples.reduce((a,b)=>Math.abs(Date.parse(a.utc)-start)<Math.abs(Date.parse(b.utc)-start)?a:b)]:[];
 // The parent Codex command contains the user's entire prompt, including both
 // track paths; it is not evidence that either track was running.
 let external=ss.flatMap(s=>s.externalBuild||[]).filter(p=>!/^codex(?:\.exe)?$/i.test(p.name||''));
 // An unrelated observer may wait for the replay's last-message file; that is
 // not a replay process. Build classification requires an actual build process
 // or a PowerShell -File entry, rather than any command mentioning a filename.
 let replay=external.filter(p=>/rp-b1-|threejs-b1-replay(?!-last-message)/i.test(p.command||''));
 let actual=external.filter(p=>!/\/nodemode:|VBCSCompiler/i.test(p.command||'')).filter(p=>/^(ilc|link|csc)\.exe$/i.test(p.name||'')||(/^dotnet(?:\.exe)?$/i.test(p.name||'')&&/(?:^|[\\/])dotnet(?:\.exe)?["']?\s+(?:build|restore|publish|msbuild)(?=\s|$)|[\\/](?:MSBuild|csc)\.dll\b/i.test(p.command||''))||(/^pwsh(?:\.exe)?$/i.test(p.name||'')&&/^(?:"[^"]*pwsh(?:\.exe)?"|pwsh(?:\.exe)?)(?:\s+-[A-Za-z]+)*\s+-File\s+["']?[^"\r\n]*?(?:(?:build-game|build-product|export-binary-sdk|publish-engine-sdk)\.ps1(?:["'\s]|$)|engine\.ps1["']?\s+sdk\s+build\b)/i.test(p.command||'')));
 let possible=ss.some(s=>(s.externalBuild||[]).some(p=>/\/nodemode:|VBCSCompiler/i.test(p.command||'')&&(s.top||[]).some(q=>q.pid===p.pid&&q.cpuPercent>.1)));
 let cpus=ss.map(s=>s.cpuPercent).filter(v=>v!=null);
 return {sampleKind:hit.length?'overlapping':ss.length?'nearest-not-overlapping':'unavailable',samples:ss.length,cpuMin:cpus.length?Math.min(...cpus):null,cpuMax:cpus.length?Math.max(...cpus):null,locks:[...new Set(ss.map(s=>s.lock))],processInventory:ss.length&&ss.every(s=>s.processInventory==='ok')?'ok':'unavailable',otherBuildObserved:actual.length?true:ss.length&&ss.every(s=>s.processInventory==='ok')?false:null,replayObserved:replay.length?true:ss.length&&ss.every(s=>s.processInventory==='ok')?false:null,integrationObserved:external.some(p=>/engine-integration/i.test(p.command||''))?true:ss.length&&ss.every(s=>s.processInventory==='ok')?false:null,compilerOrServerPossible:possible};
}
let result=[],segments=[],processes=[];
for(const t of lines('timings.jsonl')){
 let start=Date.parse(t.startUtc),end=Date.parse(t.endUtc),parent=t.name.startsWith('swap-')?'integration':/^feedback-edit-[12]$/.test(t.name)?'private-feedback':t.name,samples=lines(`${parent}-load.jsonl`),events=parent!==t.name?[]:lines(`${t.name}-events.jsonl`);
 result.push({...t,...detail(start,end,samples)});
 let observed=new Map();for(const sample of samples.filter(s=>Date.parse(s.utc)>=start&&Date.parse(s.utc)-(s.sampleSeconds||0)*1000<=end))for(const p of sample.children||[]){let command=p.command||'',label=null;if(/--verify-binary-sdk/i.test(command))label='sdk-verify';else if(/\bilc(?:\.exe)?[" ]/i.test(command)||/^ilc(?:\.exe)?$/i.test(p.name))label='native-ilc';else if(/^link(?:\.exe)?$/i.test(p.name))label='native-link';else if(/dotnet(?:\.exe)?["']?\s+publish\b/i.test(command))label='dotnet-publish';else if(/dotnet(?:\.exe)?["']?\s+build\b/i.test(command))label='dotnet-build';else if(/CoastalShallows\.dll.*--cook/i.test(command))label='b-cook';if(!label)continue;let key=`${p.pid}:${label}`;if(!observed.has(key))observed.set(key,{pid:p.pid,label,command,first:sample.utc,last:sample.utc,samples:0});let v=observed.get(key);v.last=sample.utc;v.samples++}
 for(const p of observed.values()){let a=Date.parse(p.first),b=Date.parse(p.last);processes.push({measurement:t.name,...p,observedSeconds:(b-a)/1000,precision:'sampled; start/end may lie outside observed interval',...detail(a,b,samples)})}
 let marks=[];
 if(/^b-.*-build$/.test(t.name)){for(const e of events)if(/^== [123]\/3/.test(e.line))marks.push({name:e.line,time:Date.parse(e.utc)});}
 if(/^b-.*-verify$/.test(t.name)){marks.push({name:'start-to-integrity',time:start});for(const e of events)if(/^(integrity|cli|audit|stats|ui|summary):/.test(e.line))marks.push({name:e.line.split(':')[0],time:Date.parse(e.utc)});}
 for(let i=0;i+1<marks.length;i++){let a=marks[i],b=marks[i+1];segments.push({measurement:t.name,name:a.name,startUtc:new Date(a.time).toISOString(),endUtc:new Date(b.time).toISOString(),seconds:(b.time-a.time)/1000,...detail(a.time,b.time,samples)})}
 let pending=new Map();for(const e of events){let m=/^RV_(VALIDATION|PACKAGE)_(START|END) (.+)$/.exec(e.line);if(!m)continue;let key=`${m[1]}:${m[3]}`,time=Date.parse(e.utc);if(m[2]==='START')pending.set(key,time);else if(pending.has(key)){let a=pending.get(key);segments.push({measurement:t.name,name:key,startUtc:new Date(a).toISOString(),endUtc:new Date(time).toISOString(),seconds:(time-a)/1000,...detail(a,time,samples)});pending.delete(key)}}
 for(const e of events){let m=/^(GAME_BUILD_TIMING|GAME_COOK_TIMING)\s+(\S+)\s+([0-9.]+)ms/.exec(e.line)||/^(SDK_FLOW_LOCK_MS|SDK_FLOW_VERIFY_MS)\s+([0-9.]+)/.exec(e.line);if(!m)continue;let end=Date.parse(e.utc),seconds=Number(m[m.length-1])/1000,start=end-seconds*1000;segments.push({measurement:t.name,name:m[0].replace(/\s+[0-9.]+(?:ms)?$/,''),startUtc:new Date(start).toISOString(),endUtc:new Date(end).toISOString(),seconds,...detail(start,end,samples)})}
}
for(const name of fs.readdirSync(root).filter(x=>/^new-(before1|before1r|before2|after1|after2)-binlog\.json$/.test(x))){
 const measurement=name.replace('-binlog.json','-build'),samples=lines(`${measurement}-load.jsonl`),parsed=JSON.parse(fs.readFileSync(path.join(root,name),'utf8').replace(/^\uFEFF/,''));
 for(const span of Array.isArray(parsed)?parsed:[parsed]){let start=Date.parse(span.Start),end=Date.parse(span.End);if(!Number.isFinite(start)||!Number.isFinite(end)||end<start)continue;segments.push({measurement,name:`binlog:${span.Kind}:${span.Name}`,startUtc:new Date(start).toISOString(),endUtc:new Date(end).toISOString(),seconds:span.Seconds,succeeded:span.Succeeded,...detail(start,end,samples)})}
}
fs.writeFileSync(path.join(root,'timing-summary.json'),JSON.stringify(result,null,2));fs.writeFileSync(path.join(root,'timing-segments.json'),JSON.stringify(segments,null,2));fs.writeFileSync(path.join(root,'process-spans.json'),JSON.stringify(processes,null,2));console.log(`${result.length} timings; ${segments.length} stages; ${processes.length} sampled processes`);
