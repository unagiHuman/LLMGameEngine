from pathlib import Path
import json,runpy,collections
ROOT=Path('/workspace/.cache/llmge-rice-priority-20261015');RAW=Path('/workspace/LLMGameEngine/artifacts/physics-rice-priority-cloud-20261015');d=runpy.run_path(str(ROOT/'trial.py'));out={}
for w in ['first','second']:
 a=RAW/f'proof-off-a-{w}';r=json.loads((a/'report.json').read_text());out[w]={}
 for mode,rep in [('off','b'),('on','a'),('on','b')]:
  b=RAW/f'proof-{mode}-{rep}-{w}';s=json.loads((b/'report.json').read_text());changes={};differentSaves=[];examples={}
  for phase,key in [('warm','Warm'),('measured','Measured')]:
   ta,tb=d['saves'](a,phase),d['saves'](b,phase)
   for i,(x,y) in enumerate(zip(r[key],s[key])):
    if ta[i]!=tb[i]:differentSaves.append([phase,i])
    for g in d['GROUPS']:
     for k,v in x[g].items():
      if v!=y[g][k]:
       name=g+'.'+k;changes[name]=changes.get(name,0)+1;examples.setdefault(name,[phase,i,v,y[g][k]])
  out[w][mode+'-'+rep]={'differentFullSaves':differentSaves,'changedFields':changes,'firstDifferences':examples}
(RAW/'proof-exhaustive-cross.json').write_text(json.dumps(out,indent=2)+'\n');d['aggregate']('proof')
for w,v in out.items():print(w,{k:{'saveDifferences':len(t['differentFullSaves']),'changedFields':list(t['changedFields'])} for k,t in v.items()})
