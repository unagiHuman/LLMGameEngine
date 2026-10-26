from pathlib import Path
import json,subprocess,datetime
REPO=Path('/workspace/LLMGameEngine');ROOT=Path('/workspace/.cache/llmge-rice-next-20261015');RAW=REPO/'artifacts/physics-rice-next-cloud-20261015';SDK='/workspace/.tools/dotnet-10.0.401/dotnet';results={};commands=[]
for solver,shape in [('ccd','sphere'),('cached','capsule')]:
 name='combined-'+solver;cmd=[SDK,str(ROOT/'combined/focused-product/Engine.Physics.RiceProbe.dll'),'--solver',solver,'--shape',shape,'--grains','64','--ticks','16','--identity','--profile','--output',str(RAW/name)];commands.append({'command':cmd,'utc':datetime.datetime.now(datetime.timezone.utc).isoformat()});(RAW/'combined-legacy-commands.json').write_text(json.dumps(commands,indent=2)+'\n')
 with (RAW/(name+'.log')).open('w') as log:subprocess.run(cmd,cwd=REPO,stdout=log,stderr=subprocess.STDOUT,check=True)
 a=json.loads((RAW/f'before-{solver}/report.json').read_text());b=json.loads((RAW/name/'report.json').read_text());assert (RAW/f'before-{solver}/final.rice.bin').read_bytes()==(RAW/name/'final.rice.bin').read_bytes()
 for x,y in zip(a['ProfileTicks'],b['ProfileTicks']):assert x['Work']==y['Work'] and len(x['Work'])==29
 assert b['ReplayExact'] and b['LoadExact'] and b['ReplayTicks']==16 and b['LoadSuffixTicks']==16
 results[solver]={'fullFinalSaveEqual':True,'allTick29StatisticsEqual':True,'ownReplayTicks':16,'ownLoadTicks':16,'saveSha256':b['SaveSha256'],'shape':shape,'grains':64,'ticks':16};print(name,'strict numeric comparison passed',flush=True)
(RAW/'combined-legacy-comparison.json').write_text(json.dumps(results,indent=2)+'\n')
