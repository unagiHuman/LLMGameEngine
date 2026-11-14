#if SHADER_DEVELOPMENT_WORKER
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>One real-window development smoke probe; this does not report latency.</summary>
internal static class ShaderDevelopmentPresentChecks
{
    internal static int Run(string root, string shaders, string output, string worker, bool measure=false, bool failures=false)
    {
        root=Path.GetFullPath(root); shaders=Path.GetFullPath(shaders); output=Path.GetFullPath(output);
        if (Directory.Exists(output) || File.Exists(output)) throw new IOException("SHADER_DEV_OUTPUT_EXISTS");
        Directory.CreateDirectory(output);
        string file=Path.Combine(output,"PostModule.cs");
        string source=File.ReadAllText(Path.Combine(root,"assets/showcase/shader-development/PostModule.cs.txt"));
        File.WriteAllText(file,source);
        using var service=new ShaderDevelopmentReload(file,"PostModule",root,Path.Combine(output,"cook"),Path.Combine(output,"cache"),ShaderDevelopmentKind.Color,worker);
        service.Ready.GetAwaiter().GetResult(); var first=service.RequestAsync(file).GetAwaiter().GetResult();
        if(!first.Prepared || first.Color is null)throw new InvalidOperationException("initial shader preparation failed: "+first.Code);
        ColorPipelinePlan Plan(PostShaderPackage package,bool gain=false)
        {
            var target=new RenderTargetCompositionBuilder(); target.Forward("geometry","scene","camera");
            var values=new Dictionary<string,float[]>();if(gain)values.Add("gain",[.5f]);
            var pass=target.Colors.Shader("shaderDev",target.Colors.SceneColor,package,values);
            return target.Compile(pass,RenderTargetProfile.WindowsLight,
                new RenderDeviceCapabilities("declared probe","1.3",true,true,true,true,true,8,128u*1024*1024,1024,256,"D32_SFLOAT",false),
                [new RenderRequirement("geometry",true,["forward-v1"])]);
        }
        var initialPlan=Plan(first.Color); string passId=initialPlan.Inspect().Single(p=>p.ShaderCacheKey==first.Color.Manifest.CacheKey).Id;
        string S(string name)=>Path.Combine(shaders,name);
        var paths=new ForwardShaderPaths(S("forward.vert.spv"),S("hdr.frag.spv"),S("shadow.vert.spv"),S("ui.vert.spv"),S("ui.frag.spv"),S("forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(1920,1080,1920,1080);
        var effects=new RenderPipelineShaderPaths(S("effects.comp.spv")){ColorPipeline=initialPlan};
        var scene=new RenderSceneBuilder(); const string hash="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        scene.AddMesh(new("mesh",[new(new(-.5f,-.5f,0),Vector3.UnitZ,Vector2.Zero),new(new(.5f,-.5f,0),Vector3.UnitZ,Vector2.UnitX),new(new(0,.5f,0),Vector3.UnitZ,Vector2.UnitY)],[0,1,2],hash,"ShaderDev.Mesh"));
        scene.AddMaterial(new("material",Vector4.One,0,.4f,[255,255,255,255],hash,"ShaderDev.Material"));
        scene.AddCamera("camera",ForwardCamera.Patch);scene.AddInstance("one","mesh","material",Matrix4x4.Identity,1u);
        string stateHash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("{}")));
        var frame=scene.BuildFrame(new("shader-dev",hash,"{}",stateHash,hash,0,1,1),"camera");
        using var window=new ShowcaseWindow();
        using var renderer=ForwardRenderer.CreatePipeline(paths,settings,effects,gpuPresentation:true);
        using var presenter=renderer.CreateWindowPresenter(window.Image);
        presenter.Present(frame,"scene"); renderer.ValidatePipelineFiniteOutputs(S("finite-validation.comp.spv"));
        if(failures)
        {
            presenter.Present(frame,"scene",true);byte[] baseline=presenter.CaptureDiagnosticRgba();
            var records=new List<string>();
            void Test(string label,string text,bool binding)
            {
                File.WriteAllText(file,text);long before=presenter.Observation().PresentCount;var request=service.RequestAsync(file);
                do{ShowcaseWindow.Pump();presenter.Present(frame,"scene");}while(!request.IsCompleted);
                var result=request.GetAwaiter().GetResult();RenderLiveDiagnostic diagnostic;
                if(binding)
                {
                    if(!result.Prepared||result.Color is null)throw new InvalidOperationException("binding fixture did not compile");
                    var changed=Plan(result.Color,true);diagnostic=service.DiagnoseColorRejection(result,initialPlan,changed,passId);
                    try { _=renderer.BeginBackgroundColorShader(changed,S("finite-validation.comp.spv"),passId,result.Color.Manifest.CacheKey);throw new InvalidOperationException("binding change accepted"); }
                    catch(RenderContractException e) when(e.Code==diagnostic.Code) { }
                }
                else
                {
                    if(result.Prepared)throw new InvalidOperationException(label+" unexpectedly compiled");
                    diagnostic=result.Diagnostics.FirstOrDefault(d=>d.File==file&&d.Line>0)??throw new InvalidOperationException(label+" lacks file and line: "+string.Join(" | ",result.Diagnostics.Select(d=>$"{d.Code} {d.File}:{d.Line} {d.Message}")));
                }
                if(diagnostic.File!=file||diagnostic.Line<=0)throw new InvalidOperationException(label+" diagnostic location missing: "+diagnostic);
                var after=presenter.Present(frame,"scene",true);byte[] image=presenter.CaptureDiagnosticRgba();
                if(!baseline.AsSpan().SequenceEqual(image))throw new InvalidOperationException(label+" changed accepted image");
                records.Add($"{label}: code={diagnostic.Code}; file={diagnostic.File}; line={diagnostic.Line}; column={diagnostic.Column}; oldPresents={after.PresentCount-before}; imageEqual=true");
            }
            Test("csharp",source+"\ninvalid C#",false);
            Test("shader",source.Replace("\"color\"","\"unsupportedInput\"",StringComparison.Ordinal),false);
            Test("binding",source.Replace("graph.Constant(.5f)","graph.Uniform<ShaderFloat>(\"gain\")",StringComparison.Ordinal),true);
            File.WriteAllLines(Path.Combine(output,"failure-report.txt"),records);foreach(string record in records)Console.WriteLine(record);
            return 0;
        }
        if (measure)
        {
            string lockFile=Path.Combine(Directory.GetParent(root)!.Parent!.Parent!.FullName,"artifacts/breaker-swash-r4/gpu.lock");
            void PresentOld() { ShowcaseWindow.Pump(); presenter.Present(frame,"scene"); }
            void Measure(string label,string changedSource)
            {
                var before=Sample(); var interval=Stopwatch.StartNew();
                while(interval.ElapsedMilliseconds<1000)PresentOld();
                var after=Sample(); double seconds=interval.Elapsed.TotalSeconds;
                ulong total=(after.Kernel+after.User)-(before.Kernel+before.User),idle=after.Idle-before.Idle;
                double cpu=total==0?0:100.0*(total-idle)/total;
                var heavy=after.Processes.Where(p=>before.Processes.TryGetValue(p.Key,out var previous)&&p.Value.Ticks>=previous.Ticks)
                    .Select(p=>(p.Key,p.Value.Name,Percent:100.0*(p.Value.Ticks-before.Processes[p.Key].Ticks)/TimeSpan.TicksPerSecond/seconds))
                    .Where(p=>p.Percent>5).OrderByDescending(p=>p.Percent).Take(20).ToArray();
                string ReadLock() { using var stream=new FileStream(lockFile,FileMode.Open,FileAccess.Read,FileShare.ReadWrite); using var reader=new StreamReader(stream); return reader.ReadToEnd().Trim(); }
                string lockState=ReadLock();
                if(!lockState.Contains("post-present-measure-v2",StringComparison.Ordinal))throw new InvalidOperationException("GPU_LOCK_NOT_HELD");
                string preflight=$"cpuPercent={cpu:F3}\nheavyCorePercent={string.Join("; ",heavy.Select(p=>$"{p.Name}({p.Key})={p.Percent:F3}"))}\nprocessesInaccessible={before.Inaccessible}/{after.Inaccessible}\nlock={lockState}\nsampledAt={DateTimeOffset.Now:O}\n";
                File.WriteAllText(Path.Combine(output,label+"-preflight.txt"),preflight);
                long start=Stopwatch.GetTimestamp(); int oldFrames=0;
                try
                {
                    File.WriteAllText(file,changedSource); var request=service.RequestAsync(file);
                    while(!request.IsCompleted){PresentOld();oldFrames++;}
                    var next=request.GetAwaiter().GetResult();
                    if(!next.Prepared || next.Color is null)throw new InvalidOperationException("prepare failed: "+next.Code+" "+string.Join(" | ",next.Diagnostics.Select(d=>d.Message)));
                    var staged=renderer.BeginBackgroundColorShader(Plan(next.Color),S("finite-validation.comp.spv"),passId,next.Color.Manifest.CacheKey);
                    while(!staged.Ready.IsCompleted){PresentOld();oldFrames++;}
                    using(var sourceLock=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read))
                    {
                        using var reader=new StreamReader(sourceLock,Encoding.UTF8);
                        if(reader.ReadToEnd()!=changedSource) { renderer.DiscardBackgroundColorShader(staged);throw new InvalidOperationException("SHADER_DEV_SOURCE_CHANGED"); }
                        var applied=renderer.FinishBackgroundColorShader(staged);if(!applied.Applied)throw new InvalidOperationException("candidate rejected: "+applied.Code);
                    }
                    var observation=presenter.Present(frame,"scene");long end=Stopwatch.GetTimestamp();
                    if(ReadLock()!=lockState)throw new InvalidOperationException("GPU_LOCK_CHANGED");
                    string result=$"label={label}\nsaveToFirstPresentMs={Stopwatch.GetElapsedTime(start,end).TotalMilliseconds:F3}\noldPresents={oldFrames}\npresentCount={observation.PresentCount}\nshaderKey={next.Color.Manifest.CacheKey}\ndiskHits={next.Timing.DiskHits}\ncompilerStarts={next.Timing.CompilerStarts}\n";
                    File.WriteAllText(Path.Combine(output,label+"-result.txt"),result);Console.WriteLine(result);
                }
                catch(Exception e){File.WriteAllText(Path.Combine(output,label+"-failed.txt"),e.ToString());throw;}
            }
            int count=Environment.GetEnvironmentVariable("SHADER_DEV_MEASUREMENT_COUNT")=="3"?3:5;
            for(int i=1;i<=count;i++)
            {
                Measure("post-"+i,source.Replace(".5f",$".{50+i}f",StringComparison.Ordinal));
                Measure("revert-"+i,source);
            }
            return 0;
        }
        File.WriteAllText(file,source.Replace(".5f",".8f",StringComparison.Ordinal));
        var prepare=service.RequestAsync(file);int oldFrames=0;
        while(!prepare.IsCompleted){ShowcaseWindow.Pump();presenter.Present(frame,"scene");oldFrames++;}
        var next=prepare.GetAwaiter().GetResult();if(!next.Prepared || next.Color is null)throw new InvalidOperationException("changed shader preparation failed: "+next.Code);
        var staged=renderer.BeginBackgroundColorShader(Plan(next.Color),S("finite-validation.comp.spv"),passId,next.Color.Manifest.CacheKey);
        while(!staged.Ready.IsCompleted){ShowcaseWindow.Pump();presenter.Present(frame,"scene");oldFrames++;}
        var applied=renderer.FinishBackgroundColorShader(staged);if(!applied.Applied)throw new InvalidOperationException("candidate rejected: "+applied.Code);
        var present=presenter.Present(frame,"scene");
        File.WriteAllText(Path.Combine(output,"result.txt"),$"presented={present.PresentCount}; oldFramesWhilePreparing={oldFrames}; shader={next.Color.Manifest.CacheKey}\n");
        Console.WriteLine("Real window presented the changed Color shader; old frames="+oldFrames); return 0;
    }

    private sealed record CpuProcess(string Name,long Ticks);
    private sealed record CpuSnapshot(ulong Idle,ulong Kernel,ulong User,Dictionary<int,CpuProcess> Processes,int Inaccessible);
    [DllImport("kernel32.dll",SetLastError=true)]
    private static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
    private static CpuSnapshot Sample()
    {
        if(!GetSystemTimes(out ulong idle,out ulong kernel,out ulong user))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        var processes=new Dictionary<int,CpuProcess>(); int inaccessible=0;
        foreach(var p in Process.GetProcesses())
        {
            using(p) { try { processes[p.Id]=new(p.ProcessName,p.TotalProcessorTime.Ticks); } catch(System.ComponentModel.Win32Exception) { inaccessible++; } catch(InvalidOperationException) { inaccessible++; } catch(NotSupportedException) { inaccessible++; } }
        }
        return new(idle,kernel,user,processes,inaccessible);
    }
}
#endif
