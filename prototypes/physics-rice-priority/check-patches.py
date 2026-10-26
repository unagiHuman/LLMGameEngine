from pathlib import Path
import json,shutil,subprocess,hashlib
REPO=Path('/workspace/LLMGameEngine');ROOT=Path('/workspace/.cache/llmge-rice-priority-20261015');RAW=REPO/'artifacts/physics-rice-priority-cloud-20261015';PROTO=REPO/'prototypes/physics-rice-priority'
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
base=ROOT/'reconstruct-baseline/source';base.mkdir(parents=True,exist_ok=False);normal=json.loads((RAW/'normal-source-manifest.json').read_text())
for f,h in (normal['files']|normal['configs']).items():
 p=ROOT/'baseline/source'/f;assert sha(p)==h;q=base/f;q.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(p,q)
def apply(folder,patch):
 with patch.open('rb') as f:r=subprocess.run(['patch','-p1','--batch','--forward'],cwd=folder,stdin=f,stdout=subprocess.PIPE,stderr=subprocess.STDOUT)
 assert r.returncode==0,(str(patch),r.stdout.decode())
def verify(name,folder):
 m=json.loads((RAW/(name+'-source-manifest.json')).read_text())
 for f,h in (m['files']|m['configs']).items():assert sha(folder/f)==h,(name,f)
 files=list(folder.rglob('*.cs'));assert len(files)==len(m['files']),(name,len(files),len(m['files']));return {'CSharp':len(files),'configs':len(m['configs']),'fullByteExact':True}
for p in [REPO/'prototypes/physics-rice-contact-block-candidates/runtime-probe.patch',REPO/'prototypes/physics-rice-hotspots/runtime-observer.patch',PROTO/'runtime-compare.patch']:apply(base,p)
out={'baseline':verify('baseline',base)}
for name,parent,patch in [('jit','baseline','jit.patch'),('proof','jit','proof.patch'),('norm','jit','norm.patch'),('proof-fixture-v2','proof','proof-fixture-v2.patch')]:
 folder=ROOT/f'reconstruct-{name}/source';shutil.copytree(ROOT/f'reconstruct-{parent}/source',folder);apply(folder,PROTO/patch);out[name]=verify(name,folder)
(RAW/'patch-reconstruction.json').write_text(json.dumps(out,indent=2)+'\n');print(out)
