#if SHADER_DEVELOPMENT_WORKER
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Diagnostics;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;
internal static class MaterialPresentChecks
{
    internal static int Run(string root,string shaders,string output,string worker,bool measure=false,bool compareCook=false,bool residentCheck=false,bool transparentCheck=false)
    {
        root=Path.GetFullPath(root);shaders=Path.GetFullPath(shaders);output=Path.GetFullPath(output);
        if(Directory.Exists(output)||File.Exists(output))throw new IOException("SHADER_DEV_OUTPUT_EXISTS");Directory.CreateDirectory(output);
        string source=File.ReadAllText(Path.Combine(root,"assets/showcase/shader-development/MaterialModule.cs.txt"));
        if(transparentCheck)source=source.Replace("return shader.BuildSurface(\"shaderDevMaterial\", surface with { Emission = emission }).Program;",
            "return shader.Graph.BuildStraightAlphaSurface(\"shaderDevMaterial\", surface with { Emission = emission });",StringComparison.Ordinal);
        string file=Path.Combine(output,"MaterialModule.cs");File.WriteAllText(file,source);
        using var service=new ShaderDevelopmentReload(file,"MaterialModule",root,Path.Combine(output,"cook"),Path.Combine(output,"cache"),ShaderDevelopmentKind.Material,worker);
        service.Ready.GetAwaiter().GetResult();var first=service.RequestAsync(file).GetAwaiter().GetResult();if(!first.Prepared||first.Material is null)throw new InvalidOperationException("material prepare failed: "+first.Code);
        var target=new RenderTargetCompositionBuilder();target.Forward("geometry","scene","camera");
        var plan=target.Compile(target.Colors.SceneColor,RenderTargetProfile.WindowsLight,
            new RenderDeviceCapabilities("declared probe","1.3",true,true,true,true,true,8,128u*1024*1024,1024,256,"D32_SFLOAT",false),
            [new RenderRequirement("geometry",true,["forward-v1"])]);
        string S(string name)=>Path.Combine(shaders,name);
        var paths=new ForwardShaderPaths(S("forward.vert.spv"),S("hdr.frag.spv"),S("shadow.vert.spv"),S("ui.vert.spv"),S("ui.frag.spv"),S("forward.frag.spv.reflection.json")){MaterialPackage=first.Material};
        if(Environment.GetEnvironmentVariable("SHADER_DEV_NATIVE_NAN_PROBE") is "4" or "5")paths=paths with{PhysicalDeviceIndex=0};
        var settings=new RenderPipelineSettings(1920,1080,1920,1080);var effects=new RenderPipelineShaderPaths(S("effects.comp.spv")){ColorPipeline=plan};
        var scene=new RenderSceneBuilder();const string hash="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        scene.AddMesh(new("mesh",[new(new(-.5f,-.5f,0),Vector3.UnitZ,Vector2.Zero),new(new(.5f,-.5f,0),Vector3.UnitZ,Vector2.UnitX),new(new(0,.5f,0),Vector3.UnitZ,Vector2.UnitY)],[0,1,2],hash,"ShaderDev.Mesh"));
        if(transparentCheck)
        {
            scene.AddTransparentMaterial("material",new(1,1,1,.5f));scene.AddTransparentMaterial("additive",new(1,1,1,.5f),additive:true);
            scene.AddInstance("two","mesh","additive",Matrix4x4.CreateTranslation(.35f,0,0),2u,castShadow:false);
        }
        else scene.AddMaterial(new("material",Vector4.One,0,.4f,[255,255,255,255],hash,"ShaderDev.Material"));
        scene.AddCamera("camera",ForwardCamera.Patch);scene.AddInstance("one","mesh","material",Matrix4x4.Identity,1u,castShadow:!transparentCheck);
        string stateHash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("{}")));var frame=scene.BuildFrame(new("shader-dev",hash,"{}",stateHash,hash,0,1,1),"camera");
        using var window=new ShowcaseWindow();using var renderer=ForwardRenderer.CreatePipeline(paths,settings,effects,gpuPresentation:true);using var presenter=renderer.CreateWindowPresenter(window.Image);
        presenter.Present(frame,"scene");renderer.ValidatePipelineFiniteOutputs(S("finite-validation.comp.spv"));
        byte[]? before=compareCook?renderer.CaptureComposition(frame,"scene").ColorRgba:null;
        if(residentCheck)
        {
            var checks=new List<string>();
            void Require(bool value,string name){if(!value)throw new InvalidOperationException("resident proof check failed: "+name);checks.Add(name);}
            void PresentOld(){ShowcaseWindow.Pump();presenter.Present(frame,"scene");}
            (BackgroundMaterialShaderCandidate Ticket,MaterialShaderPackage Package) Prepare(string text)
            {
                File.WriteAllText(file,text);var request=service.RequestAsync(file);while(!request.IsCompleted)PresentOld();
                var prepared=request.GetAwaiter().GetResult();
                if(!prepared.Prepared||prepared.Material is null)throw new InvalidOperationException("material prepare failed: "+prepared.Code+" "+string.Join(" | ",prepared.Diagnostics.Select(d=>d.Message)));
                var staged=renderer.BeginBackgroundMaterialShader(prepared.Material,paths,settings,effects,frame,S("finite-validation.comp.spv"));
                while(!staged.Ready.IsCompleted)PresentOld();return(staged,prepared.Material);
            }
            long proofLive=0,proofBytes=0;
            void Accept(string text,bool reused)
            {
                var (staged,package)=Prepare(text);Require(staged.ResidentProofReused==reused,"resident reuse="+reused);
                Require(staged.ResidentProofLive>0&&staged.ResidentProofAllocationBytes>0,"resident proof reports allocation");
                if(reused)Require(staged.ResidentProofLive==proofLive&&staged.ResidentProofAllocationBytes==proofBytes,"resident proof allocation stable");
                else {proofLive=staged.ResidentProofLive;proofBytes=staged.ResidentProofAllocationBytes;}
                renderer.FinishBackgroundMaterialShader(staged);paths=paths with{MaterialPackage=package};PresentOld();
            }
            Accept(source.Replace(".1f",".11f",StringComparison.Ordinal),false);
            Accept(source.Replace(".1f",".12f",StringComparison.Ordinal),true);
            if(Environment.GetEnvironmentVariable("SHADER_DEV_PROOF_DIAGNOSTIC") is {Length:>0} diagnostic)
            {
                using var coldValid=ForwardRenderer.CreatePipeline(paths,settings,effects,gpuPresentation:true);
                var pixels=coldValid.CaptureComposition(frame,"scene").ColorRgba;
                string imageHash=Convert.ToHexStringLower(SHA256.HashData(pixels));
                Require(File.ReadAllLines(diagnostic).Last().Contains("rgba="+imageHash,StringComparison.Ordinal),"resident proof matches cold candidate image");
                coldValid.Dispose();var coldResources=coldValid.Resources();Require(coldResources.Live==0&&coldResources.AllocationBytes==0&&!coldResources.Poisoned,"valid cold comparison teardown");
            }
            var held=renderer.CaptureComposition(frame,"scene").ColorRgba;
            string invalid=source.Replace("shader.Graph.Scale(shader.Graph.Rgb(surface.BaseColor), shader.Graph.Constant(.1f))",
                "shader.Graph.Constant(new System.Numerics.Vector3(-.1f, 0f, 0f), ShaderSemantic.LinearColor)",StringComparison.Ordinal);
            string? nativeProbe=Environment.GetEnvironmentVariable("SHADER_DEV_NATIVE_NAN_PROBE");
            if(nativeProbe is "1" or "2" or "3" or "4" or "5")
            {
                if(nativeProbe is "1" or "3")invalid=source.Replace("var emission = shader.Graph.Scale", "shader.Graph.RegisterNative(new(\"residentInvalid\", ShaderValueType.Float, ShaderSemantic.None, [], \"asfloat(2143289344)\", [ShaderStage.Fragment], [\"float32\"]));\n        var emission = shader.Graph.Scale",StringComparison.Ordinal)
                    .Replace("shader.Graph.Constant(.1f)","shader.Graph.Call<ShaderFloat>(\"residentInvalid\", null)",StringComparison.Ordinal);
                if(nativeProbe=="4")invalid=source.Replace("var emission = shader.Graph.Scale(shader.Graph.Rgb(surface.BaseColor), shader.Graph.Constant(.1f));",
                    "shader.Graph.RegisterNative(new(\"residentDirectInvalid\", ShaderValueType.Float3, ShaderSemantic.LinearColor, [], \"asfloat(uint3(2143289344,2143289344,2143289344))\", [ShaderStage.Fragment], [\"float32\"]));\n        var emission = shader.Graph.Call<ShaderFloat3>(\"residentDirectInvalid\", null);",StringComparison.Ordinal);
                File.WriteAllText(file,invalid);
                if(nativeProbe=="3")
                {
                    var diagnostics=new List<string>();
                    for(int i=0;i<5;i++)
                    {
                        var diagnosticResult=service.RequestAsync(file).GetAwaiter().GetResult();
                        diagnostics.Add($"run={i+1} prepared={diagnosticResult.Prepared} code={diagnosticResult.Code} diagnostics={string.Join(" | ",diagnosticResult.Diagnostics.Select(d=>$"{d.File}:{d.Line}:{d.Column} {d.Message}"))}");
                        Require(!diagnosticResult.Prepared&&diagnosticResult.Code=="SHADER_DEV_NATIVE_NONFINITE_LITERAL","explicit native NaN rejected");
                        Require(diagnosticResult.Diagnostics.Any(d=>d.Code==diagnosticResult.Code&&d.File==file),"diagnostic identifies source file");
                    }
                    File.WriteAllText(file,invalid.Replace("2143289344","1065353216",StringComparison.Ordinal));
                    var validNative=service.RequestAsync(file).GetAwaiter().GetResult();
                    diagnostics.Add($"finiteNative prepared={validNative.Prepared} code={validNative.Code}");
                    Require(validNative.Prepared&&validNative.Material is not null,"finite native literal remains available");
                    Require(held.AsSpan().SequenceEqual(renderer.CaptureComposition(frame,"scene").ColorRgba),"diagnostic keeps old pixels");
                    File.WriteAllLines(Path.Combine(output,"native-diagnostic.txt"),diagnostics);return 0;
                }
                MaterialShaderPackage package;
                if(nativeProbe=="5")package=MaterialShaderPackage.Load(Environment.GetEnvironmentVariable("SHADER_DEV_NATIVE_NAN_PACKAGE")??throw new InvalidOperationException("native probe package path required"));
                else
                {
                    var prepared=service.RequestAsync(file).GetAwaiter().GetResult();
                    if(!prepared.Prepared||prepared.Material is null)throw new InvalidOperationException("native candidate prepare failed: "+prepared.Code);
                    package=prepared.Material;
                }
                var observations=new List<string>();
                for(int i=0;i<5;i++)
                {
                    using var cold=ForwardRenderer.CreatePipeline(paths with{MaterialPackage=package},settings,effects,gpuPresentation:true);
                    cold.CaptureComposition(frame,"scene");
                    var tensor=cold.ReadPipelineTensor("extracted");
                    var again=cold.ReadPipelineTensor("extracted");
                    var hdr=cold.ReadDevelopmentForwardHdr();
                    int mismatch=0,maskMismatch=0;
                    int[] channels=new int[4],patterns=new int[16];int minX=1920,minY=1080,maxX=-1,maxY=-1;
                    var examples=new List<string>();
                    for(int j=0;j<tensor.Length;j++)
                    {
                        if(BitConverter.SingleToInt32Bits(tensor[j])!=BitConverter.SingleToInt32Bits(hdr[j]))mismatch++;
                        if(float.IsFinite(tensor[j])!=float.IsFinite(hdr[j]))maskMismatch++;
                        if(!float.IsFinite(hdr[j]))
                        {
                            channels[j%4]++;int pixel=j/4,x=pixel%1920,y=pixel/1920;
                            minX=Math.Min(minX,x);maxX=Math.Max(maxX,x);minY=Math.Min(minY,y);maxY=Math.Max(maxY,y);
                            if(examples.Count<8)examples.Add($"{x},{y},{j%4}:0x{BitConverter.SingleToInt32Bits(hdr[j]):x8}");
                        }
                    }
                    for(int j=0;j<hdr.Length;j+=4){int mask=0;for(int c=0;c<4;c++)if(!float.IsFinite(hdr[j+c]))mask|=1<<c;patterns[mask]++;}
                    string verdict="accepted";
                    try{cold.ValidatePipelineFiniteOutputs(S("finite-validation.comp.spv"));}catch(RenderContractException error){verdict=error.Code;}
                    observations.Add($"run={i+1} device={cold.Capabilities.DeviceName} api={cold.Capabilities.ApiVersion} requestedIndex={paths.PhysicalDeviceIndex} key={package.Manifest.CacheKey} nonfinite={tensor.Count(v=>!float.IsFinite(v))} hdrNonfinite={hdr.Count(v=>!float.IsFinite(v))} channels={string.Join(',',channels)} patterns={string.Join(',',patterns)} bounds={minX},{minY},{maxX},{maxY} examples={string.Join(';',examples)} bitMismatch={mismatch} finiteMaskMismatch={maskMismatch} rereadEqual={tensor.AsSpan().SequenceEqual(again)} count={tensor.Length} verdict={verdict} tensor={Convert.ToHexStringLower(SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(tensor.AsSpan())))}");
                    cold.Dispose();var resources=cold.Resources();
                    if(resources.Live!=0||resources.AllocationBytes!=0||resources.Poisoned)throw new InvalidOperationException("native probe teardown");
                }
                File.WriteAllLines(Path.Combine(output,"native-nan-observations.txt"),observations);
                return 0;
            }
            var (bad,badPackage)=Prepare(invalid);string? rejection=null,coldRejection=null;
            using(var cold=ForwardRenderer.CreatePipeline(paths with{MaterialPackage=badPackage},settings,effects,gpuPresentation:true))
            {
                try
                {
                    cold.CaptureComposition(frame,"scene");
                    var tensor=cold.ReadPipelineTensor("extracted");var bytes=System.Runtime.InteropServices.MemoryMarshal.AsBytes(tensor.AsSpan());
                    File.WriteAllText(Path.Combine(output,"cold-trace.txt"),$"key={badPackage.Manifest.CacheKey} nonfinite={tensor.Count(v=>!float.IsFinite(v))} tensor={Convert.ToHexStringLower(SHA256.HashData(bytes))}\n");
                    try{cold.ValidatePipelineFiniteOutputs(S("finite-validation.comp.spv"));}catch(RenderContractException error){coldRejection=error.Code;}
                    cold.CaptureComposition(frame,"scene");var again=cold.ReadPipelineTensor("extracted");
                    File.AppendAllText(Path.Combine(output,"cold-trace.txt"),$"secondNonfinite={again.Count(v=>!float.IsFinite(v))} tensor={Convert.ToHexStringLower(SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(again.AsSpan())))}\n");
                }
                catch(RenderContractException error){coldRejection=error.Code;}
                cold.Dispose();var coldResources=cold.Resources();Require(coldResources.Live==0&&coldResources.AllocationBytes==0&&!coldResources.Poisoned,"cold comparison teardown");
            }
            try{renderer.FinishBackgroundMaterialShader(bad);}catch(RenderContractException error){rejection=error.Code;}
            File.WriteAllText(Path.Combine(output,"resident-negative.txt"),"rejection="+(rejection??"<none>")+"\ncoldRejection="+(coldRejection??"<none>")+"\nreused="+bad.ResidentProofReused+"\n");
            Require(!bad.ResidentProofReused,"unsafe emission candidate uses cold proof");
            Require(rejection is "MATERIAL_NONFINITE_RESULT" or "PIPELINE_NONFINITE_RESULT: resource=extracted","nonfinite candidate rejected: "+(rejection??"<none>"));
            Require(held.AsSpan().SequenceEqual(renderer.CaptureComposition(frame,"scene").ColorRgba),"failed proof preserves accepted pixels");
            Accept(source.Replace(".1f",".13f",StringComparison.Ordinal),false);
            Accept(source.Replace(".1f",".14f",StringComparison.Ordinal),true);
            presenter.Dispose();renderer.Dispose();var final=renderer.Resources();
            Require(final.Live==0&&final.AllocationBytes==0&&!final.Poisoned,"renderer and resident proof teardown");
            File.WriteAllLines(Path.Combine(output,"resident-check.txt"),checks);return 0;
        }
        if(measure)
        {
            string lockFile=Path.Combine(Directory.GetParent(root)!.Parent!.Parent!.FullName,"artifacts/breaker-swash-r4/gpu.lock");
            void PresentOld(){ShowcaseWindow.Pump();presenter.Present(frame,"scene");}
            string ReadLock(){using var stream=new FileStream(lockFile,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);using var reader=new StreamReader(stream);return reader.ReadToEnd().Trim();}
            const string sampleScript="""
                $ErrorActionPreference='Stop'
                $cpu=(Get-Counter '\Processor(_Total)\% Processor Time' -SampleInterval 1 -MaxSamples 2).CounterSamples[-1].CookedValue
                $errors=@();$samples=@(Get-Counter '\Process(*)\% Processor Time' -SampleInterval 1 -MaxSamples 2 -ErrorAction SilentlyContinue -ErrorVariable +errors)
                if(!$samples.Count){throw 'process CPU counters unavailable'}
                $heavy=@($samples[-1].CounterSamples|Where-Object {$_.Status -eq 0 -and $_.InstanceName -notin @('_total','idle') -and $_.CookedValue -gt 5}|Sort-Object CookedValue -Descending|Select-Object -First 20)
                'cpuPercent='+$cpu.ToString('F3',[Globalization.CultureInfo]::InvariantCulture)
                foreach($p in $heavy){'heavyCorePercent='+$p.InstanceName+'='+$p.CookedValue.ToString('F3',[Globalization.CultureInfo]::InvariantCulture)}
                'counterErrors='+$errors.Count
                if($errors.Count){'counterErrorDetail='+($errors|Out-String)}
                """;
            void Measure(int index)
            {
                string label="material-"+index;var startInfo=new ProcessStartInfo("pwsh"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
                startInfo.ArgumentList.Add("-NoProfile");startInfo.ArgumentList.Add("-Command");startInfo.ArgumentList.Add(sampleScript);
                using var sample=Process.Start(startInfo)??throw new IOException("CPU_SAMPLE_START");var stdout=sample.StandardOutput.ReadToEndAsync();var stderr=sample.StandardError.ReadToEndAsync();
                while(!sample.HasExited)PresentOld();
                string load=stdout.GetAwaiter().GetResult(),errors=stderr.GetAwaiter().GetResult();
                if(sample.ExitCode!=0)throw new IOException("CPU_SAMPLE_FAILED: "+errors);
                string lockState=ReadLock();if(!lockState.Contains("material-present-measure-v7",StringComparison.Ordinal))throw new InvalidOperationException("GPU_LOCK_NOT_HELD");
                File.WriteAllText(Path.Combine(output,label+"-preflight.txt"),load+"counterStderr="+errors+"\nlock="+lockState+"\nsampledAt="+DateTimeOffset.Now.ToString("O")+"\n");
                string changed=source.Replace(".1f",$".{10+index}f",StringComparison.Ordinal);long start=Stopwatch.GetTimestamp();int oldFrames=0;
                try
                {
                    File.WriteAllText(file,changed);var request=service.RequestAsync(file);while(!request.IsCompleted){PresentOld();oldFrames++;}
                    var next=request.GetAwaiter().GetResult();if(!next.Prepared||next.Material is null)throw new InvalidOperationException("material prepare failed: "+next.Code+" "+string.Join(" | ",next.Diagnostics.Select(d=>d.Message)));
                    long preparedAt=Stopwatch.GetTimestamp();
                    var staged=renderer.BeginBackgroundMaterialShader(next.Material,paths,settings,effects,frame,S("finite-validation.comp.spv"));
                    long begunAt=Stopwatch.GetTimestamp();
                    while(!staged.Ready.IsCompleted){PresentOld();oldFrames++;}
                    long readyAt=Stopwatch.GetTimestamp();
                    using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read))using(var reader=new StreamReader(stream,Encoding.UTF8))
                    {if(reader.ReadToEnd()!=changed){renderer.DiscardBackgroundMaterialShader(staged);throw new InvalidOperationException("SHADER_DEV_SOURCE_CHANGED");}renderer.FinishBackgroundMaterialShader(staged);}
                    long swappedAt=Stopwatch.GetTimestamp();
                    var presented=presenter.Present(frame,"scene");long end=Stopwatch.GetTimestamp();
                    if(ReadLock()!=lockState)throw new InvalidOperationException("GPU_LOCK_CHANGED");
                    paths=paths with{MaterialPackage=next.Material};
                    string result=$"label={label}\nsaveToFirstPresentMs={Stopwatch.GetElapsedTime(start,end).TotalMilliseconds:F3}\noldPresents={oldFrames}\npresentCount={presented.PresentCount}\nshaderKey={next.Material.Manifest.CacheKey}\ndiskHits={next.Timing.DiskHits}\ncompilerStarts={next.Timing.CompilerStarts}\n";
                    result+=$"csharpMs={next.Timing.CSharpMilliseconds:F3}\nmoduleMs={next.Timing.ModuleLoadMilliseconds:F3}\nauthoringMs={next.Timing.AuthoringMilliseconds:F3}\ncookMs={next.Timing.CookMilliseconds:F3}\npackageCheckMs={next.MaterialPackageCheckMilliseconds:F3}\nprepareElapsedMs={Stopwatch.GetElapsedTime(start,preparedAt).TotalMilliseconds:F3}\nownerBeginMs={Stopwatch.GetElapsedTime(preparedAt,begunAt).TotalMilliseconds:F3}\nbackgroundWaitMs={Stopwatch.GetElapsedTime(begunAt,readyAt).TotalMilliseconds:F3}\nproofMs={staged.ProofMilliseconds:F3}\nresidentProofReused={staged.ResidentProofReused}\nresidentProofLive={staged.ResidentProofLive}\nresidentProofAllocationBytes={staged.ResidentProofAllocationBytes}\npipelineMs={staged.PipelineMilliseconds:F3}\nownerSwapMs={Stopwatch.GetElapsedTime(readyAt,swappedAt).TotalMilliseconds:F3}\nfirstPresentMs={Stopwatch.GetElapsedTime(swappedAt,end).TotalMilliseconds:F3}\n";
                    foreach(var entry in next.CompilerEntries)result+=$"entry={entry.EntryPoint},{entry.Milliseconds:F3}\n";
                    File.WriteAllText(Path.Combine(output,label+"-result.txt"),result);Console.WriteLine(result);
                }
                catch(Exception e){File.WriteAllText(Path.Combine(output,label+"-failed.txt"),e.ToString());throw;}
            }
            int count=Environment.GetEnvironmentVariable("SHADER_DEV_MEASUREMENT_COUNT")=="3"?3:5;
            for(int i=1;i<=count;i++)Measure(i);
            return 0;
        }
        File.WriteAllText(file,source.Replace(".1f",".2f",StringComparison.Ordinal));var request=service.RequestAsync(file);int oldFrames=0;
        while(!request.IsCompleted){ShowcaseWindow.Pump();presenter.Present(frame,"scene");oldFrames++;}
        var next=request.GetAwaiter().GetResult();if(!next.Prepared||next.Material is null)throw new InvalidOperationException("changed material prepare failed: "+next.Code);
        var staged=renderer.BeginBackgroundMaterialShader(next.Material,paths,settings,effects,frame,S("finite-validation.comp.spv"));
        while(!staged.Ready.IsCompleted){ShowcaseWindow.Pump();presenter.Present(frame,"scene");oldFrames++;}
        renderer.FinishBackgroundMaterialShader(staged);var result=presenter.Present(frame,"scene");
        if(compareCook)
        {
            byte[] changed=renderer.CaptureComposition(frame,"scene").ColorRgba;
            using var standardCook=new ShaderDevelopmentCooker(root,Path.Combine(output,"standard-cook"));
            var standard=standardCook.CookMaterial(next.Material.Fragment,next.Material.Vertex).Package;
            using var standardRenderer=ForwardRenderer.CreatePipeline(paths with{MaterialPackage=standard},settings,effects,gpuPresentation:true);
            byte[] normal=standardRenderer.CaptureComposition(frame,"scene").ColorRgba;
            string changedHash=Convert.ToHexStringLower(SHA256.HashData(changed)),normalHash=Convert.ToHexStringLower(SHA256.HashData(normal));
            bool changedFromBefore=!before!.AsSpan().SequenceEqual(changed),equal=changed.AsSpan().SequenceEqual(normal);
            File.WriteAllText(Path.Combine(output,"material-image-comparison.txt"),$"changedFromBefore={changedFromBefore}\niterationRgbaSha256={changedHash}\nstandardRgbaSha256={normalHash}\nbytes={changed.Length}\nequal={equal}\n");
            if(!changedFromBefore||!equal)throw new InvalidOperationException("MATERIAL_COOK_IMAGE_MISMATCH");
        }
        if(transparentCheck)
        {
            paths=paths with{MaterialPackage=next.Material};
            var held=renderer.CaptureComposition(frame,"scene").ColorRgba;
            string invalid=source.Replace("shader.Graph.Scale(shader.Graph.Rgb(surface.BaseColor), shader.Graph.Constant(.1f))",
                "shader.Graph.Constant(new System.Numerics.Vector3(-.1f, 0f, 0f), ShaderSemantic.LinearColor)",StringComparison.Ordinal);
            File.WriteAllText(file,invalid);var badRequest=service.RequestAsync(file);
            while(!badRequest.IsCompleted){ShowcaseWindow.Pump();presenter.Present(frame,"scene");}
            var bad=badRequest.GetAwaiter().GetResult();if(!bad.Prepared||bad.Material is null)throw new InvalidOperationException("transparent invalid candidate preparation failed: "+bad.Code);
            var rejected=renderer.BeginBackgroundMaterialShader(bad.Material,paths,settings,effects,frame,S("finite-validation.comp.spv"));
            while(!rejected.Ready.IsCompleted){ShowcaseWindow.Pump();presenter.Present(frame,"scene");}
            string? code=null;try{renderer.FinishBackgroundMaterialShader(rejected);}catch(RenderContractException error){code=error.Code;}
            bool preserved=held.AsSpan().SequenceEqual(renderer.CaptureComposition(frame,"scene").ColorRgba);
            presenter.Dispose();renderer.Dispose();var resources=renderer.Resources();
            File.WriteAllText(Path.Combine(output,"transparent-rejection.txt"),$"code={code}\nimagePreserved={preserved}\nlive={resources.Live}\nallocationBytes={resources.AllocationBytes}\npoisoned={resources.Poisoned}\n");
            if(code is not("MATERIAL_NONFINITE_RESULT" or "PIPELINE_NONFINITE_RESULT: resource=extracted")||!preserved||resources.Live!=0||resources.AllocationBytes!=0||resources.Poisoned)
                throw new InvalidOperationException("TRANSPARENT_CANDIDATE_REJECTION_FAILED");
        }
        File.WriteAllText(Path.Combine(output,"result.txt"),$"presented={result.PresentCount}; oldFramesWhilePreparing={oldFrames}; shader={next.Material.Manifest.CacheKey}\n");
        Console.WriteLine("Real window presented the changed Material shader; old frames="+oldFrames);return 0;
    }
}
#endif
