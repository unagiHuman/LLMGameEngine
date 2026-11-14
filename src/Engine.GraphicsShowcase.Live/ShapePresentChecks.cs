#if SHADER_DEVELOPMENT_WORKER
using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

// Dedicated real-window measurement. Each run owns a new source, Cook/cache and
// output directory; first-Present capture overhead is included in the recorded time.
internal static class ShapePresentChecks
{
    internal static int Run(string root,string shaders,string output,string worker,string mode)
    {
        if(mode is not("storage" or "history"))throw new ArgumentException("shape mode");
        root=Path.GetFullPath(root);shaders=Path.GetFullPath(shaders);output=Path.GetFullPath(output);
        if(Directory.Exists(output)||File.Exists(output))throw new IOException("SHADER_DEV_OUTPUT_EXISTS");Directory.CreateDirectory(output);
        string source=File.ReadAllText(Path.Combine(root,"assets/showcase/shader-development/PostModule.cs.txt"));
        const string original="return graph.Build(\"shaderDevExample\", graph.Scale(color, graph.Constant(.5f)));";
        const string replacement="""
            var uv = graph.Input<ShaderFloat2>("uv");
            var previous = graph.Sample(graph.ColorBuffer("previous"), uv, graph.Constant(0f));
            var seed = graph.Sample(graph.StorageBuffer("seed"), uv, graph.Constant(0f));
            return graph.Build("shaderDevExample", graph.Add(graph.Add(graph.Scale(color, graph.Constant(.5f)), graph.Scale(previous, graph.Constant(.1f))), graph.Scale(seed, graph.Constant(.1f))));
            """;
        source=source.Replace(original,replacement,StringComparison.Ordinal);
        if(!source.Contains("graph.ColorBuffer(\"previous\")",StringComparison.Ordinal))throw new InvalidOperationException("shape source fixture mismatch");
        string file=Path.Combine(output,"PostModule.cs");File.WriteAllText(file,source);
        using var service=new ShaderDevelopmentReload(file,"PostModule",root,Path.Combine(output,"cook"),Path.Combine(output,"cache"),ShaderDevelopmentKind.Color,worker);
        service.Ready.GetAwaiter().GetResult();var first=service.RequestAsync(file).GetAwaiter().GetResult();
        if(!first.Prepared||first.Color is null)throw new InvalidOperationException("initial shape shader: "+first.Code);
        using var setupCook=new ShaderDevelopmentCooker(root,Path.Combine(output,"setup-cook"));
        var seedGraph=new ShaderGraphBuilder();var seedProgram=seedGraph.Build("shapeSeed",seedGraph.Constant(new Vector4(.1f,.2f,.3f,1)));
        var seedPackage=setupCook.Cook(seedProgram,RenderShaderKind.Compute).Package;
        ColorPipelinePlan Plan(PostShaderPackage package,int size)
        {
            var target=new RenderTargetCompositionBuilder();target.Forward("geometry","scene","camera");var b=target.Colors;
            int seedSize=mode=="storage"?size:16,historySize=mode=="history"?size:16;
            var seed=b.StorageBuffer("shape-seed",new(seedSize,seedSize));b.Compute("shape-seed",seedPackage,seed);
            var historySource=b.StorageBuffer("shape-history-source",new(historySize,historySize));b.Compute("shape-history-source",seedPackage,historySource);
            var history=b.History("shape-history",new RenderBufferExtent(historySize,historySize),ShaderSemantic.LinearColor,new Vector4(.125f,.25f,.5f,1));
            b.StoreColorHistory(history,historySource,ShaderSemantic.LinearColor);
            var color=b.Shader("shape-color",b.SceneColor,package,samples:new Dictionary<string,ColorSampleBinding>
                {{"previous",ColorSampleBinding.History(history,TextureFilter.Nearest)},{"seed",ColorSampleBinding.Buffer(seed,TextureFilter.Nearest)}});
            return target.Compile(color,RenderTargetProfile.WindowsLight,
                new RenderDeviceCapabilities("declared probe","1.3",true,true,true,true,true,8,128u*1024*1024,1024,256,"D32_SFLOAT",false),
                [new RenderRequirement("geometry",true,["forward-v1"])]);
        }
        string S(string name)=>Path.Combine(shaders,name);
        var paths=new ForwardShaderPaths(S("forward.vert.spv"),S("hdr.frag.spv"),S("shadow.vert.spv"),S("ui.vert.spv"),S("ui.frag.spv"),S("forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(1920,1080,1920,1080);var effects=new RenderPipelineShaderPaths(S("effects.comp.spv")){ColorPipeline=Plan(first.Color,16)};
        var scene=new RenderSceneBuilder();const string hash="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        scene.AddMesh(new("mesh",[new(new(-.5f,-.5f,0),Vector3.UnitZ,Vector2.Zero),new(new(.5f,-.5f,0),Vector3.UnitZ,Vector2.UnitX),new(new(0,.5f,0),Vector3.UnitZ,Vector2.UnitY)],[0,1,2],hash,"ShaderDev.Mesh"));
        scene.AddMaterial(new("material",Vector4.One,0,.4f,[255,255,255,255],hash,"ShaderDev.Material"));
        scene.AddCamera("camera",ForwardCamera.Patch);scene.AddInstance("one","mesh","material",Matrix4x4.Identity,1u);
        string stateHash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("{}")));
        var frame=scene.BuildFrame(new("shader-dev",hash,"{}",stateHash,hash,0,1,1),"camera");
        string lockFile=Path.Combine(Directory.GetParent(root)!.Parent!.Parent!.FullName,"artifacts/breaker-swash-r4/gpu.lock");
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
        using var window=new ShowcaseWindow();using var renderer=ForwardRenderer.CreatePipeline(paths,settings,effects,gpuPresentation:true);
        using var presenter=renderer.CreateWindowPresenter(window.Image);
        void PresentOld(){ShowcaseWindow.Pump();presenter.Present(frame,"scene");}
        PresentOld();renderer.ValidatePipelineFiniteOutputs(S("finite-validation.comp.spv"));
        for(int i=1;i<=3;i++)
        {
            string label=mode+"-"+i;var sampleStart=new ProcessStartInfo("pwsh"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            sampleStart.ArgumentList.Add("-NoProfile");sampleStart.ArgumentList.Add("-Command");sampleStart.ArgumentList.Add(sampleScript);
            using var sample=Process.Start(sampleStart)??throw new IOException("CPU_SAMPLE_START");var stdout=sample.StandardOutput.ReadToEndAsync();var stderr=sample.StandardError.ReadToEndAsync();
            while(!sample.HasExited)PresentOld();string load=stdout.GetAwaiter().GetResult(),errors=stderr.GetAwaiter().GetResult();
            if(sample.ExitCode!=0)throw new IOException("CPU_SAMPLE_FAILED: "+errors);
            string lockState=ReadLock();if(!lockState.Contains("shape-present-v1",StringComparison.Ordinal))throw new InvalidOperationException("GPU_LOCK_NOT_HELD");
            File.WriteAllText(Path.Combine(output,label+"-preflight.txt"),load+"counterStderr="+errors+"\nlock="+lockState+"\nsampledAt="+DateTimeOffset.Now.ToString("O")+"\n");
            string changed=source.Replace("graph.Constant(.5f)",$"graph.Constant(.{50+i}f)",StringComparison.Ordinal);int size=i%2==1?32:16;
            long started=Stopwatch.GetTimestamp();int oldFrames=0;
            try
            {
                File.WriteAllText(file,changed);var request=service.RequestAsync(file);while(!request.IsCompleted){PresentOld();oldFrames++;}
                var next=request.GetAwaiter().GetResult();if(!next.Prepared||next.Color is null)throw new InvalidOperationException("shape prepare: "+next.Code);
                var candidate=Plan(next.Color,size);var ticket=renderer.BeginBackgroundColorShader(candidate,S("finite-validation.comp.spv"),"user-shape-color",next.Color.Manifest.CacheKey);
                while(!ticket.Ready.IsCompleted){PresentOld();oldFrames++;}
                using var fileLock=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);using var reader=new StreamReader(fileLock,Encoding.UTF8);
                if(reader.ReadToEnd()!=changed){renderer.DiscardBackgroundColorShader(ticket);throw new InvalidOperationException("SHADER_DEV_SOURCE_CHANGED");}
                var oldHistory=renderer.InspectColorHistory();var applied=renderer.FinishBackgroundColorShader(ticket);
                if(!applied.Applied||applied.HistoryDisposition!="reset"||applied.ResetHistories.Length!=1)throw new InvalidOperationException("shape exchange: "+applied.Code);
                var reset=renderer.InspectColorHistory();if(reset.Length!=1||reset[0].Valid||reset[0].Generation!=oldHistory[0].Generation+1)throw new InvalidOperationException("shape History reset receipt");
                var presented=presenter.Present(frame,"scene",true);long ended=Stopwatch.GetTimestamp();var changedImage=presenter.CaptureDiagnosticRgba();
                if(ReadLock()!=lockState)throw new InvalidOperationException("GPU_LOCK_CHANGED");
                using var normalCook=new ShaderDevelopmentCooker(root,Path.Combine(output,"normal-cook-"+i));
                var normal=normalCook.Cook(next.Color.Program,RenderShaderKind.Color).Package;
                using var cold=ForwardRenderer.CreatePipeline(paths,settings,effects with{ColorPipeline=Plan(normal,size)},gpuPresentation:true);
                byte[] expected=cold.CaptureComposition(frame,"scene").ColorRgba;
                bool equal=changedImage.AsSpan().SequenceEqual(expected);
                string data=$"mode={mode}\nsize={size}\nsaveToFirstPresentMs={Stopwatch.GetElapsedTime(started,ended).TotalMilliseconds:F3}\noldPresents={oldFrames}\npresentCount={presented.PresentCount}\ndevice={renderer.DeviceInfo.Name}\nhistory={applied.HistoryDisposition}\nresetHistories={string.Join(',',applied.ResetHistories)}\nrecreated={string.Join(',',applied.RecreatedResources)}\nvalidated={string.Join(',',applied.ValidatedResources)}\npreparationMs={applied.PreparationMilliseconds:F3}\nvalidationMs={applied.ValidationMilliseconds:F3}\ncommitMs={applied.CommitMilliseconds:F3}\nhostMappedBytes={applied.HostMappedBytes}\nimageEqual={equal}\nimageSha256={Convert.ToHexStringLower(SHA256.HashData(changedImage))}\ncoldSha256={Convert.ToHexStringLower(SHA256.HashData(expected))}\n";
                File.WriteAllText(Path.Combine(output,label+"-result.txt"),data);Console.WriteLine(data);
                if(!equal)throw new InvalidOperationException("shape first image differs from normal cold Cook");
                cold.Dispose();var coldResources=cold.Resources();if(coldResources.Live!=0||coldResources.AllocationBytes!=0)throw new InvalidOperationException("shape cold resource leak");
            }
            catch(Exception error){File.WriteAllText(Path.Combine(output,label+"-failed.txt"),error.ToString());throw;}
        }
        presenter.Dispose();renderer.Dispose();var final=renderer.Resources();
        File.WriteAllText(Path.Combine(output,"teardown.txt"),$"live={final.Live}\nallocationBytes={final.AllocationBytes}\npoisoned={final.Poisoned}\n");
        if(final.Live!=0||final.AllocationBytes!=0||final.Poisoned)throw new InvalidOperationException("shape renderer resource leak");
        return 0;
    }
}
#endif
