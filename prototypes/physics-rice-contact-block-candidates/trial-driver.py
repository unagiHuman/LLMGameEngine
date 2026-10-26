from pathlib import Path
import json,hashlib,subprocess,sys,os,datetime
REPO=Path('/workspace/LLMGameEngine');ROOT=Path('/workspace/.cache/llmge-rice-contact-block-20261013');RAW=REPO/'artifacts/physics-rice-contact-block-cloud-20261013';SDK='/workspace/.tools/dotnet-10.0.401/dotnet'
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def check(name):
 m=json.loads((RAW/(name+'-source-manifest.json')).read_text());r=Path(m['sourceRoot'])
 for rel,h in (m['files']|m['configs']).items():assert sha(r/rel)==h,(name,rel)
def freeze(name):
 r=ROOT/name/'source';base=json.loads((RAW/'baseline-source-manifest.json').read_text());subdirs=['src/Engine.Core','src/Engine.Physics','src/Engine.Physics.RiceProbe','tests/Engine.Physics.RiceComparison.Probe','tests/Engine.Physics.RiceRuntime.Probe']
 files={str(p.relative_to(r)):sha(p) for sub in subdirs if (r/sub).exists() for p in sorted((r/sub).rglob('*.cs')) if not any(x in ['bin','obj'] for x in p.parts)}
 configs={rel:sha(r/rel) for rel in base['configs']}
 extra='tests/Engine.Physics.RiceRuntime.Probe/Engine.Physics.RiceRuntime.Probe.csproj'
 if (r/extra).exists():configs[extra]=sha(r/extra)
 (RAW/(name+'-source-manifest.json')).write_text(json.dumps(dict(sourceRoot=str(r),baselineSource=base['baselineSource'],utc=datetime.datetime.now(datetime.timezone.utc).isoformat(),sourceCount=len(files),files=files,configs=configs),indent=2)+'\n');print(name,'frozen',len(files),len(configs),flush=True)
def build(name,target='runtime'):
 check(name);r=ROOT/name;assert not (r/'product').exists()
 project='tests/Engine.Physics.RiceRuntime.Probe/Engine.Physics.RiceRuntime.Probe.csproj' if target=='runtime' else 'src/Engine.Physics.RiceProbe/Engine.Physics.RiceProbe.csproj'
 a=['-m:1','-nr:false','-p:UseSharedCompilation=false','-p:PublishAot=false','-p:NuGetAudit=false','-p:RestorePackagesWithLockFile=false','-p:RestoreLockedMode=false','-p:NuGetLockFilePath='+str(r/'unused.lock.json')]
 commands=[[SDK,'restore',project,'-r','linux-x64','--artifacts-path',str(r/'build'),*a],[SDK,'build',project,'-c','Release','-r','linux-x64','--no-restore','--artifacts-path',str(r/'build'),'-o',str(r/'product'),*a]]
 (RAW/(name+'-build-commands.json')).write_text(json.dumps(dict(cwd=str(r/'source'),commands=commands),indent=2)+'\n')
 env=dict(os.environ,DOTNET_ROOT=str(Path(SDK).parent),DOTNET_CLI_HOME='/workspace/.cache/dotnet-cli',NUGET_PACKAGES='/workspace/.cache/nuget/packages')
 for cmd in commands:
  with (RAW/(name+'-'+cmd[1]+'.log')).open('w') as f:subprocess.run(cmd,cwd=r/'source',env=env,stdout=f,stderr=subprocess.STDOUT,check=True)
 check(name);(RAW/(name+'-product-manifest.json')).write_text(json.dumps(dict(productRoot=str(r/'product'),sourceManifest=name+'-source-manifest.json',files={str(p.relative_to(r/'product')):sha(p) for p in sorted((r/'product').rglob('*')) if p.is_file()}),indent=2)+'\n');print(name,'build passed',flush=True)
if __name__=='__main__':
 if sys.argv[1]=='freeze':freeze(sys.argv[2])
 elif sys.argv[1]=='check':check(sys.argv[2])
 elif sys.argv[1]=='build':build(sys.argv[2],sys.argv[3] if len(sys.argv)>3 else 'runtime')
