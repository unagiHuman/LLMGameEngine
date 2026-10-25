"""Serial experiments with frozen binaries and explicit equivalence rules."""
from pathlib import Path
import importlib.util,json,os,sys
HERE=Path(__file__).resolve().parent;REPO=HERE.parents[1]
spec=importlib.util.spec_from_file_location('profile_helpers',HERE.parent/'physics-rice-aligned50-audit/profile.py');h=importlib.util.module_from_spec(spec);spec.loader.exec_module(h)
ROOT=Path(os.environ.get('RICE_RETRY50_ROOT','/workspace/.cache/llmge-rice-retry50-20261015'))
RAW=Path(os.environ.get('RICE_RETRY50_RAW',str(REPO/'artifacts/physics-rice-retry50-cloud-20261015')));h.RAW=RAW
PRIOR=REPO/'artifacts/physics-rice-refined50-cloud-20261015'
ALLOWED=['SupportTopologyBuildRows','SupportTopologyReuseRows']
def invoke(label,product,args,target='runtime'):
    m=json.loads((RAW/(product+'-'+target+'-product-manifest.json')).read_text())
    assert all(h.sha(ROOT/product/('product-'+target)/f)==v for f,v in m['files'].items())
    try:out=h.invoke(label,target,args,product_stage=ROOT/product)
    finally:
        p=RAW/(label+'-command.json');c=json.loads(p.read_text())
        if '--input' in args:
            b=Path(args[args.index('--input')+1]).read_bytes()
            if b[:8]==b'\x07RICEW12':c.update(inputFixedHz=50,inputMotionProfile='TickAligned50',inputAdaptiveProfile='Refined')
        p.write_text(json.dumps(c,indent=2)+'\n')
    return out
def cross(a,b,topology=False,private=False):
    ra,rb=json.loads((a/'report.json').read_text()),json.loads((b/'report.json').read_text())
    for phase,key in [('warm','Warm'),('measured','Measured')]:
        sa,sb=h.saves(a,phase,len(ra[key])),h.saves(b,phase,len(rb[key]));assert sa==sb,(a,b,phase,'Save')
        for u,v in zip(ra[key],rb[key],strict=True):
            for g in h.GROUPS:
                x,y=u[g],v[g]
                if topology and g=='AdaptiveWork':
                    assert sum(x[k] for k in ALLOWED)==sum(y[k] for k in ALLOWED)
                    x={k:v for k,v in x.items() if k not in ALLOWED};y={k:v for k,v in y.items() if k not in ALLOWED}
                assert x==y,(a.name,b.name,phase,u['RelativeTick'],g)
            if private:assert u['AuditWork']==v['AuditWork'],(a,b,phase,'private counters')
    (RAW/(a.name+'-vs-'+b.name+'.json')).write_text(json.dumps(dict(a=str(a),b=str(b),fullSaveBytesExact=True,publicWorkExactExcept=ALLOWED if topology else [],privateDiagnosticsExact=private),indent=2)+'\n')
action,name=sys.argv[1:3]
if action in ['measure','cpu']:
    parent=sys.argv[3];kind=sys.argv[4] if len(sys.argv)>4 else 'topology';prefix='cpu-' if action=='cpu' else '';label=prefix+name
    order=[(v,r,w) for v,r in [('base','a'),('candidate','a'),('candidate','b'),('base','b')] for w in ['first','second']]
    p=RAW/(label+'-run-order.json');assert not p.exists();p.write_text(json.dumps(dict(parent=parent,kind=kind,order=order,scope='Primary wall OFF; CPU separate. Same starting physical state, common consumer/Core, no pooling across cohorts.'),indent=2)+'\n')
    for variant,rep,w in order:
        out=invoke(f'{label}-{variant}-{rep}-{w}',prefix+(parent if variant=='base' else name),['--input',str(RAW/'targeted-inputs'/(w+'.rice.bin')),'--profile','false','--label',f'{label}-{variant}-{rep}-{w}'])
        if variant=='base' and parent=='base':cross(PRIOR/f'gain100-direct-candidate-a-{w}',out)
    for v in ['base','candidate']:
        for w in ['first','second']:cross(RAW/f'{label}-{v}-a-{w}',RAW/f'{label}-{v}-b-{w}',private=True)
    if kind=='topology':
        for w in ['first','second']:cross(RAW/f'{label}-base-a-{w}',RAW/f'{label}-candidate-a-{w}',True)
elif action=='fresh':
    invoke(name+'-fresh',name,['--mode','seeds','--fixed-hz','50','--adaptive-profile','refined','--profile','false'])
elif action=='own-seeds':
    for w in ['first','second']:
        invoke(name+'-own-'+w,name,['--input',str(RAW/(name+'-fresh')/(w+'.rice.bin')),'--profile','false','--label',name+'-own-'+w])
elif action=='focused':
    flag=sys.argv[3] if len(sys.argv)>3 else '--refined-fixtures'
    os.environ['RICE_RETRY_FIXTURE_INPUT']=str(RAW/'targeted-inputs/first.rice.bin')
    invoke(name+'-'+flag.removeprefix('--'),name,['--solver','adaptive','--shape','sphere','--ticks','1',flag],target='focused')
elif action=='compatible':
    for w in ['first','second']:
        seed=REPO/f'artifacts/physics-rice-aligned50-cloud-20261015/seeds-aligned/{w}.rice.bin'
        out=invoke(name+'-compatible-'+w,name,['--input',str(seed),'--profile','false','--label',name+'-compatible-'+w]);cross(PRIOR/f'gain100-direct-base-a-{w}',out)
else:raise ValueError(action)
