from pathlib import Path
import datetime, hashlib, importlib.util, json, os, shutil, subprocess, sys

REPO=Path(__file__).resolve().parents[2]
PROTO=Path(__file__).resolve().parent
ROOT=Path(os.environ.get('RICE_CANDIDATES50_ROOT','/workspace/.cache/llmge-rice-aligned50-candidates-20261015'))
RAW=Path(os.environ.get('RICE_CANDIDATES50_RAW',str(REPO/'artifacts/physics-rice-aligned50-candidates-cloud-20261015')))
PARENT=Path('/workspace/.cache/llmge-rice-aligned50-20261015/candidate')
REFERENCE=REPO/'artifacts/physics-rice-aligned50-cloud-20261015'
action,name=sys.argv[1:3]; stage=ROOT/name; source=stage/'source'
env=dict(os.environ,RICE_FIXED50_ROOT=str(ROOT),RICE_FIXED50_RAW=str(RAW))
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def manifest():
    m=dict(sourceRoot=str(source),utc=datetime.datetime.now(datetime.timezone.utc).isoformat(),files={str(p.relative_to(source)):sha(p) for p in sorted(source.rglob('*')) if p.is_file()})
    (RAW/(name+'-source-manifest.json')).write_text(json.dumps(m,indent=2)+'\n');return m
def module(name):
    spec=importlib.util.spec_from_file_location(name,PROTO/(name+'.py'));m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m);return m
