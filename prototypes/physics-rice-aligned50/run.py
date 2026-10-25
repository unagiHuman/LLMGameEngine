from pathlib import Path
import datetime,gzip,hashlib,json,os,struct,subprocess,sys,time
REPO=Path(__file__).resolve().parents[2];ROOT=Path(os.environ.get('RICE_ALIGNED50_ROOT','/workspace/.cache/llmge-rice-aligned50-20261015'));RAW=Path(os.environ.get('RICE_ALIGNED50_RAW',str(REPO/'artifacts/physics-rice-aligned50-cloud-20261015')));OLD=REPO/'artifacts/physics-rice-fixed50-cloud-20261015';BASE=Path('/workspace/.cache/llmge-rice-fixed50-20261015/v1');SDK=os.environ.get('RICE_FIXED50_SDK','/workspace/.tools/dotnet-10.0.401/dotnet');STAGE=ROOT/sys.argv[2]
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

action=sys.argv[1]
if action=='prepare':
 invoke('aligned50-fixtures','focused',['--solver','adaptive','--shape','sphere','--ticks','1','--aligned50-fixtures'])
 invoke('continuous50-fixtures','focused',['--solver','adaptive','--shape','sphere','--ticks','1','--fixed50-fixtures'])
 invoke('seeds-aligned','runtime',['--mode','seeds','--fixed-hz','50'])
 a=(OLD/'seeds-50/first.rice.bin').read_bytes();b=(RAW/'seeds-aligned/first.rice.bin').read_bytes();assert a[:8]==b'\x07RICEW10' and b[:8]==b'\x07RICEW11';assert a[8:32]==b[8:32] and a[32:]==b[36:];assert struct.unpack('<i',b[32:36])[0]==1
 (RAW/'first-input-exact-except-profile.json').write_text(json.dumps({'baselineSha256':hashlib.sha256(a).hexdigest(),'candidateSha256':hashlib.sha256(b).hexdigest(),'allCountTickTossRateSolverShapeWarmBodiesExact':True,'difference':'W10 -> W11 magic and explicit profile1 only'},indent=2)+'\n')
 cases=[('lab-default-aligned',['--solver','adaptive','--shape','sphere','--check-ticks','4','--grains','256'],'TickAligned50'),('lab-explicit-continuous',['--solver','adaptive','--shape','sphere','--bowl-motion','continuous','--check-ticks','4','--grains','256'],'Continuous'),('lab-load-aligned',['--load',str(RAW/'seeds-aligned/first.rice.bin'),'--check-ticks','2','--grains','1000'],'TickAligned50'),('lab-load-continuous',['--load',str(OLD/'seeds-50/first.rice.bin'),'--check-ticks','2','--grains','1000'],'Continuous')]
 for name,args,motion in cases:
  invoke(name,'lab',args);r=json.loads((RAW/name/'summary.json').read_text());assert r['Failure'] is None and r['FixedTicksPerSecond']==50 and r['BowlMotionProfile']==motion
 invoke('lab-profile-refusal','lab',['--load',str(OLD/'seeds-50/first.rice.bin'),'--bowl-motion','aligned','--check-ticks','1','--grains','1000'],expect=1)
 for name,extra,motion in [('public-aligned-matched',[],'TickAligned50'),('public-continuous-matched',['--bowl-motion','continuous'],'Continuous')]:
  invoke(name,'focused',['--solver','adaptive','--shape','sphere','--packing','matched','--grains','256','--ticks','4','--identity',*extra]);r=json.loads((RAW/name/'report.json').read_text());assert r['Failure'] is None and r['FixedTicksPerSecond']==50 and r['BowlMotionProfile']==motion and r['ReplayExact'] and r['LoadExact']
