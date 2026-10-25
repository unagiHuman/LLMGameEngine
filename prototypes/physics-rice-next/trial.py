from pathlib import Path
import datetime,gzip,hashlib,json,statistics,struct,subprocess,sys,time
REPO=Path('/workspace/LLMGameEngine');ROOT=Path('/workspace/.cache/llmge-rice-next-20261015');RAW=REPO/'artifacts/physics-rice-next-cloud-20261015';SDK='/workspace/.tools/dotnet-10.0.401/dotnet'
SHAS={'first':'b73cc0d3916511f0ee69c3a3acbb84406dd2014ed0428571072c245032e62834','second':'cea797230d33c7f60df20d68315f4e193eb0f5d5a025f323dd8b6987ee0b8593'}
GROUPS=['Statistics','AdaptiveWork','CoverageWork','GeometryWork']
def saves(folder,phase):
 with gzip.open(folder/(phase+'-saves.bin.gz'),'rb') as f:
  result=[]
  for _ in range(32):
   b=f.read(4);assert len(b)==4;n=struct.unpack('<i',b)[0];assert 0<n<16*1024*1024;b=f.read(n);assert len(b)==n;result.append(b)
  assert not f.read();return result
def cross(a,b,allow=None):
 allow=allow or {};ra=json.loads((a/'report.json').read_text());rb=json.loads((b/'report.json').read_text());changes={}
 for phase,key in [('warm','Warm'),('measured','Measured')]:
  sa,sb=saves(a,phase),saves(b,phase)
  for i,(x,y) in enumerate(zip(ra[key],rb[key])):
   assert sa[i]==sb[i],(a.name,b.name,key,i,'Save')
   for g in GROUPS:
    for k in x[g]:
     if x[g][k]!=y[g][k]:
      assert k in allow.get(g,[]),(a.name,b.name,key,i,g,k,x[g][k],y[g][k]);name=g+'.'+k;changes[name]=changes.get(name,0)+1
 out={'a':str(a),'b':str(b),'fullSaveAndNumericalStatisticsExact':True,'allowedWorkChanges':allow,'observedChangedTickCounts':changes}
 (RAW/(a.name+'-vs-'+b.name+'.json')).write_text(json.dumps(out,indent=2)+'\n');return out

def run(name,w,product,extra=()):
 inp=REPO/f'artifacts/physics-rice-scan-cloud-20261011/baseline-before-{w}/final.rice.bin';assert hashlib.sha256(inp.read_bytes()).hexdigest()==SHAS[w]
 cmd=[SDK,str(product),'--input',str(inp),'--output',str(RAW/name),'--label',name,'--profile','false',*extra];assert not (RAW/name).exists();before=Path('/sys/fs/cgroup/cpu.stat').read_text()
 meta={'command':cmd,'utc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'cpuStatBefore':before,'inputSha256':SHAS[w]};(RAW/(name+'-command.json')).write_text(json.dumps(meta,indent=2)+'\n');start=time.monotonic()
 with (RAW/(name+'.log')).open('w') as log:subprocess.run(cmd,cwd=REPO,stdout=log,stderr=subprocess.STDOUT,check=True)
 meta.update(processWallSeconds=time.monotonic()-start,cpuStatAfter=Path('/sys/fs/cgroup/cpu.stat').read_text());(RAW/(name+'-command.json')).write_text(json.dumps(meta,indent=2)+'\n');r=json.loads((RAW/name/'report.json').read_text());assert r['Status']=='passed',r['Failure'];assert len(r['Warm'])==len(r['Measured'])==32 and r['ReplayTicks']==32 and r['LoadSuffixTicks']==16
 for t in r['Measured']:assert len(t['Statistics'])==29 and len(t['AdaptiveWork'])==42 and len(t['CoverageWork'])==17 and len(t['GeometryWork'])==7 and t['Quality']['PairChecks']==499500
 print(name,r['Summary']['MeanMilliseconds'],flush=True);return r

def aggregate(prefix):
 out={}
 for mode in ['off','on']:
  out[mode]={}
  for w in ['first','second']:
   reports=[json.loads((RAW/f'{prefix}-{mode}-{rep}-{w}/report.json').read_text()) for rep in ['a','b']];rows=[t for r in reports for t in r['Measured']];times=sorted(t['Milliseconds'] for t in rows)
   out[mode][w]={'meanMs':statistics.mean(times),'medianMs':statistics.median(times),'p95Ms':times[60],'maxMs':times[-1],'overBudget':sum(t>15.625 for t in times),'gc':[sum(t[k] for t in rows) for k in ['Gen0','Gen1','Gen2']],'allocMeanBytes':statistics.mean(t['AllocatedBytes'] for t in rows),'coldFirstStepMs':[r['Warm'][0]['Milliseconds'] for r in reports],'warmTotalMs':[sum(t['Milliseconds'] for t in r['Warm']) for r in reports],'workMeans':{g:{k:statistics.mean(t[g][k] for t in rows) for k in rows[0][g]} for g in GROUPS}}
   if rows[0]['AuditWork']:out[mode][w]['privateMeans']={k:statistics.mean(t['AuditWork'][k] for t in rows) for k in rows[0]['AuditWork']}
 (RAW/(prefix+'-aggregate.json')).write_text(json.dumps(out,indent=2)+'\n');print({m:{w:{k:v[k] for k in ['meanMs','medianMs','p95Ms','overBudget','coldFirstStepMs']} for w,v in s.items()} for m,s in out.items()},flush=True);return out
if __name__=='__main__':
 prefix,offname,onname=sys.argv[1:4];feature=sys.argv[4] if len(sys.argv)>4 else 'none';allow=json.loads((RAW/'proof-cross-contract-before-runs.json').read_text())['allowChanges'] if feature=='proof' else {};order=[(m,r,w) for m,r in [('off','a'),('on','a'),('on','b'),('off','b')] for w in ['first','second']];(RAW/(prefix+'-order.json')).write_text(json.dumps({'order':order,'scope':'Independent-process OFF/ON/ON/OFF, each original W09 warm32/reload/measured32, profile=false; same consumer source. No simultaneous engine/build. RNE/combined use two DLLs; support/Morton private flags use one DLL. First warm Step timed separately.'},indent=2)+'\n')
 for mode,rep,w in order:run(f'{prefix}-{mode}-{rep}-{w}',w,ROOT/(offname if mode=='off' else onname)/'product/Engine.Physics.RiceRuntime.Probe.dll', ('--feature',feature if mode=='on' else 'none') if feature!='none' else ())
 for w in ['first','second']:
  for mode,rep in [('off','b'),('on','a'),('on','b')]:cross(RAW/f'{prefix}-off-a-{w}',RAW/f'{prefix}-{mode}-{rep}-{w}',allow if mode=='on' else None)
  cross(REPO/f'artifacts/physics-rice-hotspots-cloud-20261015/current-a-{w}',RAW/f'{prefix}-off-a-{w}')
 aggregate(prefix)
