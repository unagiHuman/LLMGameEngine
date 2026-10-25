from pathlib import Path
import datetime,gzip,hashlib,json,os,statistics,struct,subprocess,sys
from build import ROOT,RAW,SDK,REPO,check,sha
INPUTS={k:REPO/f'artifacts/physics-rice-scan-cloud-20261011/baseline-before-{k}/final.rice.bin' for k in ['first','second']}
FIELDS=['SaveSha256','Statistics','AdaptiveWork','CoverageWork','GeometryWork']
def read(name):return json.loads((RAW/name/'report.json').read_text())
def snapshots(p):
    data=gzip.decompress(p.read_bytes());o=0;r=[]
    while o<len(data):n=struct.unpack_from('<i',data,o)[0];o+=4;r.append(data[o:o+n]);o+=n
    assert o==len(data);return r
def compare(a,b,strict=True):
    ra,rb=read(a),read(b);assert ra['Status']==rb['Status']=='passed',(a,b)
    out={'left':a,'right':b,'strictExpected':strict,'ticks':{},'exactRows':{},'saveBytesEqual':{}}
    for phase in ['Warm','Measured']:
        diffs={f:sum(x[f]!=y[f] for x,y in zip(ra[phase],rb[phase])) for f in FIELDS}
        assert len(ra[phase])==len(rb[phase])==32
        eq=snapshots(RAW/a/(phase.lower()+'-saves.bin.gz'))==snapshots(RAW/b/(phase.lower()+'-saves.bin.gz'))
        out['ticks'][phase]=32;out['exactRows'][phase]=diffs;out['saveBytesEqual'][phase]=eq
        if strict:assert eq and all(n==0 for n in diffs.values()),out
    (RAW/(a+'-vs-'+b+'.json')).write_text(json.dumps(out,indent=2)+'\n');return out

def cpu():
    return {p:Path(p).read_text() for p in ['/sys/fs/cgroup/cpu.stat','/sys/fs/cgroup/cpu.max'] if Path(p).exists()}
def run_group(snapshot,feature,group):
    check(snapshot);product=ROOT/snapshot/'product/runtime';dll=product/'Engine.Physics.RiceRuntime.Probe.dll';assert dll.exists()
    commands=[]
    for mode,rep in [('none','a'),(feature,'a'),(feature,'b'),('none','b')]:
        for source in INPUTS:
            label=f'{group}-{mode}-{rep}-{source}';dest=RAW/label
            cmd=[SDK,str(dll),'--input',str(INPUTS[source]),'--output',str(dest),'--feature',mode,'--label',label]
            commands.append({'label':label,'command':cmd,'inputSha256':sha(INPUTS[source])})
    cmdfile=RAW/(group+'-commands.json');assert not cmdfile.exists()
    data={'utcStart':datetime.datetime.now(datetime.timezone.utc).isoformat(),'snapshot':snapshot,'feature':feature,'productPhysicsSha256':sha(product/'Engine.Physics.dll'),'productProbeSha256':sha(dll),'sourceManifest':snapshot+'-source-manifest.json','order':'none-a,feature-a,feature-b,none-b; each first then second. Each is independent process. Timings only compared within group.','cpuBefore':cpu(),'commands':commands}
    cmdfile.write_text(json.dumps(data,indent=2)+'\n')
    env=dict(os.environ,DOTNET_ROOT=str(Path(SDK).parent),DOTNET_CLI_HOME='/workspace/.cache/dotnet-cli',NUGET_PACKAGES='/workspace/.cache/nuget/packages')
    for c in commands:
        with (RAW/(c['label']+'.log')).open('w') as log:r=subprocess.run(c['command'],cwd=REPO,env=env,stdout=log,stderr=subprocess.STDOUT)
        print(c['label'],'exit',r.returncode,flush=True)
        if r.returncode:raise RuntimeError((RAW/(c['label']+'.log')).read_text())
    data['cpuAfter']=cpu();data['utcEnd']=datetime.datetime.now(datetime.timezone.utc).isoformat();cmdfile.write_text(json.dumps(data,indent=2)+'\n')
    comparisons=[];strict=not feature.startswith('guard')
    for source in INPUTS:
        for a,b in [(f'none-a-{source}',f'{feature}-a-{source}'),(f'none-b-{source}',f'{feature}-b-{source}'),(f'{feature}-a-{source}',f'{feature}-b-{source}'),(f'none-a-{source}',f'none-b-{source}')]:comparisons.append(compare(group+'-'+a,group+'-'+b,strict or a.split('-')[0]==b.split('-')[0]))
    summary={}
    for mode in ['none',feature]:
        vals={};allrows=[]
        for source in INPUTS:
            rows=[row for rep in ['a','b'] for row in read(f'{group}-{mode}-{rep}-{source}')['Measured']];allrows+=rows
            vals[source]={'meanMs':statistics.mean(x['Milliseconds'] for x in rows),'medianMs':statistics.median(x['Milliseconds'] for x in rows),'overBudget':sum(x['Milliseconds']>15.625 for x in rows),'count':len(rows),'meanPhases':{key:statistics.mean(x['Timings'][key] for x in rows) for key in rows[0]['Timings']},'targetMean':{key:statistics.mean(x['TargetWork'][key] for x in rows) for key in rows[0]['TargetWork']},'gc':[sum(x[key] for x in rows) for key in ['Gen0','Gen1','Gen2']],'meanAllocatedBytes':statistics.mean(x['AllocatedBytes'] for x in rows),'qualityMax':{key:max(x['Quality'][key] for x in rows) for key in rows[0]['Quality']}}
        vals['pooled']={'meanMs':statistics.mean(x['Milliseconds'] for x in allrows),'medianMs':statistics.median(x['Milliseconds'] for x in allrows),'overBudget':sum(x['Milliseconds']>15.625 for x in allrows),'count':len(allrows)};summary[mode]=vals
    out={'group':group,'snapshot':snapshot,'feature':feature,'summary':summary,'comparisons':comparisons}
    (RAW/(group+'-analysis.json')).write_text(json.dumps(out,indent=2)+'\n')
    print(json.dumps(summary),flush=True);check(snapshot)
if __name__=='__main__':run_group(*sys.argv[1:])
