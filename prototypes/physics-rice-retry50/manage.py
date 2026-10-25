"""Frozen private sources/products. All build/engine work is serial."""
from pathlib import Path
import datetime,hashlib,json,os,shutil,subprocess,sys
HERE=Path(__file__).resolve().parent;REPO=HERE.parents[1]
ROOT=Path(os.environ.get('RICE_RETRY50_ROOT','/workspace/.cache/llmge-rice-retry50-20261015'))
RAW=Path(os.environ.get('RICE_RETRY50_RAW',str(REPO/'artifacts/physics-rice-retry50-cloud-20261015')))
PRIOR=Path('/workspace/.cache/llmge-rice-refined50-20261015')
PRIOR_RAW=REPO/'artifacts/physics-rice-refined50-cloud-20261015'
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def manifest(name):
    source=ROOT/name/'source'
    (RAW/(name+'-source-manifest.json')).write_text(json.dumps(dict(sourceRoot=str(source),utc=datetime.datetime.now(datetime.timezone.utc).isoformat(),files={str(p.relative_to(source)):sha(p) for p in sorted(source.rglob('*')) if p.is_file()}),indent=2)+'\n')
def product_manifest(name,target,**extra):
    product=ROOT/name/('product-'+target)
    (RAW/(name+'-'+target+'-product-manifest.json')).write_text(json.dumps(dict(productRoot=str(product),files={str(p.relative_to(product)):sha(p) for p in sorted(product.rglob('*')) if p.is_file()},**extra),indent=2)+'\n')
action,name=sys.argv[1:3];stage=ROOT/name;source=stage/'source';RAW.mkdir(parents=True,exist_ok=True)
if action=='init':
    assert name=='base' and not stage.exists()
    m=json.loads((PRIOR_RAW/'gain100-source-manifest.json').read_text())
    assert all(sha(PRIOR/'gain100/source'/f)==h for f,h in m['files'].items())
    for f,h in m['files'].items():
        if f!='tests/Engine.Physics.RiceFixedStep.Probe/Program.cs':assert sha(REPO/f)==h,f
    shutil.copytree(PRIOR/'gain100/source',source);manifest(name)
    shutil.copytree(PRIOR/'gain100/product-runtime',stage/'product-runtime')
    pm=json.loads((PRIOR_RAW/'gain100-runtime-product-manifest.json').read_text())
    assert all(sha(stage/'product-runtime'/f)==h for f,h in pm['files'].items())
    product_manifest(name,'runtime',exactPublishedRefined=True)
    shutil.copytree(PRIOR_RAW/'targeted-inputs',RAW/'targeted-inputs')
    (RAW/'input-manifest.json').write_text(json.dumps({w:dict(path=str(RAW/'targeted-inputs'/(w+'.rice.bin')),sha256=sha(RAW/'targeted-inputs'/(w+'.rice.bin'))) for w in ['first','second']},indent=2)+'\n')
elif action=='prepare':
    assert not stage.exists();parent=sys.argv[3];mode=sys.argv[4] if len(sys.argv)>4 else name
    shutil.copytree(ROOT/parent/'source',source)
    subprocess.run([sys.executable,str(HERE/(mode+'.py')),str(source),'--patch',str(RAW/(name+'.patch')),'--manifest',str(RAW/(name+'-transform.json')),'--fixtures'],cwd=REPO,check=True)
    manifest(name)
elif action=='build':
    target=sys.argv[3];env=dict(os.environ,RICE_FIXED50_ROOT=str(ROOT),RICE_FIXED50_RAW=str(RAW))
    subprocess.run([sys.executable,str(REPO/'prototypes/physics-rice-fixed50/build.py'),'build',name,target],cwd=REPO,env=env,check=True)
    pm=RAW/(name+'-'+target+'-product-manifest.json');shutil.copy2(pm,RAW/(name+'-'+target+'-as-built-product-manifest.json'))
    product=stage/('product-'+target)
    if target=='runtime':
        for f in (ROOT/'base/product-runtime').iterdir():
            if f.is_file() and f.name not in ['Engine.Physics.dll','Engine.Physics.pdb']:shutil.copy2(f,product/f.name)
    elif target=='focused':
        for f in ['Engine.Core.dll','Engine.Core.pdb','Engine.Physics.dll','Engine.Physics.pdb']:shutil.copy2(stage/'product-runtime'/f,product/f)
    product_manifest(name,target,pinnedCommonConsumer=target=='runtime',pinnedMeasuredNumeric=target=='focused')
elif action=='cpu':
    product=stage/'product-runtime';assert not stage.exists()
    shutil.copytree(Path('/workspace/.cache/llmge-rice-aligned50-20261015/cpu-on/product-runtime'),product)
    for f in ['Engine.Core.dll','Engine.Core.pdb','Engine.Physics.dll','Engine.Physics.pdb']:shutil.copy2(ROOT/name.removeprefix('cpu-')/'product-runtime'/f,product/f)
    product_manifest(name,'runtime',scope='Separate old CPU consumer with actual numeric DLL. Not primary wall timing.')
else:raise ValueError(action)
