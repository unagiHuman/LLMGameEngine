from pathlib import Path
import datetime,gzip,hashlib,json,os,struct,subprocess,sys,time
REPO=Path(__file__).resolve().parents[2];ROOT=Path(os.environ.get('RICE_ALIGNED50_ROOT','/workspace/.cache/llmge-rice-aligned50-20261015'));RAW=Path(os.environ.get('RICE_ALIGNED50_RAW',str(REPO/'artifacts/physics-rice-aligned50-audit-cloud-20261015')));OLD=REPO/'artifacts/physics-rice-fixed50-cloud-20261015';BASE=Path('/workspace/.cache/llmge-rice-fixed50-20261015/v1');SDK=os.environ.get('RICE_FIXED50_SDK','/workspace/.tools/dotnet-10.0.401/dotnet');STAGE=ROOT/(sys.argv[2] if len(sys.argv)>2 else "candidate")
GROUPS=['Statistics','AdaptiveWork','CoverageWork','GeometryWork']
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def invoke(name,target,args,baseline=False,expect=0,product_stage=None):
 folder=product_stage if product_stage is not None else BASE if baseline else STAGE;output=RAW/name;assert not output.exists();assembly={'runtime':'Engine.Physics.RiceFixedStep.Probe.dll','focused':'Engine.Physics.RiceProbe.dll','lab':'Engine.Physics.RiceLab.dll'}[target]
 cmd=[SDK,str(folder/('product-'+target)/assembly),'--output',str(output),*args];meta={'command':cmd,'utc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'cpuStatBefore':Path('/sys/fs/cgroup/cpu.stat').read_text()};
 if '--input' in args:
  inp=Path(args[args.index('--input')+1]);b=inp.read_bytes();header=b[1:8].decode('ascii');meta.update(inputPath=str(inp),inputSha256=sha(inp),inputHeader=header,inputFixedHz=struct.unpack('<i',b[28:32])[0] if header in ('RICEW10','RICEW11') else 64,inputMotionProfile='TickAligned50' if header=='RICEW11' else 'Continuous')
 meta['physicsDllSha256']=sha(folder/('product-'+target)/'Engine.Physics.dll')
 (RAW/(name+'-command.json')).write_text(json.dumps(meta,indent=2)+'\n');start=time.monotonic()
 with (RAW/(name+'.log')).open('w') as log:r=subprocess.run(cmd,cwd=REPO,stdout=log,stderr=subprocess.STDOUT)
 meta.update(exitCode=r.returncode,processWallSeconds=time.monotonic()-start,cpuStatAfter=Path('/sys/fs/cgroup/cpu.stat').read_text());(RAW/(name+'-command.json')).write_text(json.dumps(meta,indent=2)+'\n')
 assert r.returncode==expect,(name,r.returncode,(RAW/(name+'.log')).read_text()[-1800:]);print(name,'exit',r.returncode,flush=True);return output

def saves(folder,phase,n):
 result=[]
 with gzip.open(folder/(phase+'-saves.bin.gz'),'rb') as f:
  for _ in range(n):
   b=f.read(4);assert len(b)==4;size=struct.unpack('<i',b)[0];assert 0<size<6*1024*1024;b=f.read(size);assert len(b)==size;result.append(b)
  assert not f.read()
 return result

def cross(a,b):
 ra=json.loads((a/'report.json').read_text());rb=json.loads((b/'report.json').read_text())
 for phase,key in [('warm','Warm'),('measured','Measured')]:
  assert len(ra[key])==len(rb[key]);n=len(ra[key]);sa,sb=saves(a,phase,n),saves(b,phase,n);assert sa==sb,(a.name,b.name,key,'Save')
  for i,(x,y) in enumerate(zip(ra[key],rb[key])):
   for blob,row in [(sa[i],x),(sb[i],y)]:assert hashlib.sha256(blob).hexdigest()==row['SaveSha256']
   for g in GROUPS:assert x[g]==y[g],(a.name,b.name,key,i,g)
 out={'a':str(a),'b':str(b),'fullSaveBytesAndAllPublicWorkExact':True};(RAW/(a.name+'-vs-'+b.name+'.json')).write_text(json.dumps(out,indent=2)+'\n');return out

def run_profile():
 RAW.mkdir(parents=True,exist_ok=True)
 INPUT=REPO/'artifacts/physics-rice-aligned50-cloud-20261015/seeds-aligned'
 REFERENCE=REPO/'artifacts/physics-rice-aligned50-cloud-20261015'
 m=json.loads((REFERENCE/'candidate-source-manifest.json').read_text())
 assert all(sha(REPO/f)==h for f,h in m['files'].items())
 pm=json.loads((REFERENCE/'candidate-runtime-product-manifest.json').read_text())
 assert all(sha(STAGE/'product-runtime'/f)==h for f,h in pm['files'].items())
 (RAW/'normal-source-manifest.json').write_text(json.dumps({'head':'7d70d09c4202dfb84448d6b4d33918ab55a90eb7','source':m,'product':pm},indent=2)+'\n')
 order=[(mode,rep,w) for mode,rep in [('off','a'),('on','a'),('on','b'),('off','b')] for w in ('first','second')]
 (RAW/'profile-run-order.json').write_text(json.dumps({'order':order,'scope':'Same exact numerical/runtime DLL, independent-process timing OFF/ON/ON/OFF, same original W11 half-second warm/reload/measured. No optimizer added. Phase-on times are diagnostic only.'},indent=2)+'\n')
 for mode,rep,w in order:
  invoke(f'profile-{mode}-{rep}-{w}','runtime',['--input',str(INPUT/(w+'.rice.bin')),'--profile',str(mode=='on').lower(),'--label',f'profile-{mode}-{rep}-{w}'])
 for w in ('first','second'):
  for mode,rep in [('off','b'),('on','a'),('on','b')]:cross(RAW/f'profile-off-a-{w}',RAW/f'profile-{mode}-{rep}-{w}')
  cross(REFERENCE/f'on-a-{w}',RAW/f'profile-off-a-{w}')

if __name__ == "__main__":
 assert sys.argv[1] == "profile"
 run_profile()
