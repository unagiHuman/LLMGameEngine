from pathlib import Path
import importlib.util,json,os,sys
HERE=Path(__file__).resolve().parent;spec=importlib.util.spec_from_file_location('profile_helpers',HERE.parent/'physics-rice-aligned50-audit/profile.py');h=importlib.util.module_from_spec(spec);spec.loader.exec_module(h)
ROOT=Path(os.environ.get('RICE_PEAK50_ROOT','/workspace/.cache/llmge-rice-peak50-20261015'));h.RAW=Path(os.environ.get('RICE_PEAK50_RAW',str(h.REPO/'artifacts/physics-rice-peak50-cloud-20261015')));RAW=h.RAW
action,name=sys.argv[1:3];h.STAGE=ROOT/name
def check(mode):
    m=json.loads((RAW/(mode+'-runtime-product-manifest.json')).read_text());assert all(h.sha(ROOT/mode/'product-runtime'/f)==s for f,s in m['files'].items())
def invoke(label,mode,w,profile=False):
    check(mode);return h.invoke(label,'runtime',['--input',str(h.REPO/f'artifacts/physics-rice-aligned50-cloud-20261015/seeds-aligned/{w}.rice.bin'),'--profile',str(profile).lower(),'--label',label],product_stage=ROOT/mode)
if action=='observe':
    for w in ['first','second']:
        out=invoke(name+'-'+w,name,w,True)
        h.cross(h.REPO/f'artifacts/physics-rice-aligned50-audit-cloud-20261015/profile-off-a-{w}',out)
elif action=='focused':
    flag=sys.argv[3];assert flag in ['--aligned50-fixtures','--adaptive-fixtures','--projection-fixtures']
    p=RAW/(name+'-focused-product-manifest.json');m=json.loads(p.read_text());assert all(h.sha(ROOT/name/'product-focused'/f)==s for f,s in m['files'].items())
    h.invoke(name+'-'+flag.removeprefix('--'),'focused',['--solver','adaptive','--shape','sphere','--ticks','1',flag])
elif action in ['measure','cpu']:
    prefix='cpu-' if action=='cpu' else ''
    order=[(mode,rep,w) for mode,rep in [('base','a'),(name,'a'),(name,'b'),('base','b')] for w in ['first','second']]
    (RAW/(prefix+name+'-run-order.json')).write_text(json.dumps(dict(order=order,scope='Independent process ABBA, pinned consumer/Core, same input, warm25/reload/measured25, direct Step only. CPU is separate diagnostic.'),indent=2)+'\n')
    for mode,rep,w in order:
        out=invoke(f'{prefix}{name}-{mode}-{rep}-{w}',prefix+mode,w)
        ref=RAW/f'{prefix}{name}-base-a-{w}'
        if out!=ref:h.cross(ref,out)
    for w in ['first','second']:h.cross(RAW/f'{prefix}{name}-{name}-a-{w}',RAW/f'{prefix}{name}-{name}-b-{w}')
else:raise ValueError(action)
