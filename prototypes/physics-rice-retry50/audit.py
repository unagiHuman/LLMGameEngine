"""Offline full-byte comparison audit; never builds or runs the engine."""
from pathlib import Path
import gzip,hashlib,json,os,struct
HERE=Path(__file__).resolve().parent;REPO=HERE.parents[1]
RAW=Path(os.environ.get('RICE_RETRY50_RAW',str(REPO/'artifacts/physics-rice-retry50-cloud-20261015')))
ROOT=Path(os.environ.get('RICE_RETRY50_ROOT','/workspace/.cache/llmge-rice-retry50-20261015'))
GROUPS=['Statistics','AdaptiveWork','CoverageWork','GeometryWork']
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def saves(folder,phase,n):
    out=[]
    with gzip.open(folder/(phase+'-saves.bin.gz'),'rb') as f:
        for _ in range(n):
            size=struct.unpack('<i',f.read(4))[0];assert 0<size<6*1024*1024;b=f.read(size);assert len(b)==size;out.append(b)
        assert not f.read()
    return out
comparisons=[]
for p in sorted(RAW.glob('*-vs-*.json')):
    c=json.loads(p.read_text());a,b=Path(c['a']),Path(c['b']);ra,rb=json.loads((a/'report.json').read_text()),json.loads((b/'report.json').read_text())
    allowed=c['publicWorkExactExcept']
    assert allowed in [[],['SupportTopologyBuildRows','SupportTopologyReuseRows']]
    for phase,key in [('warm','Warm'),('measured','Measured')]:
        sa,sb=saves(a,phase,len(ra[key])),saves(b,phase,len(rb[key]));assert sa==sb,(a,b,key,'Save')
        for u,v in zip(ra[key],rb[key],strict=True):
            for g in GROUPS:
                x,y=u[g],v[g]
                if g=='AdaptiveWork' and allowed:
                    assert sum(x[k] for k in allowed)==sum(y[k] for k in allowed)
                    x={k:v for k,v in x.items() if k not in allowed};y={k:v for k,v in y.items() if k not in allowed}
                assert x==y,(a,b,key,g)
            if c.get('privateDiagnosticsExact'):assert u['AuditWork']==v['AuditWork']
    comparisons.append(p.name)
manifests={}
for pattern in ['*-source-manifest.json','*-product-manifest.json']:
    for p in sorted(RAW.glob(pattern)):
        # Historical pre-pin hashes describe the compiler's output before the
        # common consumer/Core/numeric pin. They are retained as provenance,
        # not claims about the current overwritten executable directory.
        if '-as-built-product-manifest' in p.name:continue
        m=json.loads(p.read_text());root=Path(m.get('sourceRoot',m.get('productRoot')))
        assert all(sha(root/f)==h for f,h in m['files'].items()),p
        manifests[p.name]=len(m['files'])
base=json.loads((RAW/'base-source-manifest.json').read_text())['files'];normal={}
for f,h in base.items():
    if f=='tests/Engine.Physics.RiceFixedStep.Probe/Program.cs':continue
    assert sha(REPO/f)==h,f;normal[f]=h
result=dict(exactComparisonPairs=len(comparisons),manifests=manifests,normalSourceInputsUnchanged=len(normal),normalSourceFiles=normal,scope='Full compressed-trace bytes and all public work except the declared two actual topology counters; their sum still exact. Private counters exact for A/B repeats. Normal production/API source remains the published gain100. Full row SHA/oracle are checked separately by report.py.')
(HERE/'audit-results.json').write_text(json.dumps(result,indent=2)+'\n');print(dict(comparisonPairs=len(comparisons),manifests=len(manifests),normalUnchanged=len(normal)))
