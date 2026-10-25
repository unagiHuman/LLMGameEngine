from pathlib import Path
import hashlib,json,shutil,subprocess
REPO=Path('/workspace/LLMGameEngine');ROOT=Path('/workspace/.cache/llmge-rice-next-20261015');RAW=REPO/'artifacts/physics-rice-next-cloud-20261015';PROTO=REPO/'prototypes/physics-rice-next'
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
base=ROOT/'reconstruct-baseline/source';base.mkdir(parents=True,exist_ok=False);normal=json.loads((RAW/'normal-source-manifest.json').read_text())
for f,h in (normal['files']|normal['configs']).items():
 p=ROOT/'baseline/source'/f;assert sha(p)==h;q=base/f;q.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(p,q)
def apply(folder,patch):
 with patch.open('rb') as f:p=subprocess.run(['patch','-p1','--batch','--forward'],cwd=folder,stdin=f,stdout=subprocess.PIPE,stderr=subprocess.STDOUT)
 assert p.returncode==0,(str(patch),p.stdout.decode())
def verify(name,source):
 m=json.loads((RAW/(name+'-source-manifest.json')).read_text())
 for f,h in (m['files']|m['configs']).items():assert sha(source/f)==h,(name,f)
 assert len(list(source.rglob('*.cs')))==len(m['files']);return {'CSharp':len(m['files']),'configs':len(m['configs']),'fullByteExact':True}
for p in [REPO/'prototypes/physics-rice-contact-block-candidates/runtime-probe.patch',REPO/'prototypes/physics-rice-hotspots/runtime-observer.patch',REPO/'prototypes/physics-rice-priority/runtime-compare.patch']:apply(base,p)
out={'baseline':verify('baseline',base)}
for name,parent,patch in [('round','baseline','round.patch'),('morton','baseline','morton.patch'),('morton-fixture-v2','morton','morton-fixture-v2.patch'),('support','baseline','support.patch'),('support-fixture-v2','support','support-fixture-v2.patch'),('support-audit','support','support-audit-symbol.patch'),('support-audit-fixture-v2','support-audit','support-audit-fixture-v2.patch'),('combined','support-fixture-v2','combined.patch')]:
 source=ROOT/f'reconstruct-{name}/source';shutil.copytree(ROOT/f'reconstruct-{parent}/source',source);apply(source,PROTO/patch);out[name]=verify(name,source)
(RAW/'patch-reconstruction.json').write_text(json.dumps(out,indent=2)+'\n');print(out)
