from pathlib import Path
import datetime, hashlib, json, os, shutil, subprocess, sys
REPO=Path(__file__).resolve().parents[2]
ROOT=Path(os.environ.get('RICE_FIXED50_ROOT','/workspace/.cache/llmge-rice-fixed50-20261015'))
RAW=Path(os.environ.get('RICE_FIXED50_RAW',str(REPO/'artifacts/physics-rice-fixed50-cloud-20261015')))
SDK=os.environ.get('RICE_FIXED50_SDK','/workspace/.tools/dotnet-10.0.401/dotnet')
RENDER=Path(os.environ.get('RICE_FIXED50_RENDER','/workspace/.cloud-setup/LLMGameEngine/build/bin/Engine.Rendering.ForwardProbe/release'))
action,name=sys.argv[1:3];stage=ROOT/name;source=stage/'source'
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
if action=='freeze':
 assert not stage.exists();RAW.mkdir(parents=True,exist_ok=True)
 for relative in ['src/Engine.Core','src/Engine.Physics','src/Engine.Physics.RiceProbe','src/Engine.Physics.RiceLab','tests/Engine.Physics.RiceFixedStep.Probe']:
  for p in (REPO/relative).rglob('*'):
   if p.is_file() and p.suffix in ('.cs','.csproj') and not set(p.relative_to(REPO/relative).parts)&{'obj','bin'}:
    q=source/p.relative_to(REPO);q.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(p,q)
 for relative in ['global.json','Directory.Build.props','NuGet.Config','src/Engine.Development/DevelopmentFixedStepLoop.cs','src/Engine.Physics.Lab/NativeLab.cs','src/Engine.Physics.Lab/PngCapture.cs']:
  p=REPO/relative;q=source/relative;q.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(p,q)
 manifest={'sourceRoot':str(source),'utc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'files':{str(p.relative_to(source)):sha(p) for p in sorted(source.rglob('*')) if p.is_file()}}
 (RAW/(name+'-source-manifest.json')).write_text(json.dumps(manifest,indent=2)+'\n');print('Frozen',name,len(manifest['files']));sys.exit(0)
assert action=='build'
m=json.loads((RAW/(name+'-source-manifest.json')).read_text())
def check():
 for f,h in m['files'].items():assert sha(source/f)==h,f
check();target=sys.argv[3];projects={'runtime':'tests/Engine.Physics.RiceFixedStep.Probe/Engine.Physics.RiceFixedStep.Probe.csproj','focused':'src/Engine.Physics.RiceProbe/Engine.Physics.RiceProbe.csproj','lab':'src/Engine.Physics.RiceLab/Engine.Physics.RiceLab.csproj'}
assert target in projects
product=stage/('product-'+target);assert not product.exists()
opts=['-m:1','-nr:false','-p:UseSharedCompilation=false','-p:PublishAot=false','-p:NuGetAudit=false','-p:RestorePackagesWithLockFile=false','-p:RestoreLockedMode=false','-p:NuGetLockFilePath='+str(stage/'unused.lock.json'),'-p:RiceRenderingProduct='+str(RENDER)]
commands=[[SDK,'restore',projects[target],'-r','linux-x64','--source','/workspace/.cache/nuget/packages','--artifacts-path',str(stage/'build'),*opts],[SDK,'build',projects[target],'-c','Release','-r','linux-x64','--no-restore','--artifacts-path',str(stage/'build'),'-o',str(product),*opts]]
(RAW/(name+'-'+target+'-commands.json')).write_text(json.dumps({'cwd':str(source),'commands':commands,'scope':'Managed Linux CPU only; cached restore, builds/runs serial; external Rendering products reused only to compile Lab; no GPU/Windows claim.'},indent=2)+'\n')
env=dict(os.environ,DOTNET_ROOT=str(Path(SDK).parent),DOTNET_CLI_HOME='/workspace/.cache/dotnet-cli',NUGET_PACKAGES='/workspace/.cache/nuget/packages')
for cmd in commands:
 with (RAW/(name+'-'+target+'-'+cmd[1]+'.log')).open('w') as f:subprocess.run(cmd,cwd=source,env=env,stdout=f,stderr=subprocess.STDOUT,check=True)
check();(RAW/(name+'-'+target+'-product-manifest.json')).write_text(json.dumps({'productRoot':str(product),'files':{str(p.relative_to(product)):sha(p) for p in sorted(product.rglob('*')) if p.is_file()}},indent=2)+'\n');print('Built',name,target)
