from pathlib import Path
import datetime,hashlib,json,os,subprocess,sys
REPO=Path('/workspace/LLMGameEngine');ROOT=Path('/workspace/.cache/llmge-rice-next-20261015');RAW=REPO/'artifacts/physics-rice-next-cloud-20261015';SDK='/workspace/.tools/dotnet-10.0.401/dotnet'
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def freeze(name):
    source=ROOT/name/'source';files={str(p.relative_to(source)):sha(p) for p in source.rglob('*.cs') if not any(x in ['obj','bin'] for x in p.relative_to(source).parts)}
    base=json.loads((RAW/'normal-source-manifest.json').read_text());configs={f:sha(source/f) for f in base['configs']}
    extra='tests/Engine.Physics.RiceRuntime.Probe/Engine.Physics.RiceRuntime.Probe.csproj';configs[extra]=sha(source/extra)
    m={'sourceRoot':str(source),'parent':'faebe1972dd61c66096984fd9ee7cd3eb207d5a0','files':files,'configs':configs}
    p=RAW/(name+'-source-manifest.json');assert not p.exists();p.write_text(json.dumps(m,indent=2)+'\n');print(name,'frozen',len(files),len(configs),flush=True)
def check(name):
    m=json.loads((RAW/(name+'-source-manifest.json')).read_text());source=Path(m['sourceRoot'])
    for f,h in (m['files']|m['configs']).items():assert sha(source/f)==h,(name,f)
def build(name,kind='runtime'):
    check(name);r=ROOT/name;source=r/'source';product=r/'focused-product';assert not product.exists()
    common=['-m:1','-nr:false','-p:UseSharedCompilation=false','-p:NuGetAudit=false','-p:PublishAot=false','-p:RestorePackagesWithLockFile=false','-p:RestoreLockedMode=false','-p:NuGetLockFilePath='+str(r/(kind+'-unused.lock.json'))]
    if kind=='runtime':project='tests/Engine.Physics.RiceRuntime.Probe/Engine.Physics.RiceRuntime.Probe.csproj';cwd=source
    else:
        assert kind=='focused';cwd=r/'focused';cwd.mkdir(exist_ok=False);lib=ROOT/({'morton-fixture-v2':'morton','support-fixture-v2':'support','support-audit-fixture-v2':'support-audit'}.get(name,name))/'product';assert lib.exists()
        project=str(cwd/'Focused.csproj')
        xml='''<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><LangVersion>14</LangVersion><AssemblyName>Engine.Physics.RiceProbe</AssemblyName><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><TreatWarningsAsErrors>true</TreatWarningsAsErrors><IsAotCompatible>true</IsAotCompatible><Deterministic>true</Deterministic></PropertyGroup><ItemGroup>'''
        for p in sorted((source/'src/Engine.Physics.RiceProbe').glob('*.cs')):xml+='<Compile Include="'+str(p)+'" />'
        for assembly in ['Engine.Core','Engine.Physics']:xml+='<Reference Include="'+assembly+'"><HintPath>'+str(lib/(assembly+'.dll'))+'</HintPath><Private>true</Private></Reference>'
        xml+='</ItemGroup></Project>';Path(project).write_text(xml)
        (RAW/(name+'-focused-project.json')).write_text(json.dumps({'project':project,'sha256':sha(Path(project)),'sourceClosure':'Current frozen RiceProbe C# only. References exact runtime Physics/Core DLL; no recompile of numerical code.'},indent=2)+'\n')
    cmds=[[SDK,'restore',project,'-r','linux-x64','--source','/workspace/.cache/nuget/packages','--artifacts-path',str(r/(kind+'-build')),*common],[SDK,'build',project,'-r','linux-x64','-c','Release','--no-restore','--artifacts-path',str(r/(kind+'-build')),'-o',str(product),*common]]
    (RAW/(name+'-'+kind+'-build-commands.json')).write_text(json.dumps({'cwd':str(cwd),'commands':cmds,'utc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'scope':'Serial managed Release; AOT-compatible analyzers retained, offline cached restore. Focused product uses exact frozen runtime numeric DLL.'},indent=2)+'\n')
    env=dict(os.environ,DOTNET_ROOT=str(Path(SDK).parent),DOTNET_CLI_HOME='/workspace/.cache/dotnet-cli',NUGET_PACKAGES='/workspace/.cache/nuget/packages')
    for cmd in cmds:
        with (RAW/(name+'-'+kind+'-'+cmd[1]+'.log')).open('w') as log:subprocess.run(cmd,cwd=cwd,env=env,stdout=log,stderr=subprocess.STDOUT,check=True)
        print(name,kind,cmd[1]+' passed',flush=True)
    check(name)
    m={'productRoot':str(product),'sourceManifest':name+'-source-manifest.json','files':{str(p.relative_to(product)):sha(p) for p in product.rglob('*') if p.is_file()}}
    if kind=='focused':
        for file in ['Engine.Core.dll','Engine.Physics.dll']:assert sha(product/file)==sha(ROOT/({'morton-fixture-v2':'morton','support-fixture-v2':'support','support-audit-fixture-v2':'support-audit'}.get(name,name))/'product'/file),file
    (RAW/(name+'-'+kind+'-product-manifest.json')).write_text(json.dumps(m,indent=2)+'\n')
    print(name,kind,'built, hashes stable',flush=True)
if __name__=='__main__':
    if sys.argv[1]=='freeze':freeze(sys.argv[2])
    elif sys.argv[1]=='check':check(sys.argv[2])
    elif sys.argv[1]=='build':build(sys.argv[2],sys.argv[3] if len(sys.argv)>3 else 'runtime')
