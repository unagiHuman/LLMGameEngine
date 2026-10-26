from pathlib import Path
import hashlib,json,math,os,statistics
REPO=Path(__file__).resolve().parents[2];RAW=Path(os.environ.get('RICE_ALIGNED50_RAW',str(REPO/'artifacts/physics-rice-aligned50-cloud-20261015')))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest()
def aggregate(prefix):
 out={}
 for mode in ('off','on'):
  out[mode]={}
  for w in ('first','second'):
   rs=[json.loads((RAW/f'{prefix}{mode}-{rep}-{w}/report.json').read_text()) for rep in ('a','b')];rows=[t for r in rs for t in r['Measured']];ts=sorted(t['Milliseconds'] for t in rows)
   v={'samples':len(rows),'meanMs':statistics.mean(ts),'medianMs':statistics.median(ts),'p95Ms':ts[math.ceil(len(ts)*.95)-1],'maxMs':ts[-1],'over20ms':sum(t>20 for t in ts),'gc':[sum(t[k] for t in rows) for k in ('Gen0','Gen1','Gen2')],'allocationMeanBytes':statistics.mean(t['AllocatedBytes'] for t in rows),'coldFirstWarmStepMs':[r['Warm'][0]['Milliseconds'] for r in rs],'workMeans':{g:{k:statistics.mean(t[g][k] for t in rows) for k in rows[0][g]} for g in ('Statistics','AdaptiveWork','CoverageWork','GeometryWork')},'qualityMax':{k:max(t['Quality'][k] for t in rows) for k in ('PairMillimetres','BowlMillimetres','FloorMillimetres')}}
   if prefix=='cpu-':
    cs=sorted(t['ThreadCpuMilliseconds'] for t in rows);assert all(math.isfinite(t) and t>0 for t in cs);v['threadCpuDiagnostic']={'meanMs':statistics.mean(cs),'medianMs':statistics.median(cs),'p95Ms':cs[math.ceil(len(cs)*.95)-1],'maxMs':cs[-1],'over20ms':sum(t>20 for t in cs)}
   out[mode][w]=v
 return out
j={'parent':'546f1a94df422910b8f91eaa89a47ec120762f5d','adopted':['Tick-aligned 50Hz bowl timing and explicit W11 profile','Remove intra-Tick keyframe clipping for the new profile'],'deferred':['Half-Tick maximum width during active Toss: not stable in both windows'],'performanceConclusion':'Actual subdivisions reduced 36.51/46.03 percent, but overall wall and separate CPU speed are not consistently improved in both windows. Stable50Hz remains unmet.','primary':aggregate(''),'cpuDiagnosticOnly':aggregate('cpu-'),'halfTickCapTrial':aggregate('cap-'),'fixtures':{},'seeds':{},'reportValidation':[],'cgroupDeltas':{},'sourceManifests':{},'productManifests':{},'lab':{}}
for name,f in [('aligned50-fixtures','aligned50-fixtures.json'),('continuous50-fixtures','fixed50-fixtures.json'),('cap-aligned-fixtures','aligned50-fixtures.json')]:j['fixtures'][name]=json.loads((RAW/name/f).read_text());assert j['fixtures'][name]['Passed']
for name in ('seeds-aligned','seeds-cap'):
 r=json.loads((RAW/name/'seed-report.json').read_text());assert r['Status']=='passed' and r['Tick']==200;j['seeds'][name]={'allTickOraclePassed':True,'ticks':r['Tick'],'qualityMax':{k:max(t[k] for t in r['Quality']) for k in ('PairMillimetres','BowlMillimetres','FloorMillimetres')},'inputSha256':{w:sha(RAW/name/(w+'.rice.bin')) for w in ('first','second')}}
