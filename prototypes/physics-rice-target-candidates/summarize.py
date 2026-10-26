from pathlib import Path
import json,statistics
from build import ROOT,RAW,REPO
out=REPO/'prototypes/physics-rice-target-candidates';groups={}
for group in ['grid-v2','coverage-known','coverage-symmetric','guard-l2','guard-planar','guard-both','final-grid']:
 a=json.loads((RAW/(group+'-analysis.json')).read_text());f=a['feature'];v={'snapshot':a['snapshot'],'feature':f,'adopted':group=='final-grid','windows':{},'cross':{}}
 for w in ['first','second']:
  v['windows'][w]={}
  for mode in ['none',f]:
   rows=[x for rep in ['a','b'] for x in json.loads((RAW/f'{group}-{mode}-{rep}-{w}/report.json').read_text())['Measured']];times=sorted(x['Milliseconds'] for x in rows);s=a['summary'][mode][w]
   v['windows'][w]['off' if mode=='none' else 'on']={k:s[k] for k in ['meanMs','medianMs','overBudget','gc','meanAllocatedBytes','qualityMax','targetMean']}
   v['windows'][w]['off' if mode=='none' else 'on'].update({'p95Ms':times[60],'maxMs':times[-1],'count':64,'phaseMeanMs':{k:s['meanPhases'][k]/1e6 for k in ['Preparation','Velocity','CoverageTreeQuery','MotionGuard']},'statisticsTotalsPerTrajectory':{k:sum(x['Statistics'][k] for x in rows)//2 for k in ['Substeps','SegmentRetries','BodyIntegrations','VelocitySolves','PositionRepairs']}})
  c=next(c for c in a['comparisons'] if c['left']==f'{group}-none-a-{w}' and c['right']==f'{group}-{f}-a-{w}')
  v['cross'][w]={'saveBytesEqual':c['saveBytesEqual'],'differentRows':c['exactRows']}
 m=json.loads((RAW/(a['snapshot']+'-runtime-product-manifest.json')).read_text());v['product']={k:m['files'][k] for k in ['Engine.Physics.dll','Engine.Physics.RiceRuntime.Probe.dll']};groups[group]=v
r={'conditions':json.loads((RAW/'conditions.json').read_text()),'scope':'Seven same-DLL ABBA groups, eight reports each (56 total); per report warm32, original input reload, measured32, own Replay32/Load16, unchanged double quality oracle. Two source trajectories are repeated, not 56 independent scenes. All OFF reports also byte-exact to prior unchanged numerical baseline. Guard focused late proof-path condition remains unverified/failed and guard is not adopted. Final adoption full Step mean is worse despite local gain; 64Hz not achieved.','groups':groups,'pairedStaticBuildCost':{'prototype':json.loads((RAW/'grid-cost-analysis.json').read_text()),'adoption':json.loads((RAW/'final-grid-cost-analysis.json').read_text())},'fixtures':{n:json.loads((RAW/n/file).read_text()) for n,file in [('grid-v2-focused','grid-target-fixtures.json'),('coverage-focused','coverage-leaf-fixtures.json'),('guard-v3-focused','bowl-target-fixtures.json'),('final-grid-focused','grid-simd-fixtures.json')]}}
r['conditions'].update({'startupOnly':True,'finalNormalCSharp':216,'finalNormalConfigs':7,'finalAdoption':'static grid SIMD only'})
r['fixtures']['final-grid-avx2-disabled']=json.loads((RAW/'final-grid-avx2-disabled/grid-simd-fixtures.json').read_text())
r['cgroupDeltas']=json.loads((RAW/'cgroup-deltas.json').read_text())
r['originalBaselineCross']={'reports':28,'rows':1792,'exactFullSave29Public42_17_7':True}
r['legacyCcd']={'freshGrains':64,'ticks':16,'fullFinalSaveExact':True,'allTickStatistics29Exact':True,'ownReplayTicks':16,'ownLoadSuffixTicks':16}
(out/'results.json').write_text(json.dumps(r,indent=2)+'\n')
for w in ['first','second']:
 x=groups['final-grid']['windows'][w];print(w,{m:{k:round(x[m][k],6) if isinstance(x[m][k],float) else x[m][k] for k in ['meanMs','medianMs','p95Ms','maxMs','overBudget']} for m in ['off','on']})
print('result bytes',(out/'results.json').stat().st_size)
