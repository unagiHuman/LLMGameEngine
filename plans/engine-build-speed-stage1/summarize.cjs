const fs=require('fs'), path=require('path');const root=__dirname;
const read=name=>{let p=path.join(root,name);return fs.existsSync(p)?fs.readFileSync(p,'utf8').replace(/^\uFEFF/,''):''};
const lines=name=>read(name).split(/\r?\n/).filter(Boolean).map(JSON.parse);
function annotate(name,start,seconds,sampleName=name){
  const from=Date.parse(start),to=from+seconds*1000;
  const all=lines(`${sampleName}-load.jsonl`), overlap=all.filter(s=>Date.parse(s.utc)>=from&&Date.parse(s.utc)-(s.sampleSeconds||0)*1000<=to);
  const samples=overlap.length?overlap:(all.length?[all.reduce((a,b)=>Math.abs(Date.parse(a.utc)-from)<Math.abs(Date.parse(b.utc)-from)?a:b)]:[]);
  const buildCommand=/(dotnet(?:\.exe)?["']?\s+(?:build|restore|publish|msbuild)\b|MSBuild\.dll|csc\.dll|(?:pwsh|powershell)(?:\.exe)?["']?.{0,100}-File\s+["']?\S*(?:build-game|build-product|eng[\\/]build))/i;
  const builds=samples.flatMap(s=>s.externalBuild).filter(p=>buildCommand.test(p.command));
  const cpus=samples.map(s=>s.cpuPercent).filter(n=>n!=null);
  return {name,startUtc:start,seconds:+seconds.toFixed(3),sampleKind:overlap.length?'overlapping':samples.length?'nearest-not-overlapping':'unavailable',samples:samples.length,cpuMin:cpus.length?+Math.min(...cpus).toFixed(2):null,cpuMax:cpus.length?+Math.max(...cpus).toFixed(2):null,locks:[...new Set(samples.map(s=>s.lock))],externalBuildSeen:!!builds.length,externalBuilds:builds.slice(0,5).map(({pid,name})=>({pid,name})),activeDetachedCompilerPossible:samples.some(s=>s.top.some(p=>p.name.toLowerCase()==='vbcscompiler'&&p.cpuPercent>.1))};
}
const timings=lines('timings.jsonl'), result=[];
for(const t of timings)result.push({...annotate(t.name,t.startUtc,t.seconds),exitCode:t.exitCode});
for(const t of timings.filter(x=>/^b-(prepare-cook|shader-cook|diagnostic-cook|change-cook)$/.test(x.name))){
 const marks=[...read(`${t.name}.log`).matchAll(/MEASURE_COOK (\S+) ([\d.]+)/g)];
 for(let i=1;i<marks.length;i++){
  const a=marks[i-1],b=marks[i],start=new Date(Date.parse(t.startUtc)+Math.max(0,+a[2]-2)*1000).toISOString();
  const row=annotate(`${t.name} :: ${a[1]} -> ${b[1]}`,start,(+b[2]-+a[2])+4,t.name);
  result.push({...row,seconds:+(+b[2]-+a[2]).toFixed(3),sampleKind:'approximate window includes process startup offset'});
 }
}
for(const rec of lines('new-dotnet-invocations.jsonl')){
 const start=Date.parse(rec.startUtc), parent=timings.find(t=>t.name.startsWith('new-')&&Date.parse(t.startUtc)<=start&&start<=Date.parse(t.startUtc)+t.seconds*1000);
 if(parent)result.push({...annotate(`${parent.name} :: ${rec.arguments.slice(0,2).join(' ')}`,rec.startUtc,rec.seconds,parent.name),exitCode:rec.exitCode});
}
for(const p of lines('new-slang-processes.jsonl')){
 const seconds=Math.max(0,(Date.parse(p.observedEndUtc)-Date.parse(p.observedStartUtc))/1000);
 const target=(p.command||'').match(/-target\s+(\S+)/i)?.[1]||'unknown';
 result.push({...annotate(`slang observed :: ${target} pid=${p.pid}`,p.observedStartUtc,seconds,'new-slang-trace'),sampledLowerBound:true,command:p.command});
}
for(const m of read('b-full-verification.log').matchAll(/MEASURE_VERIFY(?:_UI)? tag=(\S+) start=(\S+) seconds=([\d.]+)/g))result.push(annotate(`verify :: ${m[1]}`,m[2],+m[3],'b-full-verification'));
const audit=result.find(r=>r.name==='verify :: audit');
if(audit){
 const log=read('distribution/verification/logs/audit.stdout.log');let previous=0;
 const finish=log.match(/audit: complete, \d+ frames in (\d+) s/);
 const margin=finish?Math.max(3,audit.seconds-(+finish[1])+2):5;
 const milestone=(name,elapsed)=>{const approx=new Date(Date.parse(audit.startUtc)+Math.max(0,previous-margin)*1000).toISOString();const window=(elapsed-previous)+2*margin;const entry=annotate(`audit milestone :: ${name}`,approx,window,'b-full-verification');result.push({...entry,seconds:elapsed-previous,sampleKind:'approximate window includes clock offset and rounding',milestoneCumulativeSeconds:elapsed});previous=elapsed;};
 for(const m of log.matchAll(/audit: (time points done|sequences|crossing|extremes|drying \+ foam decay) \((\d+) s\)/g)){
  milestone(m[1],+m[2]);
 }
 if(finish)milestone('finish',+finish[1]);
}
const marks=[...read('b-zip-verification.log').matchAll(/\[measure-zip\] (.*?) ([\d.]+) s UTC=(\S+)/g)];
for(let i=1;i<marks.length;i++){let a=marks[i-1],b=marks[i];result.push(annotate(`zip :: ${a[1]} -> ${b[1]}`,a[3],+b[2]-a[2],'b-zip-verification'));}
fs.writeFileSync(path.join(root,'timing-summary.json'),JSON.stringify(result,null,2));
console.log('timings',result.length,'external-build-sampled',result.filter(r=>r.externalBuildSeen).length,'no-sample',result.filter(r=>!r.samples).length);