j['firstInputComparison']=json.loads((RAW/'first-input-exact-except-profile.json').read_text())
for p in sorted(RAW.glob('*/report.json')):
 r=json.loads(p.read_text())
 if 'Measured' not in r:continue
 assert r['Status']=='passed';hz=r['FixedTicksPerSecond'];assert len(r['Measured'])==len(r['Warm'])==hz//2 and r['ReplayTicks']==hz//2 and r['LoadSuffixTicks']==hz//2-hz//4
 for t in r['Warm']+r['Measured']:
  assert t['Quality']['PairChecks']==499500 and all(t['Quality'][k]<=.2501 for k in ('PairMillimetres','BowlMillimetres','FloorMillimetres')) and t['Statistics']['EscapedGrains']==0
 j['reportValidation'].append({'name':p.parent.name,'status':r['Status'],'ticks':len(r['Measured']),'replay':r['ReplayTicks'],'loadSuffix':r['LoadSuffixTicks']})
assert len(j['reportValidation'])==28
for p in sorted(RAW.glob('*-command.json')):
 r=json.loads(p.read_text());a={k:int(v) for k,v in (x.split() for x in r['cpuStatBefore'].splitlines())};b={k:int(v) for k,v in (x.split() for x in r['cpuStatAfter'].splitlines())};j['cgroupDeltas'][p.stem]={k:b[k]-a[k] for k in ('nr_throttled','throttled_usec')}
for p in sorted(RAW.glob('*-source-manifest.json')):j['sourceManifests'][p.stem]=json.loads(p.read_text())
for p in sorted(RAW.glob('*-product-manifest.json')):j['productManifests'][p.stem]=json.loads(p.read_text())
m=j['sourceManifests']['candidate-source-manifest'];j['normalSourceMatchesFrozenCandidate']=all(sha(REPO/f)==h for f,h in m['files'].items());assert j['normalSourceMatchesFrozenCandidate']
j['normalSourceCSharpCount']=sum(f.endswith('.cs') for f in m['files']);j['normalConfigCount']=sum(not f.endswith('.cs') for f in m['files'])
assert len({j['productManifests']['candidate-'+t+'-product-manifest']['files']['Engine.Physics.dll'] for t in ('runtime','focused','lab')})==1
for n in ('lab-default-aligned','lab-explicit-continuous','lab-load-aligned','lab-load-continuous','cap-lab-default'):
 r=json.loads((RAW/n/'summary.json').read_text());assert r['Failure'] is None;j['lab'][n]={k:r[k] for k in ('Tick','FixedTicksPerSecond','BowlMotionProfile','Failure')}
j['lab']['mismatchedProfileRejected']=json.loads((RAW/'lab-profile-refusal-command.json').read_text())['exitCode']==1
a=Path('/workspace/.cache/llmge-rice-fixed50-20261015/v1/source/tests/Engine.Physics.RiceFixedStep.Probe');b=Path(m['sourceRoot'])/'tests/Engine.Physics.RiceFixedStep.Probe';j['sameConsumerSource']=all((a/f).read_bytes()==(b/f).read_bytes() for f in ('Program.cs','Engine.Physics.RiceFixedStep.Probe.csproj'));assert j['sameConsumerSource'];j['capSourceChangedFiles']=[f for f,h in m['files'].items() if j['sourceManifests']['cap-source-manifest']['files'][f]!=h];assert j['capSourceChangedFiles']==['src/Engine.Physics/Grains/RiceGrainFixedTime.cs'];j['scope']='Two primary numerical products, same50Hz/typed-consumer source, each own fresh2s/4s inputs, half-second warm/reload/measured, profile=false. Different authored trajectories; equal work/save only within profile/product. Separate CPU diagnostic and cap cohort are not pooled with primary.'
(REPO/'prototypes/physics-rice-aligned50/results.json').write_text(json.dumps(j,ensure_ascii=False,indent=2)+'\n')
print('reports',len(j['reportValidation']),'rows',sum(2*r['ticks'] for r in j['reportValidation']),'normal',j['normalSourceCSharpCount'],j['normalConfigCount']);print('throttling totals',*[sum(v[k] for v in j['cgroupDeltas'].values()) for k in ('nr_throttled','throttled_usec')])
for key in ('primary','cpuDiagnosticOnly','halfTickCapTrial'):print(key,{m:{w:{k:v[k] for k in ('meanMs','p95Ms','over20ms')} for w,v in rs.items()} for m,rs in j[key].items()})
