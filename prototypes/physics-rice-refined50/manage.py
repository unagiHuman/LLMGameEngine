from pathlib import Path
import datetime,hashlib,json,os,shutil,subprocess,sys
REPO=Path(__file__).resolve().parents[2];HERE=Path(__file__).resolve().parent
ROOT=Path(os.environ.get('RICE_REFINED50_ROOT','/workspace/.cache/llmge-rice-refined50-20261015'))
RAW=Path(os.environ.get('RICE_REFINED50_RAW',str(REPO/'artifacts/physics-rice-refined50-cloud-20261015')))
OLD=Path('/workspace/.cache/llmge-rice-aligned50-20261015/candidate/product-runtime')
action,name=sys.argv[1:3];stage=ROOT/name;source=stage/'source';RAW.mkdir(parents=True,exist_ok=True)
env=dict(os.environ,RICE_FIXED50_ROOT=str(ROOT),RICE_FIXED50_RAW=str(RAW))
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def run(cmd):subprocess.run(cmd,cwd=REPO,env=env,check=True)
def manifest():
    (RAW/(name+'-source-manifest.json')).write_text(json.dumps(dict(sourceRoot=str(source),utc=datetime.datetime.now(datetime.timezone.utc).isoformat(),files={str(p.relative_to(source)):sha(p) for p in sorted(source.rglob('*')) if p.is_file()}),indent=2)+'\n')
if action=='prepare':
    assert not stage.exists()
    if name=='api':
        run([sys.executable,str(REPO/'prototypes/physics-rice-fixed50/build.py'),'freeze','api'])
        # The committed tree includes the selected gain100 numerics. Restore
        # the API-only parent in this private copy before creating branches.
        if 'private bool ProjectRefinedPair(' in (source/'src/Engine.Physics/Grains/RiceGrainProjection.cs').read_text():
            for patch in ['gain100.patch','checks-toss.patch']:
                path=HERE/'patches'/patch
                subprocess.run(['git','apply','--reverse','--check',str(path)],cwd=source,check=True)
                subprocess.run(['git','apply','--reverse',str(path)],cwd=source,check=True)
        p=source/'tests/Engine.Physics.RiceFixedStep.Probe/Program.cs';old=p.read_text();t=old
        t=t.replace('"mode" or "fixed-hz"','"mode" or "fixed-hz" or "adaptive-profile"')
        t=t.replace('CreateSeeds(output, int.Parse(argsMap.GetValueOrDefault("fixed-hz", "50")))','CreateSeeds(output, int.Parse(argsMap.GetValueOrDefault("fixed-hz", "50")), argsMap.GetValueOrDefault("adaptive-profile", "compatible"))')
        t=t.replace('static int CreateSeeds(string output, int hz)','static int CreateSeeds(string output, int hz, string adaptiveProfile)')
        t=t.replace('new RiceGrainWorld(1000, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, hz);','''new RiceGrainWorld(1000, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, hz,
        hz == 50 ? RiceBowlMotionProfile.TickAligned50 : RiceBowlMotionProfile.Continuous,
        adaptiveProfile switch { "compatible" => RiceAdaptiveSolverProfile.Compatible, "refined" => RiceAdaptiveSolverProfile.Refined,
            _ => throw new ArgumentException("RICE_ADAPTIVE_PROFILE_OPTION") });''')
        assert t!=old and 'string adaptiveProfile' in t and 'or "adaptive-profile"' in t
        p.write_text(t)
        import difflib
        (RAW/'consumer.patch').write_text(''.join(difflib.unified_diff(old.splitlines(True),t.splitlines(True),fromfile='a/tests/Engine.Physics.RiceFixedStep.Probe/Program.cs',tofile='b/tests/Engine.Physics.RiceFixedStep.Probe/Program.cs')))
        manifest()
    else:
        parent=sys.argv[3];mode=sys.argv[4] if len(sys.argv)>4 else name
        shutil.copytree(ROOT/parent/'source',source)
        if mode=='trace':
            run([sys.executable,str(HERE/'guard_trace.py'),str(source),'--patch',str(RAW/(name+'.patch')),'--manifest',str(RAW/(name+'-trace-schema.json'))])
        elif mode=='guard-proof':
            run([sys.executable,str(HERE/'guard_proof.py'),str(source),'--patch',str(RAW/(name+'.patch')),'--manifest',str(RAW/(name+'-proof-contract.json')),'--fixtures','--fixture-patch',str(RAW/(name+'-fixtures.patch'))])
        else:
            run([sys.executable,str(HERE/'numerics.py'),str(source),mode,'--patch',str(RAW/(name+'.patch'))])
        manifest()