def run(cmd):subprocess.run(cmd,cwd=REPO,env=env,check=True)
RAW.mkdir(parents=True,exist_ok=True)
if action=='prepare':
    assert not stage.exists()
    if name=='base':
        run([sys.executable,str(REPO/'prototypes/physics-rice-fixed50/build.py'),'freeze','base'])
        m=json.loads((RAW/'base-source-manifest.json').read_text());old=json.loads((REFERENCE/'candidate-source-manifest.json').read_text());assert m['files']==old['files']
        pm=json.loads((REFERENCE/'candidate-runtime-product-manifest.json').read_text());assert all(sha(PARENT/'product-runtime'/p)==h for p,h in pm['files'].items())
        shutil.copytree(PARENT/'product-runtime',stage/'product-runtime');pm['productRoot']=str(stage/'product-runtime');(RAW/'base-runtime-product-manifest.json').write_text(json.dumps(pm,indent=2)+'\n')
    else:
        origin=ROOT/'early/source' if name=='early-audit' else ROOT/'tree/source' if name=='tree-v2' else ROOT/'base/source' if '-focused' not in name else ROOT/name.split('-focused')[0]/'source'
        shutil.copytree(origin,source)
        if name in ('tree','early','layout'):
            run([sys.executable,str(PROTO/'impl.py'),name,str(source),'--patch',str(RAW/(name+'.patch'))])
        elif name in ('cutoff','gap'):
            run([sys.executable,str(PROTO/'arithmetic.py'),str(source),'--mode',name,'--patch',str(RAW/(name+'.patch')),'--manifest',str(RAW/(name+'-transform.json'))])
        elif name=='tree-v2':
            import difflib
            p=source/'src/Engine.Physics/Grains/RiceGrainAdaptiveCoverage.cs';old=p.read_text();t=old
            anchor='''        int index = 0;
        ref readonly var domain = ref adaptiveCoverageDomains[body];
        while (index < adaptiveCoverageTreeCount)''';assert t.count(anchor)==1
            t=t.replace(anchor,'''        // Append only changes pair membership/roster, never the tree.
        int index = 0, treeCount = adaptiveCoverageTreeCount;
        ref readonly var domain = ref adaptiveCoverageDomains[body];
        while (index < treeCount)''')
            p.write_text(t);(RAW/'tree-v2.patch').write_text(''.join(difflib.unified_diff(old.splitlines(True),t.splitlines(True),fromfile='a/src/Engine.Physics/Grains/RiceGrainAdaptiveCoverage.cs',tofile='b/src/Engine.Physics/Grains/RiceGrainAdaptiveCoverage.cs')))
        elif name=='early-audit':
            import difflib
            p=source/'src/Engine.Physics/Grains/RiceGrainAdaptiveCandidates.cs';old=p.read_text();t=old
            anchor='    private void RecheckAdaptivePair(int slot, ref int tests)';assert t.count(anchor)==1
            t=t.replace(anchor,'    private long auditLoadEarlyEligible, auditLoadEarlySafe, auditLoadEarlyHits;\n\n'+anchor)
            anchor='            adaptiveCurrentAllowanceEvaluations = adaptiveCurrentAllowanceReuses = adaptivePairLengthSquareReuses = 0;';assert t.count(anchor)==1
            t=t.replace(anchor,anchor+'\n            auditLoadEarlyEligible = auditLoadEarlySafe = auditLoadEarlyHits = 0;')
            anchor='''        if (!currentContact && axisNear && pair.ContactSlot >= 0
            && AdaptiveWarmPredictionArithmeticSafe(a, b)
            && PersistentPairDriftValid(pair.ContactSlot, delta))
        {
            reusedManifolds++; ActivatePersistent(pair.ContactSlot);
            SetAdaptiveActive(slot, AdaptivePairState.Active); return;
        }''';assert t.count(anchor)==1
            t=t.replace(anchor,'''        if (!currentContact && axisNear && pair.ContactSlot >= 0)
        {
            auditLoadEarlyEligible++;
            if (AdaptiveWarmPredictionArithmeticSafe(a, b))
            {
                auditLoadEarlySafe++;
                if (PersistentPairDriftValid(pair.ContactSlot, delta))
                {
                    auditLoadEarlyHits++;
                    reusedManifolds++; ActivatePersistent(pair.ContactSlot);
                    SetAdaptiveActive(slot, AdaptivePairState.Active); return;
                }
            }
        }''')
            p.write_text(t);(RAW/'early-audit.patch').write_text(''.join(difflib.unified_diff(old.splitlines(True),t.splitlines(True),fromfile='a/src/Engine.Physics/Grains/RiceGrainAdaptiveCandidates.cs',tofile='b/src/Engine.Physics/Grains/RiceGrainAdaptiveCandidates.cs')))
        elif '-focused' in name:
            arith=module('arithmetic');before,after=arith.fixture_transform(source)
            for p,t in after.items():(source/p).write_text(t)
            patch=arith.diff(before,after);(RAW/(name+'-arithmetic-fixtures.patch')).write_text(patch)
            target=source/'src/Engine.Physics.RiceProbe/Program.Aligned50Fixtures.cs'
            t=target.read_text();anchor='    private static int RunAligned50Fixtures(string output)\n    {';assert t.count(anchor)==1
            target.write_text(t.replace(anchor,anchor+'\n        if (RunCandidates50Fixtures(output) != 0) return 1;'))
            shutil.copy2(PROTO/'Program.Candidates50Fixtures.cs',source/'src/Engine.Physics.RiceProbe/Program.Candidates50Fixtures.cs')
            if name.startswith('layout-focused'):
                run([sys.executable,str(PROTO/'layout_fixtures.py'),str(source),'--patch',str(RAW/(name+'-layout-fixtures.patch')),'--manifest',str(RAW/(name+'-layout-fixtures-transform.json'))])
        elif name.startswith('combined'):
            modes=sys.argv[3:];assert modes
            for mode in modes:
                if mode in ('cutoff','gap'):
                    arith=module('arithmetic');before,after=arith.numeric_transform(source,mode)
                else:
                    imp=module('impl');before={str(p.relative_to(source)):p.read_text() for p in (source/'src/Engine.Physics/Grains').glob('*.cs')};after=dict(before);getattr(imp,mode)(after);after={p:t for p,t in after.items() if t!=before[p]}
                for p,t in after.items():(source/p).write_text(t)
        else:raise ValueError(name)
        m=manifest();print('Prepared',name,len(m['files']))
