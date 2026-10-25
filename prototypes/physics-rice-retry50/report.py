"""Aggregate completed evidence only; no build/engine process."""
from pathlib import Path
import gzip,hashlib,json,math,os,statistics,struct
HERE=Path(__file__).resolve().parent;REPO=HERE.parents[1]
RAW=Path(os.environ.get('RICE_RETRY50_RAW',str(REPO/'artifacts/physics-rice-retry50-cloud-20261015')))
PEAKS={'first':[0,9,12,13],'second':[3,9,10,12,13]}
def stats(a):
    a=sorted(a);return dict(count=len(a),mean=statistics.mean(a),median=statistics.median(a),p95=a[math.ceil(.95*len(a))-1],maximum=max(a),over20=sum(x>20 for x in a))
def verify_report(p):
    r=json.loads(p.read_text());assert r['Status']=='passed' and r['ReplayTicks']==25 and r['LoadSuffixTicks']==13
    for phase,key in [('warm','Warm'),('measured','Measured')]:
        with gzip.open(p.parent/(phase+'-saves.bin.gz'),'rb') as f:
            for row in r[key]:
                n=struct.unpack('<i',f.read(4))[0];assert 0<n<6*1024*1024;b=f.read(n)
                assert len(b)==n and hashlib.sha256(b).hexdigest()==row['SaveSha256']
                assert row['Quality']['PairChecks']==499500 and row['Statistics']['EscapedGrains']==0
                assert all(row['Quality'][k]<=.2501 for k in ['PairMillimetres','BowlMillimetres','FloorMillimetres'])
            assert not f.read()
    return r
reports={p.parent.name:verify_report(p) for p in RAW.glob('*/report.json') if 'Status' in json.loads(p.read_text())}
result=dict(primary={},cpuDiagnostic={},fresh={},focused={},commands={},sources={},products={},comparisons={})
for p in sorted(RAW.glob('*-run-order.json')):
    mode=p.name.removesuffix('-run-order.json');order=json.loads(p.read_text())
    names=[f'{mode}-{v}-{r}-{w}' for v in ['base','candidate'] for r in ['a','b'] for w in ['first','second']]
    if not all(n in reports for n in names):continue
    out=dict(parent=order['parent'],kind=order['kind'],windows={})
    for w in ['first','second']:
        window={}
        for v in ['base','candidate']:
            rows=sum([reports[f'{mode}-{v}-{rep}-{w}']['Measured'] for rep in ['a','b']],[])
            warm=sum([reports[f'{mode}-{v}-{rep}-{w}']['Warm'] for rep in ['a','b']],[])
            data=dict(wallMilliseconds=stats([r['Milliseconds'] for r in rows]),peakWallMilliseconds=stats([r['Milliseconds'] for r in rows if r['RelativeTick'] in PEAKS[w]]),warmWallMilliseconds=stats([r['Milliseconds'] for r in warm]),statisticsMean={k:statistics.mean(r['Statistics'][k] for r in rows) for k in rows[0]['Statistics']},adaptiveMean={k:statistics.mean(r['AdaptiveWork'][k] for r in rows) for k in rows[0]['AdaptiveWork']},privateCountersMean={k:statistics.mean(r['AuditWork'].get(k,0) for r in rows) for k in rows[0]['AuditWork']},gc={k:sum(r[k] for r in rows) for k in ['Gen0','Gen1','Gen2']},meanAllocatedBytes=statistics.mean(r['AllocatedBytes'] for r in rows))
            if mode.startswith('cpu-'):
                assert all(r['ThreadCpuMilliseconds']>0 for r in rows)
                data.update(threadCpuMilliseconds=stats([r['ThreadCpuMilliseconds'] for r in rows]),peakThreadCpuMilliseconds=stats([r['ThreadCpuMilliseconds'] for r in rows if r['RelativeTick'] in PEAKS[w]]))
            window[v]=data
        for key in ['wallMilliseconds','peakWallMilliseconds']+(['threadCpuMilliseconds','peakThreadCpuMilliseconds'] if mode.startswith('cpu-') else []):window[key+'MeanChangePercent']=100*(window['candidate'][key]['mean']/window['base'][key]['mean']-1)
        out['windows'][w]=window
    result['cpuDiagnostic' if mode.startswith('cpu-') else 'primary'][mode]=out
for p in RAW.glob('*fresh/seed-report.json'):result['fresh'][p.parent.name]=json.loads(p.read_text())
for p in RAW.glob('*/*fixtures.json'):result['focused'][str(p.relative_to(RAW))]=json.loads(p.read_text())
for p in RAW.glob('*-command.json'):
    c=json.loads(p.read_text());parse=lambda s:{k:int(v) for k,v in (l.split() for l in s.splitlines())};a,b=parse(c['cpuStatBefore']),parse(c['cpuStatAfter'])
    result['commands'][p.name]=dict(exitCode=c['exitCode'],physicsDllSha256=c['physicsDllSha256'],throttleDelta={k:b[k]-a[k] for k in ['nr_throttled','throttled_usec']})
for pattern,key in [('*-source-manifest.json','sources'),('*-product-manifest.json','products'),('*-vs-*.json','comparisons')]:
    for p in RAW.glob(pattern):result[key][p.name]=json.loads(p.read_text())
result['algorithmDeltas']={p.name:json.loads(p.read_text()) for p in RAW.glob('*-algorithm-delta.json')}
rows=sum([r['Warm']+r['Measured'] for r in reports.values()],[])
result['verification']=dict(reports=len(reports),warmMeasuredRows=len(rows),gzipFiles=2*len(reports),fullSaveHashesChecked=len(rows),comparisonPairs=len(result['comparisons']),freshRuns=len(result['fresh']),allMeasuredGc={k:sum(r[k] for r in rows) for k in ['Gen0','Gen1','Gen2']},maximumOracleMillimetres={k:max(r['Quality'][k] for r in rows) for k in ['PairMillimetres','BowlMillimetres','FloorMillimetres']} if rows else {})
(HERE/'results.json').write_text(json.dumps(result,indent=2)+'\n')
for group in ['primary','cpuDiagnostic']:
    for name,c in result[group].items():print(group,name,[(w,round(x['base']['wallMilliseconds']['mean'],4),round(x['candidate']['wallMilliseconds']['mean'],4),round(x['wallMillisecondsMeanChangePercent'],2),round(x['peakWallMillisecondsMeanChangePercent'],2),x['candidate']['statisticsMean']['SegmentRetries'],x['candidate']['statisticsMean']['Substeps']) for w,x in c['windows'].items()])
print(result['verification'])
