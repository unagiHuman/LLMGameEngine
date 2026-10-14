from pathlib import Path
import datetime, hashlib, json, os, subprocess, sys

ROOT=Path(os.environ.get('RICE_LOAD_AUDIT_ROOT','/workspace/.cache/llmge-rice-load-audit-20261015'))
RAW=Path(os.environ.get('RICE_LOAD_AUDIT_RAW','/workspace/LLMGameEngine/artifacts/physics-rice-load-audit-cloud-20261015'))
SDK=os.environ.get('RICE_LOAD_AUDIT_SDK','/workspace/.tools/dotnet-10.0.401/dotnet')
action,name=sys.argv[1:3];r=ROOT/name;source=r/'source'
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
manifest=RAW/(name+'-source-manifest.json')
if action=='freeze':
    assert source.is_dir() and not manifest.exists()
    files={str(p.relative_to(source)):sha(p) for p in sorted(source.rglob('*.cs')) if not any(x in ['obj','bin'] for x in p.relative_to(source).parts)}
    configs=['global.json','Directory.Build.props','NuGet.Config','src/Engine.Core/Engine.Core.csproj','src/Engine.Physics/Engine.Physics.csproj','src/Engine.Physics.RiceProbe/Engine.Physics.RiceProbe.csproj','tests/Engine.Physics.RiceComparison.Probe/Engine.Physics.RiceComparison.Probe.csproj','tests/Engine.Physics.RiceRuntime.Probe/Engine.Physics.RiceRuntime.Probe.csproj']
    RAW.mkdir(parents=True,exist_ok=True)
    manifest.write_text(json.dumps({'sourceRoot':str(source),'files':files,'configs':{f:sha(source/f) for f in configs},'utc':datetime.datetime.now(datetime.timezone.utc).isoformat()},indent=2)+'\n')
    print('Frozen',name,len(files),'C#',len(configs),'configs');sys.exit(0)
assert action=='build'
m=json.loads(manifest.read_text());assert Path(m['sourceRoot'])==source
def check():
    for f,h in (m['files']|m['configs']).items():assert sha(source/f)==h,f
check();assert not (r/'product').exists()
project='tests/Engine.Physics.RiceRuntime.Probe/Engine.Physics.RiceRuntime.Probe.csproj'
opts=['-m:1','-nr:false','-p:UseSharedCompilation=false','-p:PublishAot=false','-p:NuGetAudit=false','-p:RestorePackagesWithLockFile=false','-p:RestoreLockedMode=false','-p:NuGetLockFilePath='+str(r/'unused.lock.json')]
commands=[[SDK,'restore',project,'-r','linux-x64','--source','/workspace/.cache/nuget/packages','--artifacts-path',str(r/'build'),*opts],[SDK,'build',project,'-c','Release','-r','linux-x64','--no-restore','--artifacts-path',str(r/'build'),'-o',str(r/'product'),*opts]]
(RAW/(name+'-build-commands.json')).write_text(json.dumps({'cwd':str(source),'commands':commands,'scope':'Cached offline restore; managed diagnostic only; Physics AOT-compatible analysis retained; no concurrent builds/runs.'},indent=2)+'\n')
env=dict(os.environ,DOTNET_ROOT=str(Path(SDK).parent),DOTNET_CLI_HOME='/workspace/.cache/dotnet-cli',NUGET_PACKAGES='/workspace/.cache/nuget/packages')
for cmd in commands:
    with (RAW/(name+'-'+cmd[1]+'.log')).open('w') as f:subprocess.run(cmd,cwd=source,env=env,stdout=f,stderr=subprocess.STDOUT,check=True)
check()
(RAW/(name+'-product-manifest.json')).write_text(json.dumps({'productRoot':str(r/'product'),'sourceManifest':manifest.name,'files':{str(p.relative_to(r/'product')):sha(p) for p in sorted((r/'product').rglob('*')) if p.is_file()}},indent=2)+'\n')
print('Built',name)
