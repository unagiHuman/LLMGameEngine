"""Aggregate saved reports only; diagnostic clocks never become speedup evidence."""
from pathlib import Path
import hashlib,json,math,os,statistics
HERE=Path(__file__).resolve().parent;REPO=HERE.parents[1]
RAW=Path(os.environ.get('RICE_PEAK50_RAW',str(REPO/'artifacts/physics-rice-peak50-cloud-20261015')))
PEAKS={'first':[0,9,12,13],'second':[3,9,10,12,13]}
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def stats(v):
    v=sorted(v);return dict(count=len(v),mean=statistics.mean(v),median=statistics.median(v),p95=v[math.ceil(.95*len(v))-1],maximum=max(v),over20=sum(x>20 for x in v))
def cgroup(name):
    c=json.loads((RAW/(name+'-command.json')).read_text());parse=lambda s:dict((k,int(v)) for k,v in (x.split() for x in s.splitlines()))
    a,b=parse(c['cpuStatBefore']),parse(c['cpuStatAfter']);return {k:b[k]-v for k,v in a.items()}
def read(name):
    r=json.loads((RAW/name/'report.json').read_text());assert r['Status']=='passed' and r['Failure'] is None
    assert r['ReplayTicks']==25 and r['LoadSuffixTicks']==13 and len(r['Warm'])==len(r['Measured'])==25
    for row in r['Warm']+r['Measured']:
        assert row['Quality']['PairChecks']==499500 and row['Statistics']['RetryCount']==0 and row['Statistics']['EscapedGrains']==0
        assert all(row['Quality'][k]<=.2501 for k in ['PairMillimetres','BowlMillimetres','FloorMillimetres'])
    return r
result=dict(baseHead='340197c704c927117ac85dad7827b1239eb641bf',normalNumericalHead='7d70d09c4202dfb84448d6b4d33918ab55a90eb7',scope='Original W11 inputs and fixed50/Aligned. Primary and separate CPU cohorts kept separate. Peak ticks selected from prior unchanged baseline before this trial.',peakRelativeTicks=PEAKS,primary={},cpu={},observer={},guardObserver={},reports={},comparisons={},sources={},products={},focused={})
allreports={}
for prefix,target in [('',result['primary']),('cpu-',result['cpu'])]:
    for mode in ['repair','retry','residual','combined']:
        names=[f'{prefix}{mode}-{variant}-{rep}-{w}' for variant in ['base',mode] for rep in ['a','b'] for w in ['first','second']]
        if not all((RAW/n/'report.json').exists() for n in names):continue
        rr={n:read(n) for n in names};allreports.update(rr);out={}
        for w in ['first','second']:
            window={}
            for label,variant in [('base','base'),('candidate',mode)]:
                rows=sum([rr[f'{prefix}{mode}-{variant}-{rep}-{w}']['Measured'] for rep in ['a','b']],[])
                warm=sum([rr[f'{prefix}{mode}-{variant}-{rep}-{w}']['Warm'] for rep in ['a','b']],[])
                window[label]=dict(wallMilliseconds=stats([r['Milliseconds'] for r in rows]),peakWallMilliseconds=stats([r['Milliseconds'] for r in rows if r['RelativeTick'] in PEAKS[w]]),warmWallMilliseconds=stats([r['Milliseconds'] for r in warm]),perTickWallMilliseconds={i:stats([r['Milliseconds'] for r in rows if r['RelativeTick']==i]) for i in range(25)},meanAllocatedBytes=statistics.mean(r['AllocatedBytes'] for r in rows),meanProcessAllocatedBytes=statistics.mean(r['ProcessAllocatedBytes'] for r in rows),gc={k:sum(r[k] for r in rows) for k in ['Gen0','Gen1','Gen2']})
                if prefix:
                    window[label].update(threadCpuMilliseconds=stats([r['ThreadCpuMilliseconds'] for r in rows]),peakThreadCpuMilliseconds=stats([r['ThreadCpuMilliseconds'] for r in rows if r['RelativeTick'] in PEAKS[w]]))
            for key in ['wallMilliseconds','peakWallMilliseconds']+(['threadCpuMilliseconds','peakThreadCpuMilliseconds'] if prefix else []):
                window[key+'MeanChangePercent']=100*(window['candidate'][key]['mean']/window['base'][key]['mean']-1)
            out[w]=window
        target[mode]=out
