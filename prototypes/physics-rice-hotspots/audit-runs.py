from pathlib import Path
import datetime, gzip, hashlib, json, os, resource, statistics, struct, subprocess, sys

REPO=Path('/workspace/LLMGameEngine')
RAW=REPO/'artifacts/physics-rice-hotspots-cloud-20261015'
ROOT=Path('/workspace/.cache/llmge-rice-hotspots-20261015')
SDK='/workspace/.tools/dotnet-10.0.401/dotnet'
SHA={'first':'b73cc0d3916511f0ee69c3a3acbb84406dd2014ed0428571072c245032e62834','second':'cea797230d33c7f60df20d68315f4e193eb0f5d5a025f323dd8b6987ee0b8593'}

def trace(label,phase):
    out=[]
    with gzip.open(RAW/label/(phase+'-saves.bin.gz'),'rb') as f:
        for i in range(32):
            p=f.read(4);assert len(p)==4
            n=struct.unpack('<i',p)[0];assert 0<n<=16*1024*1024
            b=f.read(n);assert len(b)==n;out.append(b)
        assert not f.read()
    return out

def cross(a,b):
    ra=json.loads((RAW/a/'report.json').read_text());rb=json.loads((RAW/b/'report.json').read_text())
    result={'a':a,'b':b,'strict':True}
    for phase,key in [('warm','Warm'),('measured','Measured')]:
        ta,tb=trace(a,phase),trace(b,phase)
        rows=[]
        for i,(x,y) in enumerate(zip(ra[key],rb[key])):
            good=ta[i]==tb[i] and all(x[k]==y[k] for k in ['Statistics','AdaptiveWork','CoverageWork','GeometryWork'])
            assert good,(a,b,phase,i);rows.append(good)
        result[phase]=rows
    (RAW/(a+'-vs-'+b+'.json')).write_text(json.dumps(result,indent=2)+'\n')
    print('strict cross passed',a,b,flush=True)

def run(name,window,product):
    input=REPO/'artifacts/physics-rice-scan-cloud-20261011'/('baseline-before-'+window)/'final.rice.bin'
    assert hashlib.sha256(input.read_bytes()).hexdigest()==SHA[window]
    cmd=[SDK,str(product),'--input',str(input),'--output',str(RAW/name),'--label',name]
    before=Path('/sys/fs/cgroup/cpu.stat').read_text()
    (RAW/(name+'-command.json')).write_text(json.dumps({'command':cmd,'utc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'cpuStatBefore':before,'inputSha256':SHA[window]},indent=2)+'\n')
    with (RAW/(name+'.log')).open('w') as log:
        subprocess.run(cmd,cwd=REPO,stdout=log,stderr=subprocess.STDOUT,check=True)
    (RAW/(name+'-cpu-stat-after.txt')).write_text(Path('/sys/fs/cgroup/cpu.stat').read_text())
    r=json.loads((RAW/name/'report.json').read_text());assert r['Status']=='passed',r['Failure']
    assert len(r['Warm'])==len(r['Measured'])==32 and r['ReplayTicks']==32 and r['LoadSuffixTicks']==16
    for t in r['Measured']:
        assert len(t['Statistics'])==29 and len(t['AdaptiveWork'])==42 and len(t['CoverageWork'])==17 and len(t['GeometryWork'])==7
        assert t['Quality']['PairChecks']==499500
    print(name,r['Summary'],flush=True)
    return r

def aggregate(prefix):
    result={}
    for window in ['first','second']:
        rs=[json.loads((RAW/(prefix+'-'+rep+'-'+window)/'report.json').read_text()) for rep in ['a','b']]
        ticks=[t for r in rs for t in r['Measured']];times=sorted(t['Milliseconds'] for t in ticks)
        result[window]={'count':len(ticks),'meanMs':statistics.mean(times),'medianMs':statistics.median(times),'p95Ms':times[60],'maxMs':times[-1],'overBudget':sum(t>15.625 for t in times),'phaseMeanMs':{k:statistics.mean(t['Timings'][k]*1000/t['Timings']['Frequency'] for t in ticks) for k in ticks[0]['Timings'] if k!='Frequency'},'workMeans':{g:{k:statistics.mean(t[g][k] for t in ticks) for k in ticks[0][g]} for g in ['Statistics','AdaptiveWork','CoverageWork','GeometryWork']},'allocMeanBytes':statistics.mean(t['AllocatedBytes'] for t in ticks),'gc':[sum(t[k] for t in ticks) for k in ['Gen0','Gen1','Gen2']]}
        if ticks[0].get('AuditWork') is not None: result[window]['auditWorkMeans']={k:statistics.mean(t['AuditWork'][k] for t in ticks) for k in ticks[0]['AuditWork']}
    (RAW/(prefix+'-aggregate.json')).write_text(json.dumps(result,indent=2)+'\n')
    print('aggregate saved',prefix,{w:{k:v[k] for k in ['meanMs','medianMs','p95Ms','overBudget']} for w,v in result.items()},flush=True)

if __name__=='__main__':
    prefix=sys.argv[1]
    product=Path(sys.argv[2])
    order=[('a','first'),('a','second'),('b','second'),('b','first')]
    (RAW/(prefix+'-run-order.json')).write_text(json.dumps({'order':order,'method':'Repeated current product, first/second/reversed second/first, no concurrent builds or engine runs. Separate process warm32 original reload measured32; full strict self replay/load. Diagnostic products are timing-perturbed attribution, not an optimization.'},indent=2)+'\n')
    for rep,window in order:run(prefix+'-'+rep+'-'+window,window,product)
    for window in ['first','second']:
        cross(prefix+'-a-'+window,prefix+'-b-'+window)
        if prefix!='current':cross('current-a-'+window,prefix+'-a-'+window)
    aggregate(prefix)
