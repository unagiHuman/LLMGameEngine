const fs=require('fs'),path=require('path');
const root='C:/Users/tiger/UnityProj/LLMGameEngine', base=path.join(root,'artifacts/threejs-comparison/runs/B-1');
const found=[];
for(const name of ['transcript.jsonl','transcript-2.jsonl'])for(const [index,line] of fs.readFileSync(path.join(base,name),'utf8').split(/\r?\n/).entries()){
 if(!line)continue;let r;try{r=JSON.parse(line)}catch{continue}
 for(const c of r.message?.content??[]){if(c.type!=='tool_use')continue;const input=c.input??{};const command=input.command??input.script??'';const description=input.description??'';
 if(typeof command==='string'&&/nativeaot|verify-game\.ps1|package-game\.ps1|\.zip|--audit|dotnet publish|verify\.ps1/i.test(command+' '+description))found.push({file:name,line:index+1,timestamp:r.timestamp,name:c.name,description,command});}
}
const out=path.join(root,'artifacts/engine-release-verify-speed/stage1');fs.mkdirSync(out,{recursive:true});fs.writeFileSync(path.join(out,'transcript-commands.json'),JSON.stringify(found,null,2));
for(const x of found.slice(-45))console.log(`${x.file}:${x.line} ${x.timestamp??''} ${x.description}\n${x.command.slice(0,1000).replace(/\s+/g,' ')}\n`);
