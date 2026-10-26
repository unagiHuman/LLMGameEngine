from pathlib import Path
import json,subprocess,datetime
ROOT=Path('/workspace/.cache/llmge-rice-priority-20261015');REPO=Path('/workspace/LLMGameEngine');RAW=REPO/'artifacts/physics-rice-priority-cloud-20261015';SDK='/workspace/.tools/dotnet-10.0.401/dotnet';commands=[]
for name,product,args in [('proof-fixtures-v2','proof-fixture-v2',['--solver','adaptive','--shape','sphere','--ticks','1','--combined-budget-fixtures']),('before-ccd','baseline',['--solver','ccd','--shape','sphere','--grains','64','--ticks','16','--identity','--profile']),('after-ccd','jit',['--solver','ccd','--shape','sphere','--grains','64','--ticks','16','--identity','--profile'])]:
 cmd=[SDK,str(ROOT/product/'focused-product/Engine.Physics.RiceProbe.dll'),*args,'--output',str(RAW/name)];meta={'name':name,'command':cmd,'utc':datetime.datetime.now(datetime.timezone.utc).isoformat()};commands.append(meta);(RAW/'final-check-commands.json').write_text(json.dumps(commands,indent=2)+'\n')
 with (RAW/(name+'.log')).open('w') as log:p=subprocess.run(cmd,cwd=REPO,stdout=log,stderr=subprocess.STDOUT)
 meta['exitCode']=p.returncode;(RAW/'final-check-commands.json').write_text(json.dumps(commands,indent=2)+'\n');print(name,'exit',p.returncode,flush=True)
 if name!='proof-fixtures-v2':assert p.returncode==0
old=json.loads((RAW/'before-ccd/report.json').read_text());new=json.loads((RAW/'after-ccd/report.json').read_text());assert (RAW/'before-ccd/final.rice.bin').read_bytes()==(RAW/'after-ccd/final.rice.bin').read_bytes()
assert len(old['ProfileTicks'])==len(new['ProfileTicks'])==16
for x,y in zip(old['ProfileTicks'],new['ProfileTicks']):assert x['Work']==y['Work'] and len(x['Work'])==29
for r in [old,new]:assert r['Failure'] is None and r['ReplayExact'] and r['LoadExact'] and r['ReplayTicks']==16 and r['LoadSuffixTicks']==16 and r['MaximumEscapedGrains']==0
result={'scope':'Fresh SphereCcd 64 grains, 16Tick no toss, same consumer and exact baseline/JIT numerical DLLs, clocks not cross-equality fields.','fullFinalSaveEqual':True,'allTick29StatisticsEqual':True,'ownReplayTicks':16,'ownLoadSuffixTicks':16,'finalSaveSha256':new['SaveSha256'],'maximumPairMm':[old['MaximumPairPenetrationMillimetres'],new['MaximumPairPenetrationMillimetres']],'maximumBowlMm':[old['MaximumBowlPenetrationMillimetres'],new['MaximumBowlPenetrationMillimetres']]};(RAW/'ccd-comparison.json').write_text(json.dumps(result,indent=2)+'\n');print('oldCCD strict numeric comparison passed')
