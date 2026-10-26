"""Read-only raw evidence checks; no engine or build is run."""
from pathlib import Path
import gzip,hashlib,json,os,struct
HERE=Path(__file__).resolve().parent;REPO=HERE.parents[1]
RAW=Path(os.environ.get('RICE_REFINED50_RAW',str(REPO/'artifacts/physics-rice-refined50-cloud-20261015')))
GROUPS=['Statistics','AdaptiveWork','CoverageWork','GeometryWork']
def saves(folder,phase,n):
    out=[]
    with gzip.open(folder/(phase+'-saves.bin.gz'),'rb') as f:
        for _ in range(n):
            size=struct.unpack('<i',f.read(4))[0];assert 0<size<6*1024*1024
            b=f.read(size);assert len(b)==size;out.append(b)
        assert not f.read()
    return out
def normalize(b):return b[:7]+b'1'+b[8:36]+b[40:] if b[:8]==b'\x07RICEW12' else b
reports={p.parent:r for p in RAW.glob('*/report.json') if 'Status' in (r:=json.loads(p.read_text()))}
rowCount=0;groupSizes=None;gc={k:0 for k in ['Gen0','Gen1','Gen2']}
for folder,r in reports.items():
    assert r['Status']=='passed' and r['ReplayTicks']==25 and r['LoadSuffixTicks']==13
    for phase,key in [('warm','Warm'),('measured','Measured')]:
        for b,row in zip(saves(folder,phase,len(r[key])),r[key],strict=True):
            assert hashlib.sha256(b).hexdigest()==row['SaveSha256']
            assert row['Quality']['PairChecks']==499500 and row['Statistics']['EscapedGrains']==0
            assert all(row['Quality'][k]<=.2501 for k in ['PairMillimetres','BowlMillimetres','FloorMillimetres'])
            sizes={g:len(row[g]) for g in GROUPS}
            if groupSizes is None:groupSizes=sizes
            assert groupSizes==sizes
            for k in gc:gc[k]+=row[k]
            rowCount+=1
comparisons=[]
for p in RAW.glob('*-vs-*.json'):
    c=json.loads(p.read_text());a,b=Path(c['a']),Path(c['b'])
    ra,rb=json.loads((a/'report.json').read_text()),json.loads((b/'report.json').read_text())
    for phase,key in [('warm','Warm'),('measured','Measured')]:
        assert saves(a,phase,len(ra[key]))==saves(b,phase,len(rb[key]))
        assert len(ra[key])==len(rb[key])
        for x,y in zip(ra[key],rb[key],strict=True):
            for g in GROUPS:assert x[g]==y[g]
    comparisons.append(p.name)
# Earlier cohorts predate delta recording. Derive the same comparison from
# their immutable successful raw files; never rerun an experiment to fill it.
for p in RAW.glob('*-run-order.json'):
    mode=p.name.removesuffix('-run-order.json')
    for w in ['first','second']:
        a,b=RAW/f'{mode}-base-a-{w}',RAW/f'{mode}-candidate-a-{w}'
        if a not in reports or b not in reports:continue
        phases={}
        for phase,key in [('warm','Warm'),('measured','Measured')]:
            sa,sb=saves(a,phase,25),saves(b,phase,25)
            phases[phase]=dict(physicalStateChangedTicks=[i for i,(x,y) in enumerate(zip(sa,sb)) if normalize(x)!=normalize(y)],publicWorkChangedTicks={g:[i for i,(x,y) in enumerate(zip(reports[a][key],reports[b][key])) if x[g]!=y[g]] for g in GROUPS})
        out=RAW/f'{mode}-algorithm-delta-{w}.json'
        expected=dict(base=str(a),candidate=str(b),scope='Expected numerical trajectory difference; only W12 header/profile word normalized.',phases=phases)
        if out.exists():assert json.loads(out.read_text())==expected
        else:out.write_text(json.dumps(expected,indent=2)+'\n')
summary=dict(reports=len(reports),warmMeasuredRows=rowCount,gzipFiles=2*len(reports),fullSaveHashChecks=rowCount,exactComparisonPairs=len(comparisons),publicFieldCounts=groupSizes,gc=gc,scope='Every saved row hash and independent quality; full bytes/public work for recorded compatible or within-version comparisons. Self Replay/Load checked by each consumer, never new/old numerical equality.')
(HERE/'audit-results.json').write_text(json.dumps(summary,indent=2)+'\n');print(json.dumps(summary))
