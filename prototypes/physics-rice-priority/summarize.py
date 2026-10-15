from pathlib import Path
import json,statistics,hashlib
REPO=Path('/workspace/LLMGameEngine');ROOT=Path('/workspace/.cache/llmge-rice-priority-20261015');RAW=REPO/'artifacts/physics-rice-priority-cloud-20261015';OUT=REPO/'prototypes/physics-rice-priority'
def read(p):return json.loads((RAW/p).read_text())
trace={}
for w in ['first','second']:
 a=read(f'jit-trace-analysis-{w}/report.json');targets=['PreparePersistentContactsWithCoveragePrediction','BuildSphereGridPairsSimd','EnumerateSphereSweepBounds']
 hits=[j for r in a['Rows'] for j in r['MainThreadJitOverlaps'] if any(t in j['Name'] for t in targets)];assert not hits
 trace[w]={k:a[k] for k in ['EventsLost','Starts','Ends','UnmatchedStarts','UnmatchedEnds','JitMatched','JitUnmatched','GcMatched','GcUnmatched','MeasuredSamples']};trace[w].update(targetMeasuredJitIntervals=hits,anyMainThreadJitTicks=sum(bool(r['MainThreadJitOverlaps']) for r in a['Rows']),measuredGcOverlapTicks=sum(bool(r['GcOverlaps']) for r in a['Rows']),jitRows=[{'tick':r['Tick'],'jit':r['MainThreadJitOverlaps']} for r in a['Rows'] if r['MainThreadJitOverlaps']])
validation=[];cpu={}
for prefix in ['jit','proof','norm']:
 for mode in ['off','on']:
  for rep in ['a','b']:
   for w in ['first','second']:
    name=f'{prefix}-{mode}-{rep}-{w}';r=read(name+'/report.json');assert r['Status']=='passed' and r['ReplayTicks']==32 and r['LoadSuffixTicks']==16 and len(r['Warm'])==len(r['Measured'])==32
    validation.append({'name':name,'status':r['Status'],'replayTicks':r['ReplayTicks'],'loadSuffixTicks':r['LoadSuffixTicks']})
    m=read(name+'-command.json')
    def parse(s):return {k:int(v) for k,v in (l.split() for l in s.splitlines())}
    a,b=parse(m['cpuStatBefore']),parse(m['cpuStatAfter']);cpu[name]={k:b[k]-a[k] for k in ['nr_throttled','throttled_usec']}
for w in ['first','second']:
 name='jit-trace-'+w;r=read(name+'/report.json');assert r['Status']=='passed' and r['ReplayTicks']==32 and r['LoadSuffixTicks']==16
 validation.append({'name':name,'status':r['Status'],'replayTicks':r['ReplayTicks'],'loadSuffixTicks':r['LoadSuffixTicks'],'separateAttribution':True})
normal=read('normal-source-manifest.json');delta=[]
for f,h in normal['files'].items():
 if hashlib.sha256((REPO/f).read_bytes()).hexdigest()!=h:delta.append(f)
assert len(delta)==3
for f,h in normal['configs'].items():assert hashlib.sha256((REPO/f).read_bytes()).hexdigest()==h
for f in normal['files']:assert (REPO/f).read_bytes()==(ROOT/'jit/source'/f).read_bytes()
fixtures={}
for name,file in [('jit-current-fixtures','current-prediction-fixtures.json'),('jit-grid-fixtures','grid-simd-fixtures.json'),('norm-fixtures-v1','norm-reuse-fixtures.json'),('proof-fixtures-v1','combined-budget-fixtures.json'),('proof-fixtures-v2','combined-budget-fixtures.json')]:
 p=RAW/name/file
 if p.exists():fixtures[name]=json.loads(p.read_text())
products={name:{'sourceManifest':read(name+'-product-manifest.json')['sourceManifest'],'Physics':read(name+'-product-manifest.json')['files']['Engine.Physics.dll']} for name in ['baseline','jit','proof','norm']}
result={'parent':'46ff73ced2307af1cbd245b2b25b7a8d13c2c118','scope':'Three trials, independent process OFF/ON/ON/OFF, original two W09 warm32/reload/measured32, profile=false, own Replay32/Load16, full Saves/oracle outside Step clocks. JIT uses compile-time attribute across 2 DLLs; proof and norm each use same DLL flag. Two trace consumers are separate attribution, not speed. Repeated two trajectories, not independent scenes.','normal216SourceChangedFiles':delta,'normal7ConfigsUnchanged':True,'normalMatchesFrozenJitSource':True,'adopted':['JIT three method AggressiveOptimization attributes'],'adoptionDecisions':{'jit':'Both windows mean/median/p95/max/overBudget improved in this ABBA; targeted measured JIT intervals absent in new traces. First warm Step increased; dynamic PGO tradeoff retained.','proof':'Deferred: first mean improves but p95 worsens; second mean increases. PairTests and ManifoldRefreshes exceed predeclared diagnostic allowlist; later pair/guard visits increase. All Save bytes and own replay/load quality pass. v2 late-refusal new-path arrival still fails3.','norm':'Deferred: positive hits present and exact Save29/publicwork, but mean -0.27%/+0.31% and second overBudget36->40/64 show no stable full-Step benefit.'},'deferred':['Current-only sum-preserving separation budget redistribution','Positive prepared normal unit-norm certificate sharing'],'trials':{n:read(n+'-aggregate.json') for n in ['jit','proof','norm']},'reportValidation':validation,'trace':trace,'proofComparisonContract':read('proof-cross-contract-before-runs.json'),'proofExhaustiveCross':read('proof-exhaustive-cross.json'),'fixtures':fixtures,'cgroupDeltas':cpu,'products':products}
if (RAW/'ccd-comparison.json').exists():result['oldCcdComparison']=read('ccd-comparison.json')
(OUT/'results.json').write_text(json.dumps(result,indent=2)+'\n');print('summary saved',len((OUT/'results.json').read_bytes()),'bytes')
