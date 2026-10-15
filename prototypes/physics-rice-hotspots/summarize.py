from pathlib import Path
import json,statistics,hashlib
root=Path('/workspace/.cache/llmge-rice-hotspots-20261015');repo=Path('/workspace/LLMGameEngine');raw=repo/'artifacts/physics-rice-hotspots-cloud-20261015';out=repo/'prototypes/physics-rice-hotspots'
def read(p):return json.loads((raw/p).read_text())
def union(spans):
 spans=sorted(spans);total=0.;last=None
 for a,b in spans:
  if last is None:last=[a,b]
  elif a<=last[1]:last[1]=max(last[1],b)
  else:total+=last[1]-last[0];last=[a,b]
 return total+(last[1]-last[0] if last else 0)
trace={}
for w in ['first','second']:
 a=read(f'trace-analysis-v3-{w}/report.json');cpu=read(f'trace-v2-{w}/cpu-steps.json');permethod={}
 for x in a['Rows']:
  for j in x['MainThreadJitOverlaps']:permethod[j['Name']]=permethod.get(j['Name'],0)+j['Milliseconds']
 trace[w]={k:a[k] for k in ['EventsLost','Starts','Ends','UnmatchedStarts','UnmatchedEnds','JitMatched','JitUnmatched','GcMatched','GcUnmatched','AllSamples','MeasuredSamples','NoPhysicsFrameSamples','NearestPhysicsFrames','InclusivePhysicsFrames']}
 trace[w].update({'mainJitOverlapTicks':sum(bool(x['MainThreadJitOverlaps']) for x in a['Rows']),'mainJitUnionMs':sum(union([(j['Start'],j['End']) for j in x['MainThreadJitOverlaps']]) for x in a['Rows']),'anyJitOverlapTicks':sum(bool(x['AnyThreadJitOverlaps']) for x in a['Rows']),'measuredGcOverlapTicks':sum(bool(x['GcOverlaps']) for x in a['Rows']),'mainJitMethodOverlapMs':permethod,'rows':a['Rows'],'cpuSteps':cpu,'meanWallMs':statistics.mean(x['WallMilliseconds'] for x in cpu),'meanThreadCpuMs':statistics.mean(x['ThreadCpuMilliseconds'] for x in cpu),'meanProcessCpuMs':statistics.mean(x['ProcessCpuMilliseconds'] for x in cpu),'voluntarySwitches':sum(x['VoluntarySwitches'] for x in cpu),'involuntarySwitches':sum(x['InvoluntarySwitches'] for x in cpu)})
products={}
for n in ['current','detail','opportunities']:
 m=read(n+'-product-manifest.json');products[n]={'physicsSha256':m['files']['Engine.Physics.dll'],'sourceManifest':m['sourceManifest']}
cpuDeltas={}
for p in raw.glob('*-cpu-stat-after.txt'):
 name=p.name.removesuffix('-cpu-stat-after.txt');a=read(name+'-command.json')
 def stat(s):return {k:int(v) for k,v in (line.split() for line in s.splitlines())}
 before=stat(a['cpuStatBefore']);after=stat(p.read_text());cpuDeltas[name]={k:after[k]-before[k] for k in ['nr_throttled','throttled_usec']}
results={'parentHead':'71efc56c735269191d04026867c5ffd2ff08749e','normalSource216CSharp7ConfigsUnchanged':True,'scope':'Current4 and detail4, counter2, trace2, profile-toggle8 (20 report processes). Each original W09 warm32/reload/measured32 and own Replay32/Load16. All full Save29/public42-17-7 cross exact. Only current4 represents initial ordinary profile=true window; detail/counter/trace times are perturbed attribution, not speedups; profiling toggle compares only its contemporaneous same-DLL ABBA. Two repeated source trajectories, not independent scenes.','ordinary':read('current-aggregate.json'),'detail':read('detail-aggregate.json'),'stratification':read('hotspot-analysis.json'),'opportunitiesPerTick':read('opportunities-means.json'),'trace':trace,'profilingFlagComparison':read('profile-analysis.json'),'products':products,'cgroupDeltasForOrdinaryAndObservers':cpuDeltas}
# Keep committed summary compact; full per-Tick/source data remain in ignored raw.
results['detail']={w:{k:v[k] for k in ['count','meanMs','medianMs','auditWorkMeans']} for w,v in results['detail'].items()}
full=results['stratification']['current'];results['stratification']={}
for w,v in full.items():
 results['stratification'][w]={g:{k:a for k,a in v[g].items() if k!='phasesMeanMs'} for g in ['all','overBudget','top25percent','retry','noRetry','repair']}
 results['stratification'][w]['largestRepeatedDifferences']=sorted(v['repeatedSameWork'],key=lambda x:x['absoluteDifferenceMs'],reverse=True)[:4]
for w,t in trace.items():
 t['rows']=[{k:x[k] for k in ['Tick','MarkerMilliseconds','MainThreadJitOverlaps','GcOverlaps']} for x in t['rows'] if x['MainThreadJitOverlaps'] or x['GcOverlaps']]
 t['largestWallMinusThreadCpu']=sorted(t['cpuSteps'],key=lambda x:x['WallMilliseconds']-x['ThreadCpuMilliseconds'],reverse=True)[:3]
 del t['cpuSteps'];t['NearestPhysicsFrames']=t['NearestPhysicsFrames'][:15];t['InclusivePhysicsFrames']=t['InclusivePhysicsFrames'][:15]
(out/'results.json').write_text(json.dumps(results,indent=2)+'\n')
print('results written',len((out/'results.json').read_bytes()),'bytes')
for w,t in trace.items():print(w,'JIT',t['mainJitOverlapTicks'],round(t['mainJitUnionMs'],6),'ms, GCmeasured',t['measuredGcOverlapTicks'])
