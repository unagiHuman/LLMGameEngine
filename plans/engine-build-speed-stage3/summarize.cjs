const fs=require('fs'),path=require('path'),root=__dirname;
function lines(p){const f=path.join(root,p);return fs.existsSync(f)?fs.readFileSync(f,'utf8').replace(/^\uFEFF/,'').split(/\r?\n/).filter(Boolean).map(JSON.parse):[]}
const sources=[['timings.jsonl',t=>`${t.name}-load.jsonl`],['session-timings.jsonl',()=>`session-load.jsonl`],['session-two-timings.jsonl',()=>`session-two-load.jsonl`],['scene-session-timings.jsonl',()=>`scene-session-load.jsonl`],['scene-session-two-timings.jsonl',()=>`scene-session-two-load.jsonl`],['repeat-timings.jsonl',()=>`repeat-load.jsonl`],['repeat2-timings.jsonl',()=>`repeat2-load.jsonl`]];
const result=[];for(const [file,source] of sources)for(const t of lines(file)){
 const start=Date.parse(t.startUtc),end=start+t.seconds*1000,all=lines(source(t));
 const hit=all.filter(s=>Date.parse(s.utc)>=start&&Date.parse(s.utc)-(s.sampleSeconds||0)*1000<=end);
 const ss=hit.length?hit:all.length?[all.reduce((a,b)=>Math.abs(Date.parse(a.utc)-start)<Math.abs(Date.parse(b.utc)-start)?a:b)]:[];
 const actual=ss.flatMap(s=>s.externalBuild).filter(p=>!(/\/nodemode:|VBCSCompiler/i.test(p.command))&&/(dotnet(?:\.exe)?["']?\s+(?:build|restore|publish|msbuild)\b|csc\.dll|(?:pwsh|powershell)(?:\.exe)?["']?.{0,100}-File\s+["']?\S*(?:build-game|build-product|eng[\\/]build))/i.test(p.command));
 const possible=ss.some(s=>s.externalBuild.some(p=>/\/nodemode:|VBCSCompiler/i.test(p.command))&&s.top.some(p=>/dotnet|VBCSCompiler/i.test(p.name)&&p.cpuPercent>.1));
 const c=ss.map(s=>s.cpuPercent).filter(x=>x!=null);result.push({name:t.name,seconds:t.seconds,startUtc:t.startUtc,sampleKind:hit.length?'overlapping':ss.length?'nearest-not-overlapping':'unavailable',samples:ss.length,cpuMin:c.length?Math.min(...c):null,cpuMax:c.length?Math.max(...c):null,locks:[...new Set(ss.map(s=>s.lock))],processInventory:ss.length&&ss.every(s=>s.processInventory==='ok')?'ok':'unavailable',otherBuildObserved:actual.length?true:ss.length&&ss.every(s=>s.processInventory==='ok')?false:null,compilerOrServerPossible:possible});
}
fs.writeFileSync(path.join(root,'timing-summary.json'),JSON.stringify(result,null,2));console.log(`${result.length} timings; ${result.filter(x=>x.otherBuildObserved).length} with other builds observed`);