elif action=='measure':
 order=[(mode,rep,w) for mode,rep in [('off','a'),('on','a'),('on','b'),('off','b')] for w in ('first','second')]
 (RAW/'run-order.json').write_text(json.dumps({'order':order,'scope':'Two numerical products with byte-identical runtime consumer C#; same50Hz, independent-process ABBA; each own fresh2s/4s input, half-second warm/reload/measured, profile=false. first input differs only in profile metadata, second is different trajectory. No concurrent Build/engine.'},indent=2)+'\n')
 for mode,rep,w in order:
  inp=(OLD/'seeds-50' if mode=='off' else RAW/'seeds-aligned')/(w+'.rice.bin');invoke(f'{mode}-{rep}-{w}','runtime',['--input',str(inp),'--profile','false','--label',f'{mode}-{rep}-{w}'],baseline=mode=='off')
 for mode in ('off','on'):
  for w in ('first','second'):cross(RAW/f'{mode}-a-{w}',RAW/f'{mode}-b-{w}')
 for w in ('first','second'):cross(OLD/f'hz50-a-{w}',RAW/f'off-a-{w}')
elif action=='cap-prepare':
 invoke('cap-aligned-fixtures','focused',['--solver','adaptive','--shape','sphere','--ticks','1','--aligned50-fixtures'])
 invoke('seeds-cap','runtime',['--mode','seeds','--fixed-hz','50'])
 assert (RAW/'seeds-cap/first.rice.bin').read_bytes()==(RAW/'seeds-aligned/first.rice.bin').read_bytes()
 invoke('cap-lab-default','lab',['--solver','adaptive','--shape','sphere','--check-ticks','4','--grains','256'])
elif action in ('cap-measure','final-measure'):
 prefix='cap' if action=='cap-measure' else 'final'
 order=[(mode,rep,w) for mode,rep in [('off','a'),('on','a'),('on','b'),('off','b')] for w in ('first','second')]
 (RAW/(prefix+'-run-order.json')).write_text(json.dumps({'order':order,'scope':'Separate ABBA cohort; same typed consumer. Cap author unchanged; half-second warm/reload/measured. Final comparison uses parent Continuous vs cap Aligned, different trajectories.'},indent=2)+'\n')
 for mode,rep,w in order:
  parent=prefix=='final' and mode=='off';folder=BASE if parent else ROOT/'candidate' if mode=='off' else STAGE;inp=(OLD/'seeds-50' if parent else RAW/'seeds-aligned' if mode=='off' else RAW/'seeds-cap')/(w+'.rice.bin')
  invoke(f'{prefix}-{mode}-{rep}-{w}','runtime',['--input',str(inp),'--profile','false'],product_stage=folder)
 for mode in ('off','on'):
  for w in ('first','second'):cross(RAW/f'{prefix}-{mode}-a-{w}',RAW/f'{prefix}-{mode}-b-{w}')
elif action=='cap-compatibility':
 for hz in (50,64):
  for w in ('first','second'):
   out=invoke(f'cap-compat{hz}-{w}','runtime',['--input',str(OLD/f'seeds-{hz}/{w}.rice.bin'),'--profile','false']);cross(OLD/f'hz{hz}-a-{w}',out)
elif action=='cpu':
 order=[(mode,rep,w) for mode,rep in [('off','a'),('on','a'),('on','b'),('off','b')] for w in ('first','second')]
 (RAW/'cpu-run-order.json').write_text(json.dumps({'order':order,'scope':'Separate Linux x64 thread CPU diagnostic, identical consumer binary with unchanged numerical DLLs. Same ABBA/inputs as primary. CPU and wall from this product are not pooled into primary.'},indent=2)+'\n')
 for mode,rep,w in order:
  inp=(OLD/'seeds-50' if mode=='off' else RAW/'seeds-aligned')/(w+'.rice.bin');out=invoke(f'cpu-{mode}-{rep}-{w}','runtime',['--input',str(inp),'--profile','false'],product_stage=ROOT/('cpu-'+mode));cross(RAW/f'{mode}-a-{w}',out)
 for mode in ('off','on'):
  for w in ('first','second'):cross(RAW/f'cpu-{mode}-a-{w}',RAW/f'cpu-{mode}-b-{w}')
elif action=='compatibility':
 for hz in (50,64):
  for w in ('first','second'):
   out=invoke(f'compat{hz}-{w}','runtime',['--input',str(OLD/f'seeds-{hz}/{w}.rice.bin'),'--profile','false']);cross(OLD/f'hz{hz}-a-{w}',out)
else:raise ValueError(action)
