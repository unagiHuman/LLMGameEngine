from pathlib import Path
import subprocess,json,datetime,runpy,statistics
root=Path('/workspace/.cache/llmge-rice-hotspots-20261015');raw=Path('/workspace/LLMGameEngine/artifacts/physics-rice-hotspots-cloud-20261015');repo=Path('/workspace/LLMGameEngine');sdk='/workspace/.tools/dotnet-10.0.401/dotnet';dll=root/'profile-cost/product/Engine.Physics.RiceRuntime.Probe.dll';a=runpy.run_path(str(root/'audit-runs.py'));commands=[]
for profile,rep in [('true','a'),('false','a'),('false','b'),('true','b')]:
 for w in ['first','second']:
  name=f'profile-{profile}-{rep}-{w}';cmd=[sdk,str(dll),'--input',str(repo/f'artifacts/physics-rice-scan-cloud-20261011/baseline-before-{w}/final.rice.bin'),'--output',str(raw/name),'--profile',profile,'--label',name];commands.append({'name':name,'command':cmd})
(raw/'profile-run-order.json').write_text(json.dumps({'utc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'scope':'Same exact current Physics/Core DLL, same consumer; CollectTimings true,false,false,true independent process ABBA. Only Step clock; original warm32/reload/measured32; full own replay/load and oracle. No global PGO/GC change. Separate from fresh current4 time window.','commands':commands},indent=2)+'\n')
for c in commands:
 assert not (raw/c['name']).exists()
 with (raw/(c['name']+'.log')).open('w') as log:subprocess.run(c['command'],cwd=repo,stdout=log,stderr=subprocess.STDOUT,check=True)
 a['cross']('current-a-'+c['name'].split('-')[-1],c['name']);print(c['name'],'passed',flush=True)
summary={}
for profile in ['true','false']:
 summary[profile]={}
 for w in ['first','second']:
  rows=[x for rep in ['a','b'] for x in json.loads((raw/f'profile-{profile}-{rep}-{w}/report.json').read_text())['Measured']];times=sorted(x['Milliseconds'] for x in rows);summary[profile][w]={'meanMs':statistics.mean(times),'medianMs':statistics.median(times),'p95Ms':times[60],'maxMs':times[-1],'overBudget':sum(t>15.625 for t in times),'measuredGc':[sum(x[k] for x in rows) for k in ['Gen0','Gen1','Gen2']],'allocationMean':statistics.mean(x['AllocatedBytes'] for x in rows)}
(raw/'profile-analysis.json').write_text(json.dumps(summary,indent=2)+'\n');print(summary)
