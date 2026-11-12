const fs=require('fs'),crypto=require('crypto'),path=require('path');
const root='C:/Users/tiger/UnityProj/LLMGameEngine',base=path.join(root,'artifacts/worktrees/engine-iteration/artifacts/rv-b1/deliverables');
const a=fs.readFileSync(path.join(base,'before1/CoastalShallows/CoastalShallows.exe')),b=fs.readFileSync(path.join(base,'before2/CoastalShallows/CoastalShallows.exe'));
let differing=0,first=[],ranges=[],last=-2;for(let i=0;i<Math.min(a.length,b.length);i++)if(a[i]!==b[i]){differing++;if(first.length<16)first.push({offset:i,before:a[i],after:b[i]});if(ranges.length<64){if(i===last+1)ranges[ranges.length-1].end=i;else ranges.push({start:i,end:i})}last=i}
function pe(x){const offset=x.readUInt32LE(60);return {offset,timestamp:x.readUInt32LE(offset+8),checksum:x.readUInt32LE(offset+24+64)}}
const result={lengths:[a.length,b.length],sha256:[crypto.createHash('sha256').update(a).digest('hex'),crypto.createHash('sha256').update(b).digest('hex')],differingBytes:differing,firstDifferences:first,firstRanges:ranges,pe:[pe(a),pe(b)]};
fs.writeFileSync(path.join(root,'artifacts/engine-release-verify-speed/stage1/b-aot-difference.json'),JSON.stringify(result,null,2));console.log(JSON.stringify({lengths:result.lengths,differingBytes:differing,firstDifferences:first.slice(0,4),pe:result.pe}));