for w in ['first','second']:
    n='observe-'+w
    if not (RAW/n/'report.json').exists():continue
    r=read(n);allreports[n]=r;rows=[]
    for row in r['Measured']:
        a=row['AuditWork'];passes=int(a['auditLoadPeakPassCount']);assert passes==row['Statistics']['PositionIterations']
        assert a['auditLoadPeakTrialAccepted']==row['Statistics']['Substeps'] and a['auditLoadPeakTrialFailed']==row['Statistics']['SegmentRetries']
        curve=[dict(passNumber=i,pairRaw=a[f'auditLoadPeakPairPass{i:02}'],bowlRaw=a[f'auditLoadPeakBowlPass{i:02}'],changedBodies=a[f'auditLoadPeakMovedPass{i:02}']) for i in range(passes+1)]
        rows.append(dict(relativeTick=row['RelativeTick'],positionPasses=passes,firstQualityPassingPass=next((i for i,x in enumerate(curve) if x['pairRaw']<=1630 and x['bowlRaw']<=1630),None),curve=curve,trialCounters={k:v for k,v in a.items() if k.startswith('auditLoadPeak') and not any(x in k for x in ['PairPass','BowlPass','MovedPass'])}))
    avg={k:statistics.mean(x['AuditWork'][k] for x in r['Measured']) for k in r['Measured'][0]['AuditWork'] if k.startswith('auditLoadPeak') and not any(x in k for x in ['PairPass','BowlPass','MovedPass','PassCount'])}
    result['observer'][w]=dict(scope='Pure-read all-pair integer pass oracle and coarse ON trial clocks; wall times unusable as normal performance. Accepted means interval guard success before integration/Relax, not whole-Step commit. Trial clocks exclude rollback and Relax. Normal bounded W11 inputs only; extreme synthetic all-pair overflow is outside this observer scope.',rows=rows,meanTrialCounters=avg)
for w in ['first','second']:
    n='guards-'+w
    if not (RAW/n/'report.json').exists():continue
    r=read(n);allreports[n]=r;rows=[];prefix='auditLoadPeakGuard';keys=['PostPair','PostFloor','PostBowl','GrowthPair','GrowthFloor','GrowthBowl','Truncated']
    for row in r['Measured']:
        a=row['AuditWork'];assert sum(a[prefix+k] for k in ['PostPair','PostFloor','PostBowl'])==row['Statistics']['SegmentRetries']
        events=[{k:a[f'{prefix}Event{i}{k}'] for k in ['Kind','Post','A','B','Clock','Width','Move','Budget']} for i in range(min(8,a[prefix+'Count']))]
        rows.append(dict(relativeTick=row['RelativeTick'],counters={k:a[prefix+k] for k in keys},events=events))
    result['guardObserver'][w]=dict(scope='Separate counter-only first-refusal observer, no speed evidence. Post means failed post-impulse trial; growth refusal stops a proposed width expansion and is not a trial rollback. Kind 1/2/3 = pair/floor/bowl. Pair Move is L1 displacement without the existing +8 guard allowance; none of these values is a measured penetration.',totals={k:sum(x['counters'][k] for x in rows) for k in keys},rows=rows)
for n,r in allreports.items():result['reports'][n]=dict(sha256=sha(RAW/n/'report.json'),summary=r['Summary'],host=r['Host'],cgroupDelta=cgroup(n))
for p in sorted(RAW.glob('*-vs-*.json')):result['comparisons'][p.name]=json.loads(p.read_text())
for p in sorted(RAW.glob('*-source-manifest.json')):result['sources'][p.name]=json.loads(p.read_text())
for p in sorted(RAW.glob('*-product-manifest.json')):result['products'][p.name]=json.loads(p.read_text())
for p in RAW.glob('*fixtures/*.json'):result['focused'][str(p.relative_to(RAW))]=json.loads(p.read_text())
rows=[x for r in allreports.values() for x in r['Warm']+r['Measured']]
result['verification']=dict(reports=len(allreports),rows=len(rows),gzipStreams=2*len(allreports),comparisons=len(result['comparisons']),maximumOracleMillimetres={k:max(r['Quality'][k] for r in rows) for k in ['PairMillimetres','BowlMillimetres','FloorMillimetres']} if rows else {},measuredGc={k:sum(r[k] for d in allreports.values() for r in d['Measured']) for k in ['Gen0','Gen1','Gen2']},throttledProcesses=[n for n in allreports if cgroup(n)['nr_throttled']])
(HERE/'results.json').write_text(json.dumps(result,indent=2)+'\n')
for group in ['primary','cpu']:
    for mode,data in result[group].items():
        key='threadCpuMilliseconds' if group=='cpu' else 'wallMilliseconds';peak='peakThreadCpuMilliseconds' if group=='cpu' else 'peakWallMilliseconds'
        print(group,mode,[(w,round(x['base'][key]['mean'],6),round(x['candidate'][key]['mean'],6),round(x[key+'MeanChangePercent'],3),round(x[peak+'MeanChangePercent'],3)) for w,x in data.items()])
print(result['verification'])