elif action=='build':
    target=sys.argv[3];run([sys.executable,str(REPO/'prototypes/physics-rice-fixed50/build.py'),'build',name,target])
    if target=='runtime':
        product=stage/'product-runtime';p=RAW/(name+'-runtime-product-manifest.json');shutil.copy2(p,RAW/(name+'-runtime-as-built-product-manifest.json'))
        for f in (ROOT/'base/product-runtime').iterdir():
            if f.is_file() and not f.name.startswith('Engine.Physics.'):
                shutil.copy2(f,product/f.name)
            elif f.is_file() and f.name.startswith('Engine.Physics.RiceFixedStep.Probe.'):
                shutil.copy2(f,product/f.name)
        # Same original typed consumer, config and Core across every numerical DLL.
        files={str(f.relative_to(product)):sha(f) for f in sorted(product.rglob('*')) if f.is_file()}
        base=json.loads((RAW/'base-runtime-product-manifest.json').read_text())['files']
        assert all(files[f]==h for f,h in base.items() if f not in ('Engine.Physics.dll','Engine.Physics.pdb'))
        p.write_text(json.dumps(dict(productRoot=str(product),files=files,pinnedOriginalConsumerAndCore=True),indent=2)+'\n')
    elif target=='focused':
        product=stage/'product-focused';p=RAW/(name+'-focused-product-manifest.json');shutil.copy2(p,RAW/(name+'-focused-as-built-product-manifest.json'))
        numeric=ROOT/name.split('-focused')[0]/'product-runtime'
        for f in ('Engine.Core.dll','Engine.Core.pdb','Engine.Physics.dll','Engine.Physics.pdb'):shutil.copy2(numeric/f,product/f)
        p.write_text(json.dumps(dict(productRoot=str(product),files={str(f.relative_to(product)):sha(f) for f in sorted(product.rglob('*')) if f.is_file()},pinnedMeasuredNumericalProduct=str(numeric)),indent=2)+'\n')
elif action=='verify':
    product=ROOT/(name+'-verify')/'product-focused';assert not product.exists()
    consumer=ROOT/'base-focused-v2/product-focused';shutil.copytree(consumer,product)
    numeric=ROOT/name/'product-runtime'
    for f in ('Engine.Core.dll','Engine.Core.pdb','Engine.Physics.dll','Engine.Physics.pdb'):shutil.copy2(numeric/f,product/f)
    assert sha(product/'Engine.Physics.RiceProbe.dll')==sha(consumer/'Engine.Physics.RiceProbe.dll')
    assert sha(product/'Engine.Physics.dll')==sha(numeric/'Engine.Physics.dll')
    (RAW/(name+'-verify-focused-product-manifest.json')).write_text(json.dumps(dict(productRoot=str(product),files={str(f.relative_to(product)):sha(f) for f in sorted(product.rglob('*')) if f.is_file()},consumerSource='base-focused-v2',numericSource=name,scope='Reuse identical compiled reflection-based fixture consumer with exact measured numerical/Core DLL. No new Build and no numeric source recompilation.'),indent=2)+'\n')
elif action=='cpu':
    product=ROOT/('cpu-'+name)/'product-runtime';assert not product.exists()
    consumer=Path('/workspace/.cache/llmge-rice-aligned50-20261015/cpu-on/product-runtime');shutil.copytree(consumer,product)
    numeric=ROOT/name/'product-runtime'
    for f in ('Engine.Core.dll','Engine.Core.pdb','Engine.Physics.dll','Engine.Physics.pdb'):shutil.copy2(numeric/f,product/f)
    (RAW/('cpu-'+name+'-runtime-product-manifest.json')).write_text(json.dumps(dict(productRoot=str(product),files={str(f.relative_to(product)):sha(f) for f in sorted(product.rglob('*')) if f.is_file()},consumerSource='unchanged aligned50 cpu-on consumer binary',numericSource=name,scope='Separate Linux thread CPU diagnostic; actual measured numerical/Core DLLs reused without recompilation.'),indent=2)+'\n')
else:raise ValueError(action)
