from pathlib import Path
import datetime,hashlib,json,os,shutil,subprocess,sys
REPO=Path(__file__).resolve().parents[2];PROTO=Path(__file__).resolve().parent
ROOT=Path(os.environ.get('RICE_PEAK50_ROOT','/workspace/.cache/llmge-rice-peak50-20261015'))
RAW=Path(os.environ.get('RICE_PEAK50_RAW',str(REPO/'artifacts/physics-rice-peak50-cloud-20261015')))
PARENT=Path('/workspace/.cache/llmge-rice-aligned50-20261015/candidate/product-runtime')
action,name=sys.argv[1:3];stage=ROOT/name;source=stage/'source';RAW.mkdir(parents=True,exist_ok=True)
env=dict(os.environ,RICE_FIXED50_ROOT=str(ROOT),RICE_FIXED50_RAW=str(RAW))
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def run(cmd):subprocess.run(cmd,cwd=REPO,env=env,check=True)
def manifest():
    (RAW/(name+'-source-manifest.json')).write_text(json.dumps(dict(sourceRoot=str(source),utc=datetime.datetime.now(datetime.timezone.utc).isoformat(),files={str(p.relative_to(source)):sha(p) for p in sorted(source.rglob('*')) if p.is_file()}),indent=2)+'\n')
def productmanifest(product,**kwargs):
    (RAW/(name+'-runtime-product-manifest.json')).write_text(json.dumps(dict(productRoot=str(product),files={str(p.relative_to(product)):sha(p) for p in sorted(product.rglob('*')) if p.is_file()},**kwargs),indent=2)+'\n')
if action=='prepare':
    assert not stage.exists()
    if name=='base':
        run([sys.executable,str(REPO/'prototypes/physics-rice-fixed50/build.py'),'freeze','base'])
        m=json.loads((RAW/'base-source-manifest.json').read_text())['files'];previous=json.loads((REPO/'artifacts/physics-rice-aligned50-cloud-20261015/candidate-source-manifest.json').read_text())['files'];assert m==previous
        pm=json.loads((REPO/'artifacts/physics-rice-aligned50-cloud-20261015/candidate-runtime-product-manifest.json').read_text())['files'];assert all(sha(PARENT/f)==h for f,h in pm.items())
        shutil.copytree(PARENT,stage/'product-runtime');productmanifest(stage/'product-runtime',scope='Unchanged original measured baseline binary')
    elif name=='focused':
        import importlib.util
        shutil.copytree(ROOT/'base/source',source)
        spec=importlib.util.spec_from_file_location('retry_impl',PROTO/'retry.py');m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)
        before,after=m.focused(source)
        for f,t in after.items():(source/f).write_text(t)
        (RAW/'retry-fixtures.patch').write_text(m.diff(before,after));manifest()
    else:
        origin=name.removesuffix('-observe') if name.endswith('-observe') else 'base'
        shutil.copytree(ROOT/origin/'source',source)
        mode='observe' if name.endswith('observe') else name
        run([sys.executable,str(PROTO/(mode+'.py')),str(source),'--patch',str(RAW/(name+'.patch'))]);manifest()
elif action=='build':
    target=sys.argv[3];run([sys.executable,str(REPO/'prototypes/physics-rice-fixed50/build.py'),'build',name,target])
    if target=='runtime':
        product=stage/'product-runtime';shutil.copy2(RAW/(name+'-runtime-product-manifest.json'),RAW/(name+'-runtime-as-built-product-manifest.json'))
        for p in (ROOT/'base/product-runtime').iterdir():
            if p.is_file() and p.name not in ('Engine.Physics.dll','Engine.Physics.pdb'):shutil.copy2(p,product/p.name)
        base=json.loads((RAW/'base-runtime-product-manifest.json').read_text())['files'];assert all(sha(product/f)==h for f,h in base.items() if f not in ('Engine.Physics.dll','Engine.Physics.pdb'))
        productmanifest(product,pinnedOriginalConsumerAndCore=True)
    elif target=='focused':
        product=stage/'product-focused';shutil.copy2(RAW/(name+'-focused-product-manifest.json'),RAW/(name+'-focused-as-built-product-manifest.json'))
        for f in ['Engine.Core.dll','Engine.Core.pdb','Engine.Physics.dll','Engine.Physics.pdb']:shutil.copy2(ROOT/'base/product-runtime'/f,product/f)
        (RAW/(name+'-focused-product-manifest.json')).write_text(json.dumps(dict(productRoot=str(product),files={str(p.relative_to(product)):sha(p) for p in sorted(product.rglob('*')) if p.is_file()},pinnedMeasuredNumeric=True),indent=2)+'\n')
elif action=='verify':
    product=ROOT/(name+'-verify')/'product-focused';assert not product.exists()
    shutil.copytree(ROOT/'focused/product-focused',product)
    for f in ['Engine.Core.dll','Engine.Core.pdb','Engine.Physics.dll','Engine.Physics.pdb']:shutil.copy2(ROOT/name/'product-runtime'/f,product/f)
    (RAW/(name+'-verify-focused-product-manifest.json')).write_text(json.dumps(dict(productRoot=str(product),files={str(p.relative_to(product)):sha(p) for p in sorted(product.rglob('*')) if p.is_file()},pinnedMeasuredNumeric=True),indent=2)+'\n')
elif action=='cpu':
    product=stage/'product-runtime';assert not product.exists()
    numeric=ROOT/name.removeprefix('cpu-')/'product-runtime';consumer=Path('/workspace/.cache/llmge-rice-aligned50-20261015/cpu-on/product-runtime')
    shutil.copytree(consumer,product)
    for f in ['Engine.Core.dll','Engine.Core.pdb','Engine.Physics.dll','Engine.Physics.pdb']:shutil.copy2(numeric/f,product/f)
    productmanifest(product,pinnedMeasuredNumeric=True,consumer='Existing aligned50 CPU binary')
else:raise ValueError(action)
