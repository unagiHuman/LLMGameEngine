from pathlib import Path
import os,subprocess,json,hashlib,datetime
root=Path('/workspace/.cache/llmge-rice-priority-20261015');raw=Path('/workspace/LLMGameEngine/artifacts/physics-rice-priority-cloud-20261015');repo=Path('/workspace/LLMGameEngine');sdk='/workspace/.tools/dotnet-10.0.401/dotnet';tool=Path('/workspace/.cache/llmge-rice-hotspots-20261015/tools/dotnet-trace');product=root/'jit-trace/product/Engine.Physics.RiceRuntime.Probe.dll'
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
(raw/'trace-consumer-source-v2-manifest.json').write_text(json.dumps({'sourceRoot':str(root/'jit-trace'),'source':{f:sha(root/'jit-trace'/f) for f in ['Program.cs','Trace.csproj']},'reason':'Exact JIT candidate product; inherited observer prewarms native CPU P/Invoke before Step. Source hashes match its Build commands.'},indent=2)+'\n')
env=dict(os.environ,DOTNET_ROOT=str(Path(sdk).parent))
for w in ['first','second']:
 output=raw/('jit-trace-'+w);assert not output.exists();file=raw/('jit-trace-'+w+'.nettrace');assert not file.exists();input=repo/f'artifacts/physics-rice-scan-cloud-20261011/baseline-before-{w}/final.rice.bin'
 cmd=[str(tool),'collect','--profile','dotnet-sampled-thread-time','--providers','EnginePhysicsRiceHotspots:0xffffffffffffffff:4,Microsoft-Windows-DotNETRuntime:0x40010019:5','--output',str(file),'--show-child-io','--',sdk,str(product),'--input',str(input),'--output',str(output),'--label','jit-trace-'+w]
 (raw/('jit-trace-'+w+'-command.json')).write_text(json.dumps({'utc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'command':cmd,'numericPhysicsSha256':sha(root/'jit/product/Engine.Physics.dll'),'scope':'Attribution observer only. Main thread CPU native clocks outside Step clock include markers. ProcessCPU includes runtime threads, not exclusive solver CPU. Normal PGO/GC/affinity retained. Event sample count is not elapsed ms.'},indent=2)+'\n')
 with (raw/('jit-trace-'+w+'-collect.log')).open('w') as log:subprocess.run(cmd,cwd=repo,env=env,stdout=log,stderr=subprocess.STDOUT,check=True)
 print('trace',w,'passed',flush=True)
