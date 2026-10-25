from pathlib import Path
import json,subprocess,datetime
REPO=Path('/workspace/LLMGameEngine');ROOT=Path('/workspace/.cache/llmge-rice-next-20261015');RAW=REPO/'artifacts/physics-rice-next-cloud-20261015';SDK='/workspace/.tools/dotnet-10.0.401/dotnet';commands=[];results={}
for solver,shape in [('ccd','sphere'),('cached','capsule')]:
 for mode,product in [('before','baseline'),('after','round')]:
  name=f'{mode}-{solver}';cmd=[SDK,str(ROOT/product/'focused-product/Engine.Physics.RiceProbe.dll'),'--solver',solver,'--shape',shape,'--grains','64','--ticks','16','--identity','--profile','--output',str(RAW/name)]
  commands.append({'name':name,'command':cmd,'utc':datetime.datetime.now(datetime.timezone.utc).isoformat()});(RAW/'legacy-check-commands.json').write_text(json.dumps(commands,indent=2)+'\n')
  with (RAW/(name+'.log')).open('w') as log:subprocess.run(cmd,cwd=REPO,stdout=log,stderr=subprocess.STDOUT,check=True)
 a=json.loads((RAW/f'before-{solver}/report.json').read_text());b=json.loads((RAW/f'after-{solver}/report.json').read_text());assert (RAW/f'before-{solver}/final.rice.bin').read_bytes()==(RAW/f'after-{solver}/final.rice.bin').read_bytes()
 assert len(a['ProfileTicks'])==len(b['ProfileTicks'])==16
 for x,y in zip(a['ProfileTicks'],b['ProfileTicks']):assert x['Work']==y['Work'] and len(x['Work'])==29
 for r in [a,b]:assert r['Failure'] is None and r['ReplayExact'] and r['LoadExact'] and r['ReplayTicks']==16 and r['LoadSuffixTicks']==16
 results[solver]={'fullFinalSaveEqual':True,'allTick29StatisticsEqual':True,'ownReplayTicks':16,'ownLoadTicks':16,'saveSha256':b['SaveSha256'],'shape':shape,'grains':64,'ticks':16}
 print(solver,'strict numeric comparison passed',flush=True)
(RAW/'legacy-comparison.json').write_text(json.dumps(results,indent=2)+'\n')
