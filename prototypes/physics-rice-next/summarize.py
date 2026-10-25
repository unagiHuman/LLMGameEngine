from pathlib import Path
import json,hashlib
REPO=Path('/workspace/LLMGameEngine');ROOT=Path('/workspace/.cache/llmge-rice-next-20261015');RAW=REPO/'artifacts/physics-rice-next-cloud-20261015';OUT=REPO/'prototypes/physics-rice-next'
def read(p):return json.loads((RAW/p).read_text())
validation=[];cpu={}
names=[f'{p}-{m}-{r}-{w}' for p in ['round','morton','support','increment','final'] for m in ['off','on'] for r in ['a','b'] for w in ['first','second']]+[f'support-audit-{m}-{w}' for m in ['off','on'] for w in ['first','second']]
for name in names:
 r=read(name+'/report.json');assert r['Status']=='passed' and r['ReplayTicks']==32 and r['LoadSuffixTicks']==16 and len(r['Warm'])==len(r['Measured'])==32
 validation.append({'name':name,'status':'passed','ownReplay':32,'ownLoadSuffix':16,'gc':[sum(t[k] for t in r['Measured']) for k in ['Gen0','Gen1','Gen2']]})
 m=read(name+'-command.json')
 def parse(s):return {k:int(v) for k,v in (l.split() for l in s.splitlines())}
 a,b=parse(m['cpuStatBefore']),parse(m['cpuStatAfter']);cpu[name]={k:b[k]-a[k] for k in ['nr_throttled','throttled_usec']}
fixtures={}
for name,file in [('round-fixtures','round-carry-fixtures.json'),('morton-fixtures-v2','morton-packed-fixtures.json'),('support-fixtures-v2','support-union-fixtures.json'),('support-audit-fixtures-v2','support-union-fixtures.json'),('combined-support-fixtures','support-union-fixtures.json'),('combined-round-fixtures','round-carry-fixtures.json')]:fixtures[name]=read(name+'/'+file)
roots=['src/Engine.Core','src/Engine.Physics','src/Engine.Physics.RiceProbe','tests/Engine.Physics.RiceComparison.Probe'];files={str(p.relative_to(REPO)):hashlib.sha256(p.read_bytes()).hexdigest() for r in roots for p in (REPO/r).rglob('*.cs') if not any(t in p.relative_to(REPO/r).parts for t in ['obj','bin'])};normal=read('normal-source-manifest.json')
for f in files:assert (REPO/f).read_bytes()==(ROOT/'combined/source'/f).read_bytes(),f
for f,h in normal['configs'].items():assert hashlib.sha256((REPO/f).read_bytes()).hexdigest()==h
(RAW/'adopted-normal-source-manifest.json').write_text(json.dumps({'sourceRoot':str(REPO),'parent':'faebe1972dd61c66096984fd9ee7cd3eb207d5a0','files':files,'configs':normal['configs'],'matchesFrozenCombinedSource':True},indent=2)+'\n')
products={n:{'sourceManifest':read(n+'-product-manifest.json')['sourceManifest'],'PhysicsSha256':read(n+'-product-manifest.json')['files']['Engine.Physics.dll']} for n in ['baseline','round','morton','support','support-audit','combined']}
r={'parent':'faebe1972dd61c66096984fd9ee7cd3eb207d5a0','scope':'Five independent process ABBA cohorts (40 reports) plus four private audit-only reports. Original two W09 warm32/reload/measured32, profile=false direct typed Step clock. Every report own Replay32/Load16 and independent double oracle; all Warm/Measured full Save29/public42-17-7 cross exact. RNE and incremental/final are two numerical DLLs with identical feature-free consumer; support/Morton each same DLL private flag. Two source trajectories repeated, not independent scenes. Different cohorts/time windows are not pooled to claim cumulative speedup.','adopted':['Exact signed Q16 RNE carry arithmetic','Sparse support postpass rank union using consumed roster scratch, default ON'],'deferred':['Packed Morton key/body sort: no stable full-Step benefit, extra 8*Count payload'],'normalSourceCSharpCount':len(files),'normalConfigCount':len(normal['configs']),'normalMatchesFrozenCombinedSource':True,'normalChangedFiles':sorted(f for f in files if normal['files'].get(f)!=files[f]),'trials':{n:read(n+'-aggregate.json') for n in ['round','support','morton','increment','final']},'reportValidation':validation,'cgroupDeltas':cpu,'supportAuditMeans':read('support-audit-means.json'),'fixtures':fixtures,'legacyRound':read('legacy-comparison.json'),'legacyFinal':read('combined-legacy-comparison.json'),'products':products}
(OUT/'results.json').write_text(json.dumps(r,indent=2)+'\n');print('summary',len(validation),'reports, normal',len(files),'C# /',len(normal['configs']),'configs, bytes',len((OUT/'results.json').read_bytes()))
for w in ['first','second']:
 a=r['trials']['final']['off'][w];b=r['trials']['final']['on'][w];print(w,'final mean change%',100*(b['meanMs']/a['meanMs']-1),'over',a['overBudget'],b['overBudget'])
