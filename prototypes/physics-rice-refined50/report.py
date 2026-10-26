"""Aggregate only completed frozen runs, without running engine/build."""
from pathlib import Path
import json,math,os,statistics
HERE=Path(__file__).resolve().parent;REPO=HERE.parents[1]
RAW=Path(os.environ.get('RICE_REFINED50_RAW',str(REPO/'artifacts/physics-rice-refined50-cloud-20261015')))
PEAKS={'first':[0,9,12,13],'second':[3,9,10,12,13]}
def stats(x):
    x=sorted(x);return dict(count=len(x),mean=statistics.mean(x),median=statistics.median(x),p95=x[math.ceil(.95*len(x))-1],maximum=max(x),over20=sum(a>20 for a in x))
result=dict(scope='New Refined trajectory allowed, same starting body/warm. Each version owns exact Replay/Load. Same common consumer/Core, independent ABBA. All timings are direct full Step, profile=false. CPU diagnostic cohort is separate and never pooled into primary wall timing.',candidates={},cpuDiagnostics={},fresh={},comparisons={},sources={},products={})
allrows=[]
for orderfile in sorted(RAW.glob('*-run-order.json')):
    mode=orderfile.name.removesuffix('-run-order.json');order=json.loads(orderfile.read_text())
    names=[f'{mode}-{variant}-{rep}-{w}' for variant in ['base','candidate'] for rep in ['a','b'] for w in ['first','second']]
    if not all((RAW/n/'report.json').exists() for n in names):continue
    rr={n:json.loads((RAW/n/'report.json').read_text()) for n in names}
    if not all(r['Status']=='passed' for r in rr.values()):continue
    out=dict(parent=order['parent'],windows={},reports={})
    for n,r in rr.items():
        assert r['ReplayTicks']==25 and r['LoadSuffixTicks']==13
        for row in r['Warm']+r['Measured']:
            assert row['Quality']['PairChecks']==499500 and row['Statistics']['EscapedGrains']==0
            assert all(row['Quality'][k]<=.2501 for k in ['PairMillimetres','BowlMillimetres','FloorMillimetres'])
        out['reports'][n]=r['Summary'];allrows+=r['Warm']+r['Measured']
    for w in ['first','second']:
        window={}
        for variant in ['base','candidate']:
            rows=sum([rr[f'{mode}-{variant}-{rep}-{w}']['Measured'] for rep in ['a','b']],[])
            warm=sum([rr[f'{mode}-{variant}-{rep}-{w}']['Warm'] for rep in ['a','b']],[])
            window[variant]=dict(wallMilliseconds=stats([r['Milliseconds'] for r in rows]),warmWallMilliseconds=stats([r['Milliseconds'] for r in warm]),peakWallMilliseconds=stats([r['Milliseconds'] for r in rows if r['RelativeTick'] in PEAKS[w]]),meanPositionPasses=statistics.mean(r['Statistics']['PositionIterations'] for r in rows),meanGeometryChecks=statistics.mean(r['Statistics']['GeometryChecks'] for r in rows),meanSubsteps=statistics.mean(r['Statistics']['Substeps'] for r in rows),meanSegmentRetries=statistics.mean(r['Statistics']['SegmentRetries'] for r in rows),meanPairTests=statistics.mean(r['Statistics']['PairTests'] for r in rows),gc={k:sum(r[k] for r in rows) for k in ['Gen0','Gen1','Gen2']},meanAllocatedBytes=statistics.mean(r['AllocatedBytes'] for r in rows))
            if mode.startswith('cpu-'):
                assert all(r['ThreadCpuMilliseconds']>0 for r in rows)
                window[variant].update(threadCpuMilliseconds=stats([r['ThreadCpuMilliseconds'] for r in rows]),peakThreadCpuMilliseconds=stats([r['ThreadCpuMilliseconds'] for r in rows if r['RelativeTick'] in PEAKS[w]]))
        for key in ['wallMilliseconds','peakWallMilliseconds']:window[key+'MeanChangePercent']=100*(window['candidate'][key]['mean']/window['base'][key]['mean']-1)
        if mode.startswith('cpu-'):
            for key in ['threadCpuMilliseconds','peakThreadCpuMilliseconds']:window[key+'MeanChangePercent']=100*(window['candidate'][key]['mean']/window['base'][key]['mean']-1)
        out['windows'][w]=window
    result['cpuDiagnostics' if mode.startswith('cpu-') else 'candidates'][mode]=out
