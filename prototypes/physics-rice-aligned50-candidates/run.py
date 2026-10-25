from pathlib import Path
import importlib.util,json,os,sys
HERE=Path(__file__).resolve().parent
spec=importlib.util.spec_from_file_location('rice_profile_helpers',HERE.parent/'physics-rice-aligned50-audit/profile.py');h=importlib.util.module_from_spec(spec);spec.loader.exec_module(h)
ROOT=Path(os.environ.get('RICE_CANDIDATES50_ROOT','/workspace/.cache/llmge-rice-aligned50-candidates-20261015'))
h.RAW=Path(os.environ.get('RICE_CANDIDATES50_RAW',str(h.REPO/'artifacts/physics-rice-aligned50-candidates-cloud-20261015')))
RAW=h.RAW;action,name=sys.argv[1:3];h.STAGE=ROOT/name
def cross(a,b,layout=False):
    if not layout:return h.cross(a,b)
    ra=json.loads((a/'report.json').read_text());rb=json.loads((b/'report.json').read_text())
    for phase,key in [('warm','Warm'),('measured','Measured')]:
        assert h.saves(a,phase,25)==h.saves(b,phase,25)
        for x,y in zip(ra[key],rb[key]):
            for g in h.GROUPS:
                u,v=dict(x[g]),dict(y[g])
                if g=='GeometryWork':assert u.pop('NormalRowBytes')==88 and v.pop('NormalRowBytes')==64
                assert u==v,(a,b,g)
    (RAW/(a.name+'-vs-'+b.name+'.json')).write_text(json.dumps(dict(a=str(a),b=str(b),fullSaveBytesAndAllPublicWorkExactExceptNormalRowBytes=True,normalRowBytes=[88,64]),indent=2)+'\n')
def productcheck(stage):
    p=json.loads((RAW/(stage+'-runtime-product-manifest.json')).read_text())
    assert all(h.sha(ROOT/stage/'product-runtime'/f)==v for f,v in p['files'].items())
if action=='measure':
    productcheck('base');productcheck(name)
    order=[(mode,rep,w) for mode,rep in [('base','a'),(name,'a'),(name,'b'),('base','b')] for w in ('first','second')]
    (RAW/(name+'-run-order.json')).write_text(json.dumps(dict(order=order,scope='Independent-process ABBA; exact same typed consumer/Core binary; original W11 inputs; warm25 reload measured25; profile=false. No concurrent Build/engine.'),indent=2)+'\n')
    for mode,rep,w in order:
        label=f'{name}-{mode}-{rep}-{w}';out=h.invoke(label,'runtime',['--input',str(h.REPO/f'artifacts/physics-rice-aligned50-cloud-20261015/seeds-aligned/{w}.rice.bin'),'--profile','false','--label',label],product_stage=ROOT/mode)
        reference=RAW/f'{name}-base-a-{w}'
        if out!=reference:cross(reference,out,layout=mode!='base' and ('layout' in name or name=='layout'))
    for w in ('first','second'):h.cross(RAW/f'{name}-{name}-a-{w}',RAW/f'{name}-{name}-b-{w}')
elif action=='focused':
    args=sys.argv[3:];assert args
    h.invoke(name+'-'+args[-1].removeprefix('--'),'focused',['--solver','adaptive','--shape','sphere','--ticks','1',*args])
elif action=='cpu':
    for mode in ('base',name):productcheck('cpu-'+mode)
    order=[(mode,rep,w) for mode,rep in [('base','a'),(name,'a'),(name,'b'),('base','b')] for w in ('first','second')]
    (RAW/('cpu-'+name+'-run-order.json')).write_text(json.dumps(dict(order=order,scope='One prespecified additional ABBA diagnostic for gap/early/layout only, to resolve small full-Step differences and expensive-preparation uncertainty. Same original CPU consumer binary and exact numerical DLLs. Thread CPU and wall are not pooled into primary.'),indent=2)+'\n')
    for mode,rep,w in order:
        label=f'cpu-{name}-{mode}-{rep}-{w}';out=h.invoke(label,'runtime',['--input',str(h.REPO/f'artifacts/physics-rice-aligned50-cloud-20261015/seeds-aligned/{w}.rice.bin'),'--profile','false','--label',label],product_stage=ROOT/('cpu-'+mode))
        reference=RAW/f'{name}-base-a-{w}'
        cross(reference,out,layout=mode!='base' and name=='layout')
    for mode in ('base',name):
        for w in ('first','second'):h.cross(RAW/f'cpu-{name}-{mode}-a-{w}',RAW/f'cpu-{name}-{mode}-b-{w}')
elif action=='audit':
    productcheck(name)
    for w in ('first','second'):
        out=h.invoke(f'{name}-{w}','runtime',['--input',str(h.REPO/f'artifacts/physics-rice-aligned50-cloud-20261015/seeds-aligned/{w}.rice.bin'),'--profile','false'])
        h.cross(RAW/f'early-early-a-{w}',out)
elif action=='compat':
    productcheck(name)
    for hz in (50,64):
        for w in ('first','second'):
            out=h.invoke(f'{name}-compat{hz}-{w}','runtime',['--input',str(h.REPO/f'artifacts/physics-rice-fixed50-cloud-20261015/seeds-{hz}/{w}.rice.bin'),'--profile','false'])
            cross(h.REPO/f'artifacts/physics-rice-fixed50-cloud-20261015/hz{hz}-a-{w}',out,layout='layout' in name)
else:raise ValueError(action)