elif action=='build':
    target=sys.argv[3];run([sys.executable,str(REPO/'prototypes/physics-rice-fixed50/build.py'),'build',name,target])
    product=stage/('product-'+target);pm=RAW/(name+'-'+target+'-product-manifest.json');shutil.copy2(pm,RAW/(name+'-'+target+'-as-built-product-manifest.json'))
    if target=='runtime':
        common=ROOT/'checks/product-runtime' if name!='checks' else product
        for f in common.iterdir():
            if name!='checks' and f.is_file() and f.name not in ('Engine.Physics.dll','Engine.Physics.pdb'):shutil.copy2(f,product/f.name)
        for f in ['Engine.Core.dll','Engine.Core.pdb']:shutil.copy2(OLD/f,product/f)
    if target=='lab':
        for f in ['Engine.Core.dll','Engine.Core.pdb','Engine.Physics.dll','Engine.Physics.pdb']:shutil.copy2(stage/'product-runtime'/f,product/f)
    pm.write_text(json.dumps(dict(productRoot=str(product),files={str(p.relative_to(product)):sha(p) for p in sorted(product.rglob('*')) if p.is_file()},pinnedCommonConsumer=target=='runtime',pinnedOriginalCore=target=='runtime',pinnedMeasuredNumeric=target=='lab'),indent=2)+'\n')
elif action=='verify':
    consumer=sys.argv[3];product=ROOT/(name+'-verify')/'product-focused';assert not product.exists()
    shutil.copytree(ROOT/consumer/'product-focused',product)
    for f in ['Engine.Core.dll','Engine.Core.pdb','Engine.Physics.dll','Engine.Physics.pdb']:shutil.copy2(ROOT/name/'product-runtime'/f,product/f)
    (RAW/(name+'-verify-focused-product-manifest.json')).write_text(json.dumps(dict(productRoot=str(product),files={str(p.relative_to(product)):sha(p) for p in sorted(product.rglob('*')) if p.is_file()},pinnedMeasuredNumeric=True),indent=2)+'\n')
elif action=='inputs':
    import struct
    inputs=RAW/'targeted-inputs';inputs.mkdir(exist_ok=True)
    records={}
    for window in ['first','second']:
        p=REPO/f'artifacts/physics-rice-aligned50-cloud-20261015/seeds-aligned/{window}.rice.bin';b=p.read_bytes()
        assert b[:8]==b'\x07RICEW11' and struct.unpack_from('<iii',b,28)==(50,1,6)
        assert struct.unpack_from('<i',b,40)[0]==1
        promoted=b'\x07RICEW12'+b[8:36]+struct.pack('<i',1)+b[36:]
        out=inputs/(window+'.rice.bin');assert not out.exists();out.write_bytes(promoted)
        assert promoted[40:]==b[36:]
        records[window]=dict(originalPath=str(p),originalSha256=sha(p),refinedPath=str(out),refinedSha256=sha(out),sameBodyAndWarmPayload=True,scope='Explicit private promotion only, canonical Load/Save validation by runtime before each run.')
    (RAW/'targeted-inputs.json').write_text(json.dumps(records,indent=2)+'\n')
elif action=='alias':
    parent=sys.argv[3];assert not stage.exists()
    sourceManifest=json.loads((RAW/(parent+'-source-manifest.json')).read_text())
    assert all(sha(ROOT/parent/'source'/f)==h for f,h in sourceManifest['files'].items())
    shutil.copytree(ROOT/parent/'source',source);manifest()
    src=ROOT/parent/'product-runtime';product=stage/'product-runtime';shutil.copytree(src,product)
    m=json.loads((RAW/(parent+'-runtime-product-manifest.json')).read_text());assert all(sha(product/f)==h for f,h in m['files'].items())
    m.update(productRoot=str(product),identicalAliasOf=parent);(RAW/(name+'-runtime-product-manifest.json')).write_text(json.dumps(m,indent=2)+'\n')
elif action=='cpu':
    parent=name.removeprefix('cpu-');product=stage/'product-runtime';assert not product.exists()
    shutil.copytree(Path('/workspace/.cache/llmge-rice-aligned50-20261015/cpu-on/product-runtime'),product)
    for f in ['Engine.Core.dll','Engine.Core.pdb','Engine.Physics.dll','Engine.Physics.pdb']:shutil.copy2(ROOT/parent/'product-runtime'/f,product/f)
    (RAW/(name+'-runtime-product-manifest.json')).write_text(json.dumps(dict(productRoot=str(product),files={str(p.relative_to(product)):sha(p) for p in sorted(product.rglob('*')) if p.is_file()},pinnedMeasuredNumeric=parent,scope='Existing unchanged CPU consumer, original Core, actual measured Physics binary; no new build.'),indent=2)+'\n')
else:raise ValueError(action)
