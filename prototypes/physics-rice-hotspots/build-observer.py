from pathlib import Path
import sys,json,os,hashlib,subprocess
root=Path('/workspace/.cache/llmge-rice-hotspots-20261015');raw=Path('/workspace/LLMGameEngine/artifacts/physics-rice-hotspots-cloud-20261015');sdk='/workspace/.tools/dotnet-10.0.401/dotnet';name=sys.argv[1];r=root/name;project=next(r.glob('*.csproj'));assert not (r/'product').exists()
commands=[[sdk,'restore',str(project),'-r','linux-x64','--source','/workspace/.cache/nuget/packages','--artifacts-path',str(root/(name+'-build')),'-p:NuGetAudit=false'],[sdk,'build',str(project),'-c','Release','-r','linux-x64','--no-restore','--artifacts-path',str(root/(name+'-build')),'-o',str(r/'product'),'-m:1','-nr:false','-p:UseSharedCompilation=false','-p:NuGetAudit=false']]
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
(raw/(name+'-build-commands.json')).write_text(json.dumps({'commands':commands,'source':{p.name:sha(p) for p in r.iterdir() if p.is_file()},'scope':'Offline managed observer, exact numerical DLL references; no physics recompilation.'},indent=2)+'\n')
env=dict(os.environ,DOTNET_ROOT=str(Path(sdk).parent),DOTNET_CLI_HOME='/workspace/.cache/dotnet-cli',NUGET_PACKAGES='/workspace/.cache/nuget/packages')
for cmd in commands:
 with (raw/(name+'-'+cmd[1]+'.log')).open('w') as log:subprocess.run(cmd,cwd=r,env=env,stdout=log,stderr=subprocess.STDOUT,check=True)
 print(name,cmd[1],'passed',flush=True)
if (r/'product/Engine.Physics.dll').exists():
 for f in ['Engine.Physics.dll','Engine.Core.dll']:assert sha(r/'product'/f)==sha(root/'current/product'/f)
(raw/(name+'-product-manifest.json')).write_text(json.dumps({p.name:sha(p) for p in (r/'product').iterdir() if p.is_file()},indent=2)+'\n')
