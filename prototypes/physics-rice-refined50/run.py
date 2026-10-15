from pathlib import Path
import importlib.util,json,os,sys
HERE=Path(__file__).resolve().parent;spec=importlib.util.spec_from_file_location('profile_helpers',HERE.parent/'physics-rice-aligned50-audit/profile.py');h=importlib.util.module_from_spec(spec);spec.loader.exec_module(h)
ROOT=Path(os.environ.get('RICE_REFINED50_ROOT','/workspace/.cache/llmge-rice-refined50-20261015'));h.RAW=Path(os.environ.get('RICE_REFINED50_RAW',str(h.REPO/'artifacts/physics-rice-refined50-cloud-20261015')));RAW=h.RAW
action,name=sys.argv[1:3];h.STAGE=ROOT/name
def invoke(label,mode,args,target='runtime',expect=0):
    pm=json.loads((RAW/(mode+'-'+target+'-product-manifest.json')).read_text());assert all(h.sha(ROOT/mode/('product-'+target)/f)==s for f,s in pm['files'].items())
    try:out=h.invoke(label,target,args,product_stage=ROOT/mode,expect=expect)
    finally:
        if '--input' in args:
            p=Path(args[args.index('--input')+1]);b=p.read_bytes();meta=RAW/(label+'-command.json');m=json.loads(meta.read_text())
            if b[:8]==b'\x07RICEW12':m.update(inputFixedHz=50,inputMotionProfile='TickAligned50',inputAdaptiveProfile='Refined')
            else:m['inputAdaptiveProfile']='Compatible'
            meta.write_text(json.dumps(m,indent=2)+'\n')
    return out
def inputpath(mode,w):
    return h.REPO/f'artifacts/physics-rice-aligned50-cloud-20261015/seeds-aligned/{w}.rice.bin' if mode=='compatible' else RAW/'targeted-inputs'/(w+'.rice.bin')
if action in ['measure','cpu']:
    parent=sys.argv[3];baseProduct=name if parent=='compatible' else parent
    prefix='cpu-' if action=='cpu' else '';labelName=prefix+name
    order=[(variant,rep,w) for variant,rep in [('base','a'),('candidate','a'),('candidate','b'),('base','b')] for w in ['first','second']]
    (RAW/(labelName+'-run-order.json')).write_text(json.dumps(dict(parent=parent,order=order,scope='Same physical initial body/warm, independent ABBA, common typed consumer/Core, trajectories may differ across algorithm. CPU separate diagnostic, never pooled. No cross-version equality requirement.'),indent=2)+'\n')
    for variant,rep,w in order:
        product=prefix+(baseProduct if variant=='base' else name);policy=parent if variant=='base' else name
        label=f'{labelName}-{variant}-{rep}-{w}'
        out=invoke(label,product,['--input',str(inputpath(policy,w)),'--profile','false','--label',label])
        if variant=='base' and parent=='compatible':h.cross(h.REPO/f'artifacts/physics-rice-aligned50-audit-cloud-20261015/profile-off-a-{w}',out)
    for variant in ['base','candidate']:
        for w in ['first','second']:h.cross(RAW/f'{labelName}-{variant}-a-{w}',RAW/f'{labelName}-{variant}-b-{w}')
    for w in ['first','second']:
        a,b=RAW/f'{labelName}-base-a-{w}',RAW/f'{labelName}-candidate-a-{w}'
        normalize=lambda x:x[:7]+b'1'+x[8:36]+x[40:] if x[:8]==b'\x07RICEW12' else x
        # Normalize only the W12 format/profile word, preserving all physical bytes.
        records={}
        ra,rb=json.loads((a/'report.json').read_text()),json.loads((b/'report.json').read_text())
        for phase,key in [('warm','Warm'),('measured','Measured')]:
            sa,sb=h.saves(a,phase,25),h.saves(b,phase,25)
            records[phase]=dict(physicalStateChangedTicks=[i for i,(u,v) in enumerate(zip(sa,sb)) if normalize(u)!=normalize(v)],publicWorkChangedTicks={g:[i for i,(u,v) in enumerate(zip(ra[key],rb[key])) if u[g]!=v[g]] for g in h.GROUPS})
        (RAW/f'{labelName}-algorithm-delta-{w}.json').write_text(json.dumps(dict(base=str(a),candidate=str(b),scope='Expected numerical trajectory difference; only W12 header/profile word normalized.',phases=records),indent=2)+'\n')
elif action in ['fresh','fresh-compatible']:
    policy='compatible' if action=='fresh-compatible' else 'refined'
    suffix='-compatible' if policy=='compatible' else ''
    invoke(name+'-fresh'+suffix,name,['--mode','seeds','--fixed-hz','50','--adaptive-profile',policy,'--profile','false'])
elif action=='own-seeds':
    for w in ['first','second']:
        label=f'{name}-own-seeds-{w}'
        invoke(label,name,['--input',str(RAW/(name+'-fresh')/(w+'.rice.bin')),'--profile','false','--label',label])
elif action=='focused':
    flag=sys.argv[3];invoke(name+'-'+flag.removeprefix('--'),name,['--solver','adaptive','--shape','sphere','--ticks','1',flag],target='focused')
elif action=='probe-smoke':
    parent=name.removesuffix('-verify');seed=RAW/(parent+'-fresh')/'first.rice.bin'
    for label,args,expect in [
        (parent+'-probe-refined-check',['--adaptive-profile','refined','--ticks','4'],0),
        (parent+'-probe-load-check',['--load',str(seed),'--ticks','1'],0),
        # Linux CoreCLR terminates an uncaught CLI ArgumentException by SIGABRT.
        (parent+'-probe-load-mismatch',['--load',str(seed),'--adaptive-profile','compatible','--ticks','1'],-6)]:
        invoke(label,name,['--solver','adaptive','--shape','sphere','--grains','1000',*args],target='focused',expect=expect)
elif action=='lab-smoke':
    for label,args in [(name+'-lab-refined-check',['--adaptive-profile','refined','--check-ticks','4']),
        (name+'-lab-load-check',['--load',str(RAW/(name+'-fresh')/'first.rice.bin'),'--check-ticks','1'])]:
        invoke(label,name,['--solver','adaptive','--shape','sphere',*args],target='lab')
elif action=='trace':
    parent=sys.argv[3]
    for policy in ['compatible','refined']:
        for w in ['first','second']:
            label=f'{name}-{policy}-{w}';out=invoke(label,name,['--input',str(inputpath(policy,w)),'--profile','false','--label',label])
            reference=h.REPO/f'artifacts/physics-rice-aligned50-audit-cloud-20261015/profile-off-a-{w}' if policy=='compatible' else RAW/f'{parent}-candidate-a-{w}'
            h.cross(reference,out)
else:raise ValueError(action)
