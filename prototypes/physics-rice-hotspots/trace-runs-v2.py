from pathlib import Path
import os,subprocess,json,hashlib,datetime
root=Path('/workspace/.cache/llmge-rice-hotspots-20261015');raw=Path('/workspace/LLMGameEngine/artifacts/physics-rice-hotspots-cloud-20261015');repo=Path('/workspace/LLMGameEngine');sdk='/workspace/.tools/dotnet-10.0.401/dotnet';tool=root/'tools/dotnet-trace';product=root/'trace-consumer/product/Engine.Physics.RiceRuntime.Probe.dll'
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
(raw/'trace-consumer-source-v2-manifest.json').write_text(json.dumps({'sourceRoot':str(root/'trace-consumer'),'source':{f:sha(root/'trace-consumer'/f) for f in ['Program.cs','Trace.csproj']},'reason':'Native CPU P/Invoke prewarm added before build; v1 source snapshot superseded. Build-command source hashes already v2.'},indent=2)+'\n')
env=dict(os.environ,DOTNET_ROOT=str(Path(sdk).parent))
for w in ['first','second']:
 output=raw/('trace-v2-'+w);assert not output.exists();file=raw/('trace-v2-'+w+'.nettrace');assert not file.exists();input=repo/f'artifacts/physics-rice-scan-cloud-20261011/baseline-before-{w}/final.rice.bin'
 cmd=[str(tool),'collect','--profile','dotnet-sampled-thread-time','--providers','EnginePhysicsRiceHotspots:0xffffffffffffffff:4,Microsoft-Windows-DotNETRuntime:0x40010019:5','--output',str(file),'--show-child-io','--',sdk,str(product),'--input',str(input),'--output',str(output),'--label','trace-v2-'+w]
 (raw/('trace-v2-'+w+'-command.json')).write_text(json.dumps({'utc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'command':cmd,'numericPhysicsSha256':sha(root/'current/product/Engine.Physics.dll'),'scope':'Attribution observer only. Main thread CPU native clocks outside Step clock include markers. ProcessCPU includes runtime threads, not exclusive solver CPU. Normal PGO/GC/affinity retained. Event sample count is not elapsed ms.'},indent=2)+'\n')
 with (raw/('trace-v2-'+w+'-collect.log')).open('w') as log:subprocess.run(cmd,cwd=repo,env=env,stdout=log,stderr=subprocess.STDOUT,check=True)
 print('trace',w,'passed',flush=True)
