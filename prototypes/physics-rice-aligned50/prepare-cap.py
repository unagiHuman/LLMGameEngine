from pathlib import Path
import datetime,difflib,hashlib,json,os,shutil,sys
REPO=Path(__file__).resolve().parents[2];ROOT=Path(os.environ.get('RICE_ALIGNED50_ROOT','/workspace/.cache/llmge-rice-aligned50-20261015'));RAW=Path(os.environ.get('RICE_ALIGNED50_RAW',str(REPO/'artifacts/physics-rice-aligned50-cloud-20261015')))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest()
action=sys.argv[1]
if action=='freeze':
 stage=ROOT/'cap';source=stage/'source';assert not stage.exists();parent=json.loads((RAW/'candidate-source-manifest.json').read_text())
 for f,h in parent['files'].items():
  p=ROOT/'candidate/source'/f;assert sha(p)==h;q=source/f;q.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(p,q)
 f='src/Engine.Physics/Grains/RiceGrainFixedTime.cs';p=source/f;s=p.read_text();needle='    private int SuggestedFixed50CcdWidth(int clock, long start, int limit)\n    {\n';assert s.count(needle)==1;new=s.replace(needle,needle+'        if (BowlMotionProfile == RiceBowlMotionProfile.TickAligned50 && FixedTossActive(Tick * S + clock, start))\n            limit = Math.Min(limit, (int)S / 2);\n');p.write_text(new)
 (REPO/'prototypes/physics-rice-aligned50/cap.patch').write_text(''.join(difflib.unified_diff(s.splitlines(True),new.splitlines(True),fromfile='a/'+f,tofile='b/'+f)))
 m={'sourceRoot':str(source),'utc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'parentSourceManifest':'candidate-source-manifest.json','scope':'Same aligned author, cap attempted intervals to half a Tick only during active Toss; old profiles and non-Toss unchanged. Separate numerical trajectory.','files':{f:sha(source/f) for f in parent['files']}};(RAW/'cap-source-manifest.json').write_text(json.dumps(m,indent=2)+'\n');print('Frozen cap',len(m['files']))
elif action=='products':
 for target in ('focused','lab'):
  product=ROOT/'cap'/('product-'+target);shutil.copytree(ROOT/'candidate'/('product-'+target),product)
  for n in ('Engine.Core.dll','Engine.Physics.dll'):shutil.copy2(ROOT/'cap/product-runtime'/n,product/n)
  (RAW/('cap-'+target+'-product-manifest.json')).write_text(json.dumps({'productRoot':str(product),'consumerSourceReusedFrom':'candidate-source-manifest.json','scope':'Reuse unchanged compiled consumer with newly built cap numerical DLLs; public API unchanged.','files':{str(p.relative_to(product)):sha(p) for p in sorted(product.rglob('*')) if p.is_file()}},indent=2)+'\n')
 print('Reused unchanged focused and Lab consumers with cap numeric DLLs')
else:raise ValueError(action)
