from pathlib import Path
import subprocess,json,gzip,struct,hashlib,sys,datetime,os
REPO=Path('/workspace/LLMGameEngine');ROOT=Path('/workspace/.cache/llmge-rice-frame-aot-20261013');RAW=REPO/'artifacts/physics-rice-frame-aot-cloud-20261013';SDK='/workspace/.tools/dotnet-10.0.401/dotnet'
SHA={'first':'b73cc0d3916511f0ee69c3a3acbb84406dd2014ed0428571072c245032e62834','second':'cea797230d33c7f60df20d68315f4e193eb0f5d5a025f323dd8b6987ee0b8593'}
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def check(m):
 root=Path(m['sourceRoot'])
 for rel,h in (m['files']|m['configs']).items():assert sha(root/rel)==h,rel
def run(label,cmd,window):
 input=REPO/'artifacts/physics-rice-scan-cloud-20261011'/('baseline-before-'+window)/'final.rice.bin';assert sha(input)==SHA[window]
 output=RAW/label;command=cmd+['--input',str(input),'--output',str(output),'--label',label]
 (RAW/(label+'-command.json')).write_text(json.dumps(dict(command=command,utc=datetime.datetime.now(datetime.timezone.utc).isoformat(),inputSha256=sha(input)),indent=2)+'\n')
 with (RAW/(label+'.log')).open('w') as f:subprocess.run(command,cwd=REPO,stdout=f,stderr=subprocess.STDOUT,check=True)
 r=json.loads((output/'report.json').read_text());assert r['Status']=='passed',r.get('Failure');assert len(r['Warm'])==len(r['Measured'])==32;assert r['ReplayTicks']==32 and r['LoadSuffixTicks']==16;assert r['BudgetMilliseconds']==15.625
 for q in r['Measured']:
  assert len(q['Statistics'])==29 and len(q['AdaptiveWork'])==42 and len(q['CoverageWork'])==17 and len(q['GeometryWork'])==7
  assert q['Quality']['PairChecks']==499500
 print(label,r['Summary'],'host',r['Host'],flush=True)
 return r
def read_trace(label,phase):
 with gzip.open(RAW/label/(phase+'-saves.bin.gz'),'rb') as f:
  result=[]
  for i in range(32):
   prefix=f.read(4);assert len(prefix)==4; n=struct.unpack('<i',prefix)[0];assert 0<n<=16*1024*1024
   data=f.read(n);assert len(data)==n;result.append(data)
  assert f.read()==b''
 return result
def cross(old,new,exact=True):
 a=json.loads((RAW/old/'report.json').read_text());b=json.loads((RAW/new/'report.json').read_text());out=dict(baseline=old,candidate=new,requireCrossExact=exact)
 for phase,member in [('warm','Warm'),('measured','Measured')]:
  ta=read_trace(old,phase);tb=read_trace(new,phase);flags=[]
  for i,(x,y) in enumerate(zip(a[member],b[member])):
   eq=ta[i]==tb[i];stats=x['Statistics']==y['Statistics'];work=all(x[g]==y[g] for g in ['AdaptiveWork','CoverageWork','GeometryWork'])
   flags.append(dict(tick=i,saveByteExact=eq,statistics29Exact=stats,allPublicWorkExact=work))
   if exact:assert eq and stats and work,(old,new,phase,i)
  out[phase]=flags
 out['sourceWarmInputIdentical']=a['InputSha256']==b['InputSha256'];assert out['sourceWarmInputIdentical']
 (RAW/(old+'-vs-'+new+'.json')).write_text(json.dumps(out,indent=2)+'\n');print('cross',old,new,'exactRequired',exact,'allSaveExact',all(x['saveByteExact'] for p in ['warm','measured'] for x in out[p]),flush=True)
 return out
def native():
 manifest=json.loads((RAW/'runtime-v3-source-manifest.json').read_text());check(manifest)
 managed=[SDK,str(ROOT/'runtime-v3/managed-product/Engine.Physics.RiceRuntime.Probe.dll')];aot=[str(ROOT/'runtime-v3/aot-product/Engine.Physics.RiceRuntime.Probe')]
 order=['managed-a','native-a','native-b','managed-b'];(RAW/'native-run-order.json').write_text(json.dumps(dict(order=order,windows=['first','second'],scope='Separate processes ABBA, not same-process ALC comparison. Complete fixed source/ISA and original warm input, all outcomes retained.'),indent=2)+'\n')
 for block in order:
  for w in ['first','second']:
   r=run('runtime-'+block+'-'+w,aot if block.startswith('native') else managed,w)
   assert r['Host']['Avx2'] is True
   assert r['Host']['DynamicCodeSupported'] is block.startswith('managed')
  check(manifest)
 for w in ['first','second']:
  for a,b in [('managed-a','native-a'),('managed-b','native-b'),('managed-a','managed-b'),('native-a','native-b')]:cross('runtime-'+a+'-'+w,'runtime-'+b+'-'+w)
def frame():
 m=json.loads((RAW/'frame-runtime-source-manifest.json').read_text());check(m)
 base=[SDK,str(ROOT/'runtime-v3/managed-product/Engine.Physics.RiceRuntime.Probe.dll')];candidate=[SDK,str(ROOT/'frame-runtime/managed-product/Engine.Physics.RiceRuntime.Probe.dll'),'--fixed-frame','true']
 order=['baseline-a','frame-a','frame-b','baseline-b'];(RAW/'frame-run-order.json').write_text(json.dumps(dict(order=order,windows=['first','second'],scope='Original warm W09 retained, new fixed-frame algorithm cross Save/work changes recorded, own Replay/Load strict and independent oracle unchanged.'),indent=2)+'\n')
 for block in order:
  for w in ['first','second']:run('fixed-'+block+'-'+w,candidate if block.startswith('frame') else base,w)
  check(m)
 for w in ['first','second']:
  for a,b in [('baseline-a','frame-a'),('baseline-b','frame-b')]:cross('fixed-'+a+'-'+w,'fixed-'+b+'-'+w,False)
  cross('fixed-frame-a-'+w,'fixed-frame-b-'+w)
  cross('fixed-baseline-a-'+w,'fixed-baseline-b-'+w)
def width(version='width'):
 m=json.loads((RAW/(version+'-runtime-source-manifest.json')).read_text());check(m)
 base=[SDK,str(ROOT/'runtime-v3/managed-product/Engine.Physics.RiceRuntime.Probe.dll')];candidate=[SDK,str(ROOT/(version+'-runtime/managed-product/Engine.Physics.RiceRuntime.Probe.dll')),'--warm-width','true']
 order=['baseline-a','hint-a','hint-b','baseline-b'];(RAW/(version+'-run-order.json')).write_text(json.dumps(dict(order=order,windows=['first','second'],scope='Saved accepted warm step initial hint. New algorithm cross Save/work changes recorded. Original guard/quality/own Replay32/Load16 retained, all outcomes retained.'),indent=2)+'\n')
 for block in order:
  for w in ['first','second']:run(version+'-'+block+'-'+w,candidate if block.startswith('hint') else base,w)
  check(m)
 for w in ['first','second']:
  for a,b in [('baseline-a','hint-a'),('baseline-b','hint-b')]:cross(version+'-'+a+'-'+w,version+'-'+b+'-'+w,False)
  cross(version+'-hint-a-'+w,version+'-hint-b-'+w)
  cross(version+'-baseline-a-'+w,version+'-baseline-b-'+w)
if __name__=='__main__':
 if sys.argv[1]=='native':native()
 elif sys.argv[1]=='frame':frame()
 elif sys.argv[1] in ['width','width-v2']:width(sys.argv[1])
