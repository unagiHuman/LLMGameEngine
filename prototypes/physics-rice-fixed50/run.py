from pathlib import Path
import datetime,gzip,hashlib,json,os,statistics,struct,subprocess,sys,time
REPO=Path(__file__).resolve().parents[2];ROOT=Path(os.environ.get('RICE_FIXED50_ROOT','/workspace/.cache/llmge-rice-fixed50-20261015'));RAW=Path(os.environ.get('RICE_FIXED50_RAW',str(REPO/'artifacts/physics-rice-fixed50-cloud-20261015')));SDK=os.environ.get('RICE_FIXED50_SDK','/workspace/.tools/dotnet-10.0.401/dotnet');STAGE=ROOT/sys.argv[2]
GROUPS=['Statistics','AdaptiveWork','CoverageWork','GeometryWork']
def invoke(name,product,args,expect=0):
 output=RAW/name;assert not output.exists();cmd=[SDK,str(STAGE/('product-'+product)/('Engine.Physics.RiceFixedStep.Probe.dll' if product=='runtime' else 'Engine.Physics.RiceProbe.dll' if product=='focused' else 'Engine.Physics.RiceLab.dll')),'--output',str(output),*args]
 meta={'command':cmd,'utc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'cpuStatBefore':Path('/sys/fs/cgroup/cpu.stat').read_text()};(RAW/(name+'-command.json')).write_text(json.dumps(meta,indent=2)+'\n');start=time.monotonic()
 with (RAW/(name+'.log')).open('w') as log:r=subprocess.run(cmd,cwd=REPO,stdout=log,stderr=subprocess.STDOUT)
 meta.update(exitCode=r.returncode,processWallSeconds=time.monotonic()-start,cpuStatAfter=Path('/sys/fs/cgroup/cpu.stat').read_text());(RAW/(name+'-command.json')).write_text(json.dumps(meta,indent=2)+'\n')
 assert r.returncode==expect,(name,r.returncode,(RAW/(name+'.log')).read_text()[-1800:]);print(name,'exit',r.returncode,flush=True);return output

def saves(folder,phase,n):
 result=[]
 with gzip.open(folder/(phase+'-saves.bin.gz'),'rb') as f:
  for _ in range(n):
   length=f.read(4);assert len(length)==4;size=struct.unpack('<i',length)[0];assert 0<size<6*1024*1024;b=f.read(size);assert len(b)==size;result.append(b)
  assert not f.read()
 return result

def cross(a,b):
 ra=json.loads((a/'report.json').read_text());rb=json.loads((b/'report.json').read_text())
 for phase,key in [('warm','Warm'),('measured','Measured')]:
  assert len(ra[key])==len(rb[key]);n=len(ra[key]);sa,sb=saves(a,phase,n),saves(b,phase,n)
  assert sa==sb,(a.name,b.name,key,'Save')
  for i,(x,y) in enumerate(zip(ra[key],rb[key])):
   for blob,row in [(sa[i],x),(sb[i],y)]:assert hashlib.sha256(blob).hexdigest()==row['SaveSha256']
   for g in GROUPS:assert x[g]==y[g],(a.name,b.name,key,i,g)
 out={'a':str(a),'b':str(b),'fullSaveBytesAndAllPublicWorkExact':True};(RAW/(a.name+'-vs-'+b.name+'.json')).write_text(json.dumps(out,indent=2)+'\n');return out

action=sys.argv[1]
if action=='prepare':
 invoke('fixed50-fixtures','focused',['--solver','adaptive','--shape','sphere','--ticks','1','--fixed50-fixtures'])
 invoke('fixed-loop-fixtures','runtime',['--mode','loop-fixtures'])
 for hz in (50,64):invoke('seeds-'+str(hz),'runtime',['--mode','seeds','--fixed-hz',str(hz)])
 for name,args in [('lab-default50',['--solver','adaptive','--shape','sphere','--check-ticks','4','--grains','256']),('lab-explicit64',['--solver','adaptive','--shape','sphere','--fixed-hz','64','--check-ticks','4','--grains','256']),('lab-load50',['--load',str(RAW/'seeds-50/first.rice.bin'),'--check-ticks','2','--grains','1000'])]:
  invoke(name,'lab',args);r=json.loads((RAW/name/'summary.json').read_text());assert r['Failure'] is None;assert r['FixedTicksPerSecond']==(64 if name=='lab-explicit64' else 50)
 invoke('lab-load-rate-refusal','lab',['--load',str(RAW/'seeds-50/first.rice.bin'),'--check-ticks','1','--grains','1000','--fixed-hz','64'],1)
 invoke('public-default50-matched','focused',['--solver','adaptive','--shape','sphere','--packing','matched','--grains','256','--ticks','4','--identity'])
 r=json.loads((RAW/'public-default50-matched/report.json').read_text());assert r['Failure'] is None and r['FixedTicksPerSecond']==50 and r['ReplayExact'] and r['LoadExact']
elif action=='measure':
 order=[(hz,rep,w) for hz,rep in [(64,'a'),(50,'a'),(50,'b'),(64,'b')] for w in ('first','second')]
 (RAW/'run-order.json').write_text(json.dumps({'order':order,'scope':'Independent processes, same frozen product, original within-rate 2s/4s inputs; half-second warm/reload/measured, profile=false. No same-trajectory claim between rates. No concurrent builds or engine runs.'},indent=2)+'\n')
 for hz,rep,w in order:invoke(f'hz{hz}-{rep}-{w}','runtime',['--input',str(RAW/f'seeds-{hz}/{w}.rice.bin'),'--profile','false','--label',f'hz{hz}-{rep}-{w}'])
 for hz in (50,64):
  for w in ('first','second'):cross(RAW/f'hz{hz}-a-{w}',RAW/f'hz{hz}-b-{w}')
elif action=='compatibility':
 for w in ('first','second'):
  out=invoke('legacy64-'+w,'runtime',['--input',str(REPO/f'artifacts/physics-rice-scan-cloud-20261011/baseline-before-{w}/final.rice.bin'),'--profile','false'])
  cross(REPO/f'artifacts/physics-rice-next-cloud-20261015/final-on-a-{w}',out)
else:raise ValueError(action)
