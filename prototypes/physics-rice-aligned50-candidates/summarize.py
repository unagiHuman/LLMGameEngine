"""Read frozen results; no Build or engine execution."""
from pathlib import Path
import hashlib,json,math,os,statistics
REPO=Path(__file__).resolve().parents[2];HERE=Path(__file__).resolve().parent
RAW=Path(os.environ.get('RICE_CANDIDATES50_RAW',str(REPO/'artifacts/physics-rice-aligned50-candidates-cloud-20261015')))
MODES=['tree','tree-v2','cutoff','gap','early','layout']
def stats(v):
    v=sorted(v);return dict(count=len(v),mean=statistics.mean(v),median=statistics.median(v),p95=v[math.ceil(len(v)*.95)-1],maximum=max(v),over20=sum(x>20 for x in v))
def read(name):
    p=RAW/name/'report.json';r=json.loads(p.read_text());assert r['Status']=='passed' and r['Failure'] is None
    assert r['ReplayTicks']==25 and r['LoadSuffixTicks']==13
    assert len(r['Warm'])==len(r['Measured'])==25
    for x in r['Warm']+r['Measured']:
        assert x['Quality']['PairChecks']==499500 and x['Statistics']['EscapedGrains']==0
        assert all(x['Quality'][k]<=.2501 for k in ('PairMillimetres','BowlMillimetres','FloorMillimetres'))
    return r
def cgroup(name):
    d=json.loads((RAW/(name+'-command.json')).read_text())
    def parse(s):return dict((k,int(v)) for k,v in (x.split() for x in s.splitlines()))
    a,b=parse(d['cpuStatBefore']),parse(d['cpuStatAfter']);return {k:b[k]-a[k] for k in a}
result=dict(scope='Five independent numerical candidates at unchanged fixed50Hz/Aligned motion. Original typed consumer/Core binary pinned across numerical DLLs. No optimizer success inferred from a phase scope or another cohort.',baseHead='f73f9fc30deee8b94cbd2c20d7e71579b8d611b1',rawRoot=str(RAW),candidates={},comparisons={},focused={},sources={},products={})
rows=[];reports={}
for mode in MODES:
    names=[f'{mode}-{variant}-{rep}-{w}' for variant in ('base',mode) for rep in ('a','b') for w in ('first','second')]
    if not all((RAW/n/'report.json').exists() for n in names):continue
    rr={n:read(n) for n in names};reports.update(rr);out=dict(windows={},reports={})
    for n,r in rr.items():
        rows+=r['Warm']+r['Measured'];out['reports'][n]=dict(summary=r['Summary'],host=r['Host'],cgroupDelta=cgroup(n),sha256=hashlib.sha256((RAW/n/'report.json').read_bytes()).hexdigest())
    for w in ('first','second'):
        window={}
        for label,variant in [('base','base'),('candidate',mode)]:
            r=sum([rr[f'{mode}-{variant}-{rep}-{w}']['Measured'] for rep in ('a','b')],[])
            warm=sum([rr[f'{mode}-{variant}-{rep}-{w}']['Warm'] for rep in ('a','b')],[])
            window[label]=dict(wallMilliseconds=stats([x['Milliseconds'] for x in r]),warmWallMilliseconds=stats([x['Milliseconds'] for x in warm]),meanAllocatedBytes=statistics.mean(x['AllocatedBytes'] for x in r),meanProcessAllocatedBytes=statistics.mean(x['ProcessAllocatedBytes'] for x in r),gc={k:sum(x[k] for x in r) for k in ('Gen0','Gen1','Gen2')})
        window['candidateMeanChangePercent']=100*(window['candidate']['wallMilliseconds']['mean']/window['base']['wallMilliseconds']['mean']-1)
        out['windows'][w]=window
    result['candidates'][mode]=out
