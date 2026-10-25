from pathlib import Path
import json,os,subprocess
from build import ROOT,RAW,SDK,sha
r=ROOT/'final-grid-cost';p=r/'Cost.csproj';out=r/'product';assert not out.exists()
cmds=[[SDK,'restore',str(p),'-r','linux-x64','--source','/workspace/.cache/nuget/packages','--artifacts-path',str(r/'build'),'-p:NuGetAudit=false'],[SDK,'build',str(p),'-c','Release','-r','linux-x64','--no-restore','--artifacts-path',str(r/'build'),'-o',str(out),'-m:1','-nr:false','-p:UseSharedCompilation=false','-p:NuGetAudit=false']]
(RAW/'final-grid-cost-build-commands.json').write_text(json.dumps({'commands':cmds,'source':{p.name:sha(p),'Program.cs':sha(r/'Program.cs')},'numericReference':'final-grid/product/runtime; exact DLL; managed observer only'},indent=2)+'\n')
env=dict(os.environ,DOTNET_ROOT=str(Path(SDK).parent),DOTNET_CLI_HOME='/workspace/.cache/dotnet-cli',NUGET_PACKAGES='/workspace/.cache/nuget/packages')
for cmd in cmds:
 with (RAW/('final-grid-cost-'+cmd[1]+'.log')).open('w') as log:subprocess.run(cmd,cwd=r,env=env,stdout=log,stderr=subprocess.STDOUT,check=True)
 print('cost',cmd[1],'passed',flush=True)
for f in ['Engine.Core.dll','Engine.Physics.dll']:assert sha(out/f)==sha(ROOT/'final-grid/product/runtime'/f)
(RAW/'final-grid-cost-product-manifest.json').write_text(json.dumps({p.name:sha(p) for p in out.iterdir() if p.is_file()},indent=2)+'\n')
