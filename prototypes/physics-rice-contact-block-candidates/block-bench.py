from pathlib import Path
import subprocess,json,gzip,struct,hashlib,sys,datetime,os
REPO=Path('/workspace/LLMGameEngine');ROOT=Path('/workspace/.cache/llmge-rice-contact-block-20261013');RAW=REPO/'artifacts/physics-rice-contact-block-cloud-20261013';SDK='/workspace/.tools/dotnet-10.0.401/dotnet'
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
def block(name='block-runtime'):
 m=json.loads((RAW/(name+'-source-manifest.json')).read_text());check(m)
 product=[SDK,str(ROOT/name/'product/Engine.Physics.RiceRuntime.Probe.dll')]
 order=['scalar-a','block-a','block-b','scalar-b']
 (RAW/(name+'-run-order.json')).write_text(json.dumps(dict(order=order,windows=['first','second'],scope='Same frozen numerical/harness DLL, private flag false/true in separate process ABBA. Original warm retained. New algorithm cross Save/work differences recorded; own Save29/public42-17-7 Replay32/Load16 and oracle strict. No other builds/engine runs during clocks.'),indent=2)+'\n')
 for label in order:
  for window in ['first','second']:
   r=run(name+'-'+label+'-'+window,product+['--contact-block',str(label.startswith('block')).lower()],window)
   assert all(len(t['BlockWork'])==(15 if name=='block-v2-runtime' else 12) for t in r['Measured'])
   if label.startswith('scalar'):assert all(all(v==0 for v in t['BlockWork'].values()) for t in r['Measured'])
  check(m)
 for window in ['first','second']:
  for a,b in [('scalar-a','block-a'),('scalar-b','block-b')]:cross(name+'-'+a+'-'+window,name+'-'+b+'-'+window,False)
  cross(name+'-scalar-a-'+window,name+'-scalar-b-'+window)
  cross(name+'-block-a-'+window,name+'-block-b-'+window)
 if name=='block-runtime':
  legacy=json.loads((RAW/'baseline-runtime-source-manifest.json').read_text());check(legacy)
  for window in ['first','second']:
   label='legacy-scalar-'+window
   r=run(label,[SDK,str(ROOT/'baseline-runtime/product/Engine.Physics.RiceRuntime.Probe.dll')],window)
   assert all(t['BlockWork']=={} for t in r['Measured'])
   cross(label,name+'-scalar-a-'+window)
  check(legacy)
 elif name=='block-v2-runtime':
  for window in ['first','second']:cross('legacy-scalar-'+window,name+'-scalar-a-'+window)
if __name__=='__main__':block(sys.argv[1] if len(sys.argv)>1 else 'block-runtime')