for p in sorted(RAW.glob('*-vs-*.json')):result['comparisons'][p.name]=json.loads(p.read_text())
result['cpuDiagnostics']={}
for mode in ('gap','early','layout'):
    names=[f'cpu-{mode}-{variant}-{rep}-{w}' for variant in ('base',mode) for rep in ('a','b') for w in ('first','second')]
    if not all((RAW/n/'report.json').exists() for n in names):continue
    rr={n:read(n) for n in names};reports.update(rr);out=dict(scope='Separate one-time diagnostic cohort, identical original thread-CPU consumer binary across variants, exact numerical DLLs reused. Never pool with primary; warm CPU was not collected.',windows={},reports={})
    for n,r in rr.items():
        rows+=r['Warm']+r['Measured'];out['reports'][n]=dict(summary=r['Summary'],cgroupDelta=cgroup(n),sha256=hashlib.sha256((RAW/n/'report.json').read_bytes()).hexdigest())
    for w in ('first','second'):
        window={}
        for label,variant in [('base','base'),('candidate',mode)]:
            r=sum([rr[f'cpu-{mode}-{variant}-{rep}-{w}']['Measured'] for rep in ('a','b')],[])
            window[label]=dict(wallMilliseconds=stats([x['Milliseconds'] for x in r]),threadCpuMilliseconds=stats([x['ThreadCpuMilliseconds'] for x in r]))
        window['candidateThreadCpuMeanChangePercent']=100*(window['candidate']['threadCpuMilliseconds']['mean']/window['base']['threadCpuMilliseconds']['mean']-1)
        window['candidateWallMeanChangePercent']=100*(window['candidate']['wallMilliseconds']['mean']/window['base']['wallMilliseconds']['mean']-1)
        out['windows'][w]=window
    result['cpuDiagnostics'][mode]=out
if all((RAW/f'early-audit-{w}'/'report.json').exists() for w in ('first','second')):
    result['earlyOpportunities']={}
    for w in ('first','second'):
        n='early-audit-'+w;r=read(n);reports[n]=r;rows+=r['Warm']+r['Measured'];audit={k:statistics.mean(x['AuditWork'][k] for x in r['Measured']) for k in r['Measured'][0]['AuditWork'] if k.startswith('auditLoadEarly')}
        assert all(x['Statistics']['RetryCount']==0 for x in r['Warm']+r['Measured'])
        assert 0<=audit['auditLoadEarlyHits']<=audit['auditLoadEarlySafe']<=audit['auditLoadEarlyEligible']
        result['earlyOpportunities'][w]=dict(privateCountsPerTick=audit,scope='Private counter observer only; three long fields/24 bytes, no arrays. No elapsed-time performance claim.',cgroupDelta=cgroup(n))
for p in sorted(RAW.glob('*-source-manifest.json')):
    m=json.loads(p.read_text());result['sources'][p.name]=dict(sourceRoot=m['sourceRoot'],inputCount=len(m['files']),csharpCount=sum(f.endswith('.cs') for f in m['files']),manifestSha256=hashlib.sha256(p.read_bytes()).hexdigest(),files=m['files'] if p.name=='base-source-manifest.json' else None)
for p in sorted(RAW.glob('*-product-manifest.json')):result['products'][p.name]=json.loads(p.read_text())
for folder in sorted(RAW.glob('*fixtures')):
    if folder.is_dir():
        for p in sorted(folder.glob('*.json')):
            r=json.loads(p.read_text());result['focused'][str(p.relative_to(RAW))]=r
result['verification']=dict(reportCount=len(reports),warmMeasuredRowCount=len(rows),gzipSaveStreams=2*len(reports),comparisons=len(result['comparisons']),maximumOracleMillimetres={k:max(x['Quality'][k] for x in rows) for k in ('PairMillimetres','BowlMillimetres','FloorMillimetres')} if rows else {},measuredGc={k:sum(x[k] for r in reports.values() for x in r['Measured']) for k in ('Gen0','Gen1','Gen2')},cgroupThrottledProcesses=sum(cgroup(n)['nr_throttled']>0 for n in reports))
(HERE/'results.json').write_text(json.dumps(result,indent=2)+'\n')
for mode,v in result['candidates'].items():
    print(mode,[(w,round(x['base']['wallMilliseconds']['mean'],6),round(x['candidate']['wallMilliseconds']['mean'],6),round(x['candidateMeanChangePercent'],3)) for w,x in v['windows'].items()])
for mode,v in result['cpuDiagnostics'].items():
    print('CPU',mode,[(w,round(x['base']['threadCpuMilliseconds']['mean'],6),round(x['candidate']['threadCpuMilliseconds']['mean'],6),round(x['candidateThreadCpuMeanChangePercent'],3)) for w,x in v['windows'].items()])
if 'earlyOpportunities' in result:print('early actual hits',result['earlyOpportunities'])
print(result['verification'])
