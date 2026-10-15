from pathlib import Path
import hashlib,json,math,os,statistics
REPO=Path(__file__).resolve().parents[2];RAW=Path(os.environ.get('RICE_FIXED50_RAW',str(REPO/'artifacts/physics-rice-fixed50-cloud-20261015')))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest()
out={'parent':'4489fbfd44157d01537277a013d594e55b546bdc','scope':'Actual fixed50 integration, half-second independent-process windows at 2s/4s; different-rate trajectories are not equal-work optimization comparisons. Linux managed CPU only.','rates':{},'seeds':{},'fixtures':{},'lab':{},'compatibility':[],'source':json.loads((RAW/'v1-source-manifest.json').read_text()),'products':{}}
for hz in (50,64):
 out['rates'][str(hz)]={}
 for w in ('first','second'):
  reports=[json.loads((RAW/f'hz{hz}-{rep}-{w}/report.json').read_text()) for rep in ('a','b')]
  for r in reports:
   assert r['Status']=='passed' and r['FixedTicksPerSecond']==hz and r['BudgetMilliseconds']==1000/hz
   assert r['ReplayTicks']==hz//2 and r['LoadSuffixTicks']==hz//2-hz//4
  rows=[t for r in reports for t in r['Measured']];times=sorted(t['Milliseconds'] for t in rows);budget=1000/hz
  out['rates'][str(hz)][w]={'samples':len(times),'meanMs':statistics.mean(times),'medianMs':statistics.median(times),'p95Ms':times[math.ceil(len(times)*.95)-1],'maxMs':max(times),'budgetMs':budget,'overBudget':sum(t>budget for t in times),'estimatedStepWallMsPerSimulatedSecond':statistics.mean(times)*hz,'gc':[sum(t[k] for t in rows) for k in ('Gen0','Gen1','Gen2')],'allocatedMeanBytes':statistics.mean(t['AllocatedBytes'] for t in rows),'coldFirstWarmStepMs':[r['Warm'][0]['Milliseconds'] for r in reports],'qualityMax':{k:max(t['Quality'][k] for t in rows) for k in ('PairMillimetres','BowlMillimetres','FloorMillimetres')},'workMeans':{g:{k:statistics.mean(t[g][k] for t in rows) for k in rows[0][g]} for g in ('Statistics','AdaptiveWork','CoverageWork','GeometryWork')}}
 seed=json.loads((RAW/f'seeds-{hz}/seed-report.json').read_text());assert seed['Status']=='passed' and seed['Tick']==4*hz
 out['seeds'][str(hz)]={'ticks':seed['Tick'],'allTickIndependentQualityPassed':True,'qualityMax':{k:max(t[k] for t in seed['Quality']) for k in ('PairMillimetres','BowlMillimetres','FloorMillimetres')},'inputs':{w:{'tick':(2 if w=='first' else 4)*hz,'sha256':sha(RAW/f'seeds-{hz}/{w}.rice.bin')} for w in ('first','second')}}
for w in ('first','second'):
 p=RAW/('legacy64-'+w)/'report.json';r=json.loads(p.read_text());assert r['Status']=='passed' and r['FixedTicksPerSecond']==64;out['compatibility'].append({'name':p.parent.name,'replay':r['ReplayTicks'],'loadSuffix':r['LoadSuffixTicks'],'fullSaveStatisticsPublicWorkExactToPriorOriginal':True})
for name,filename in [('fixed50-fixtures','fixed50-fixtures.json'),('fixed-loop-fixtures','loop-report.json')]:out['fixtures'][name]=json.loads((RAW/name/filename).read_text())
for name in ('lab-default50','lab-explicit64','lab-load50'):
 r=json.loads((RAW/name/'summary.json').read_text());out['lab'][name]={k:r[k] for k in ('Tick','SimulationSeconds','FixedTicksPerSecond','BudgetMilliseconds','Failure')}
out['lab']['explicitMismatchedLoadRateRejected']=json.loads((RAW/'lab-load-rate-refusal-command.json').read_text())['exitCode']==1
p=json.loads((RAW/'public-default50-matched/report.json').read_text());out['publicProbeMatched']={k:p[k] for k in ('Tick','FixedTicksPerSecond','BudgetMilliseconds','ReplayExact','LoadExact','NegativeAndCopyChecks','Failure')}
for target in ('runtime','focused','lab'):out['products'][target]=json.loads((RAW/f'v1-{target}-product-manifest.json').read_text())
assert len({out['products'][t]['files']['Engine.Physics.dll'] for t in out['products']})==1
out['cgroupDeltas']={}
for p in sorted(RAW.glob('*-command.json')):
 r=json.loads(p.read_text());before={k:int(v) for k,v in (x.split() for x in r['cpuStatBefore'].splitlines())};after={k:int(v) for k,v in (x.split() for x in r['cpuStatAfter'].splitlines())};out['cgroupDeltas'][p.stem]={k:after[k]-before[k] for k in ('nr_throttled','throttled_usec')}
(REPO/'prototypes/physics-rice-fixed50/results.json').write_text(json.dumps(out,ensure_ascii=False,indent=2)+'\n')
print(json.dumps({hz:{w:{k:v[k] for k in ('samples','meanMs','medianMs','p95Ms','maxMs','overBudget','estimatedStepWallMsPerSimulatedSecond','gc','allocatedMeanBytes')} for w,v in rs.items()} for hz,rs in out['rates'].items()},indent=2))
print('throttling',sum(v['nr_throttled'] for v in out['cgroupDeltas'].values()),sum(v['throttled_usec'] for v in out['cgroupDeltas'].values()))
print('source',sum(k.endswith('.cs') for k in out['source']['files']),sum(not k.endswith('.cs') for k in out['source']['files']))
