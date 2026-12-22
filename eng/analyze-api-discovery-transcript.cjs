// Counts tool calls, not time, distinct incidents, or successful API discoveries.
const fs=require('fs');const path=require('path');
const base=require('os').homedir().replaceAll('\\','/')+'/UnityProj/LLMGameEngine/artifacts/threejs-comparison/runs/B-1';
const topics={shader:/shader|slang|expression|nativefunction/i,lighting_shadow:/shadow|lighting|sun|directional/i,text_hud:/\bhud\b|\btext\b|font|glyph|overlay/i,camera_input:/camera|viewpoint|mouse|keyboard|\binput\b/i,scene_objects:/scenegraph|scene.?builder|mesh|geometry|instance|terrain/i,tone_exposure:/tonemap|tone.map|exposure|reinhard|aces/i};
const actions={search:/\b(cat|head|tail|grep|rg|find-api|Get-Content|Select-String|Get-ChildItem|ls)\b/i,edit:/\b(patch|replace|write|edit|sed\s+-i|Set-Content|Out-File|WriteAllText|heredoc|cat\s+>)\b/i,repair:/\b(fix|error|failed|failure|missing|unsupported|invalid|diagnos|exception|typo)\b/i};
let calls=[];
for(const name of ['transcript.jsonl','transcript-2.jsonl']){
 let lineNo=0;for(const line of fs.readFileSync(path.join(base,name),'utf8').split(/\r?\n/)){
  lineNo++;if(!line)continue;let data;try{data=JSON.parse(line)}catch{continue}
  for(const item of data.message?.content??[]){if(item.type!=='tool_use')continue;
   const input=item.input??{}, text=JSON.stringify(input), identified=[];
   for(const [key,pattern] of Object.entries(topics))if(pattern.test(text))identified.push(key);
   const matched=[];for(const [key,pattern] of Object.entries(actions))if(pattern.test(text)||key==='search'&&['Read','Grep','Glob'].includes(item.name)||key==='edit'&&['Edit','Write'].includes(item.name))matched.push(key);
   if(identified.length&&matched.length)calls.push({file:name,line:lineNo,id:item.id,tool:item.name,topics:identified,actions:matched,description:String(input.description??'').slice(0,240)});
  }
 }
}
const summary={};for(const topic of Object.keys(topics)){summary[topic]={};for(const action of Object.keys(actions))summary[topic][action]=calls.filter(c=>c.topics.includes(topic)&&c.actions.includes(action)).length;}
console.log(JSON.stringify({method:'Tool-use input regex; overlapping topics/actions, commands may contain incidental text or several operations; search/edit/repair are indications, not proof of intention, success, or self-implementation.',topics:Object.fromEntries(Object.entries(topics).map(([k,v])=>[k,v.source])),actions:Object.fromEntries(Object.entries(actions).map(([k,v])=>[k,v.source])),totalMatchedCalls:calls.length,summary,calls},null,2));