for p in RAW.glob('*fresh*/seed-report.json'):
    r=json.loads(p.read_text());result['fresh'][p.parent.name]=r
for p in RAW.glob('*-vs-*.json'):result['comparisons'][p.name]=json.loads(p.read_text())
for p in RAW.glob('*-source-manifest.json'):result['sources'][p.name]=json.loads(p.read_text())
for p in RAW.glob('*-product-manifest.json'):result['products'][p.name]=json.loads(p.read_text())
result['verification']=dict(measureReports=len(allrows)//50,warmMeasuredRows=len(allrows),freshRuns=len(result['fresh']),freshTickCounts={k:len(v['Quality']) for k,v in result['fresh'].items()},maximumMeasuredOracleMillimetres={k:max(r['Quality'][k] for r in allrows) for k in ['PairMillimetres','BowlMillimetres','FloorMillimetres']} if allrows else {})
result['focused']={str(p.relative_to(RAW)):json.loads(p.read_text()) for p in sorted(RAW.glob('*/*fixtures.json'))}
result['commandEvidence']={}
for p in sorted(RAW.glob('*-command.json')):
    c=json.loads(p.read_text())
    def parse(s):return {k:int(v) for k,v in (line.split() for line in s.splitlines())}
    before,after=parse(c['cpuStatBefore']),parse(c['cpuStatAfter'])
    result['commandEvidence'][p.name]=dict(exitCode=c['exitCode'],processWallSeconds=c['processWallSeconds'],physicsDllSha256=c['physicsDllSha256'],cgroupDelta={k:after[k]-before[k] for k in ['nr_throttled','throttled_usec']})
result['auxiliaryReports']={}
for p in sorted(RAW.glob('*/report.json')):
    if p.parent.name in {n for section in ['candidates','cpuDiagnostics'] for c in result[section].values() for n in c['reports']}:continue
    r=json.loads(p.read_text())
    if 'Status' not in r:continue
    assert r['Status']=='passed'
    result['auxiliaryReports'][p.parent.name]=dict(status=r['Status'],replayTicks=r['ReplayTicks'],loadSuffixTicks=r['LoadSuffixTicks'],warmRows=len(r['Warm']),measuredRows=len(r['Measured']),summary=r['Summary'],scope='Guard observer timing excluded from speed claims; own-seed runs validate candidate-generated trajectories.')
offline=RAW/'guard-proof-offline-v1.json'
if offline.exists():
    r=json.loads(offline.read_text())
    result['guardOffline']={name:{k:v for k,v in c.items() if k not in ['path','pairs','bowls']} for name,c in r['cohorts'].items()}
for name in ['probe-smoke-outcome','final-normal-source-manifest']:
    p=RAW/(name+'.json')
    if p.exists():result[name]=json.loads(p.read_text())
result['publicEntrySmoke']={str(p.relative_to(RAW)):json.loads(p.read_text()) for pattern in ['*-lab-*/summary.json','*-probe-*/report.json'] for p in RAW.glob(pattern)}
(HERE/'results.json').write_text(json.dumps(result,indent=2)+'\n')
for mode,v in result['candidates'].items():
    print(mode,[(w,round(x['base']['wallMilliseconds']['mean'],4),round(x['candidate']['wallMilliseconds']['mean'],4),round(x['wallMillisecondsMeanChangePercent'],2),round(x['peakWallMillisecondsMeanChangePercent'],2),x['base']['meanPositionPasses'],x['candidate']['meanPositionPasses']) for w,x in v['windows'].items()])
print(result['verification'])
for mode,v in result['cpuDiagnostics'].items():print(mode,[(w,x['threadCpuMillisecondsMeanChangePercent'],x['peakThreadCpuMillisecondsMeanChangePercent']) for w,x in v['windows'].items()])
