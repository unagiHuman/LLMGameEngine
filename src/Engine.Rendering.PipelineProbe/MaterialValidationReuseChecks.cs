using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    // Reflection observes private optimization work only; it does not widen the production API.
    private static long MaterialValidationCount(ForwardRenderer renderer,string name)
        =>(long)(typeof(ForwardRenderer).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(renderer)!);
    private static int MaterialValidationProofCount(ForwardRenderer renderer)
        =>((IDictionary)typeof(ForwardRenderer).GetField("_materialValidationProofs",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(renderer)!).Count;
    private static ShaderProgram MaterialValidationProgram()
    {
        var g=new ShaderGraphBuilder();var uv=g.Input<ShaderFloat2>("uv");var gain=g.Uniform<ShaderFloat>("gain");
        var image=g.Sample(g.Texture2D("image"),uv,g.Constant(0f));
        var data=g.Sample(g.Texture2D("normalData",ShaderSemantic.None),uv,g.Constant(0f));
        var geometric=g.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal);
        var normal=MaterialNormalMapping.ToWorld(g,MaterialNormalMapping.Decode(g,data,g.Constant(1f)),geometric);
        var environment=g.SampleCube(g.TextureCube("environment"),geometric,g.Constant(0f));
        var emission=g.Scale(g.Add(g.Rgb(image),g.Rgb(environment)),gain);
        return g.BuildSurface("validationSurface",new(g.Constant(Vector4.One,ShaderSemantic.LinearColor),g.Constant(0f),g.Constant(.5f),emission,normal));
    }
    [DynamicDependency("_materialBindingValidationRuns",typeof(ForwardRenderer))]
    [DynamicDependency("_materialBindingValidationReuses",typeof(ForwardRenderer))]
    [DynamicDependency("_materialBackendValidationRuns",typeof(ForwardRenderer))]
    [DynamicDependency("_materialBackendValidationReuses",typeof(ForwardRenderer))]
    [DynamicDependency("_materialValidationProofs",typeof(ForwardRenderer))]
    internal static int MaterialValidationReuseRun(string[] args)
    {
        var options=new Dictionary<string,string>();
        for(int i=0;i<args.Length;i++)if(i+1>=args.Length||args[i] is not("--engine-root" or "--shaders" or "--output")||!options.TryAdd(args[i],args[++i]))return 2;
        if(!options.ContainsKey("--engine-root")||!options.ContainsKey("--shaders")||!options.ContainsKey("--output"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        const string variable="ENGINE_RENDER_LEGACY_MATERIAL_VALIDATION",cpuVariable="ENGINE_RENDER_LEGACY_CPU_PREPARATION";
        string? previous=Environment.GetEnvironmentVariable(variable),previousCpu=Environment.GetEnvironmentVariable(cpuVariable);
        try
        {
            Environment.SetEnvironmentVariable(cpuVariable,null);
            var package=CookSurface(options["--engine-root"],output,"validation-bound",MaterialValidationProgram());
            var fallback=CookSurface(options["--engine-root"],output,"validation-default",MaterialShaderAuthoring.SurfaceFragment());
            var image=ProgramTexture(TextureColorSpace.Srgb,100,80,60,2,2,false);
            var normal=ProgramTexture(TextureColorSpace.Data,128,128,255,2,2,false);
            var cube=new TextureCubeAsset(1,Enumerable.Range(0,6).Select(_=>new float[]{.03f,.02f,.01f,1}).ToArray());
            MaterialProgramBinding Binding(float gain=.3f)=>new("validation",new Dictionary<string,float[]>{{"gain",[gain]}},
                new Dictionary<string,Texture2DAsset>{{"image",image},{"normalData",normal}},cubes:new Dictionary<string,TextureCubeAsset>{{"environment",cube}});
            var binding=Binding();var uniforms=binding.Uniforms;uniforms["gain"][0]=float.NaN;
            SurfaceReject("material-validation-nan-owned-boundary",()=>binding.WithUniforms(uniforms),"MATERIAL_UNIFORM_VALUE");
            Check("material-validation-immutable-values",binding.Uniforms["gain"][0]==.3f,"Returned uniform copies cannot alter the exact immutable binding proof.");
            var library=new MaterialProgramLibrary(new Dictionary<string,MaterialShaderPackage>{{"validation",package}});
            string shaders=Path.GetFullPath(options["--shaders"]);
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json")){MaterialPackage=fallback,MaterialPrograms=library};
            var settings=new RenderPipelineSettings(64,40,64,40);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
            var baseline=new List<(byte[] Color,byte[] Hdr)>();
            foreach(bool legacy in new[]{true,false})
            {
                Environment.SetEnvironmentVariable(variable,legacy?"1":null);
                using var renderer=new ForwardRenderer(paths,settings,effects);report.Device=renderer.DeviceInfo;
                try
                {
                    var input=MaterialProgramScene(report.BuildHash,binding,binding);
                    for(int stage=0;stage<5;stage++)
                    {
                        input=input with{Binding=input.Binding with{Tick=stage}};
                        if(stage==2)input.Scene.Materials[0]=input.Scene.Materials[0] with{ProgramBinding=Binding()};
                        if(stage==3)input.Scene.Materials[0]=input.Scene.Materials[0] with{ProgramBinding=Binding(.6f)};
                        if(stage==4){var vertex=input.Scene.Meshes[0].Vertices[0];vertex.Position.X+=.04f;input.Scene.Meshes[0].Vertices[0]=vertex;}
                        long runs=MaterialValidationCount(renderer,"_materialBindingValidationRuns"),reuses=MaterialValidationCount(renderer,"_materialBindingValidationReuses"),
                            backendRuns=MaterialValidationCount(renderer,"_materialBackendValidationRuns"),backendReuses=MaterialValidationCount(renderer,"_materialBackendValidationReuses");
                        var frame=renderer.DrawPipeline(input);
                        long full=legacy||stage==0?2:stage is 2 or 3?1:0,reuse=2-full;
                        Check("material-validation-work-"+legacy+"-"+stage,MaterialValidationCount(renderer,"_materialBindingValidationRuns")-runs==full
                            &&MaterialValidationCount(renderer,"_materialBackendValidationRuns")-backendRuns==full
                            &&MaterialValidationCount(renderer,"_materialBindingValidationReuses")-reuses==reuse
                            &&MaterialValidationCount(renderer,"_materialBackendValidationReuses")-backendReuses==reuse,
                            "Cold and new immutable references receive full checks; only exact unchanged program/binding references reuse immutable validation, including texture and cube backend checks.");
                        Check("material-validation-normal-zero-"+legacy+"-"+stage,frame.ColorRgba.Length==0&&renderer.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Ordinary Draw transfers no images.");
                        var capture=renderer.CapturePipeline(input);byte[] hdr=MemoryMarshal.AsBytes(renderer.ReadPipelineTensor("extracted").AsSpan()).ToArray();
                        if(legacy)baseline.Add((capture.ColorRgba,hdr));
                        else Check("material-validation-all-bits-"+stage,capture.ColorRgba.AsSpan().SequenceEqual(baseline[stage].Color)&&hdr.AsSpan().SequenceEqual(baseline[stage].Hdr),"Same Product old/new validation paths preserve all captured Color and linear HDR bits, including changed uniforms and caller-mutated mesh bytes.");
                    }
                    Check("material-validation-bound-"+legacy,MaterialValidationProofCount(renderer)==(legacy?0:2),"Proofs are owner-local and bounded by current material IDs; legacy comparison records no proof.");
                    var acceptedColor=renderer.CapturePipeline(input).ColorRgba;var acceptedHdr=MemoryMarshal.AsBytes(renderer.ReadPipelineTensor("extracted").AsSpan()).ToArray();
                    var wrongTextures=binding.Textures.ToDictionary(p=>p.Key,p=>p.Value);wrongTextures["image"]=normal;
                    var wrongBinding=new MaterialProgramBinding("validation",binding.Uniforms,wrongTextures,cubes:binding.Cubes);
                    var missingUniform=new MaterialProgramBinding("validation",textures:binding.Textures,cubes:binding.Cubes);
                    var large=ProgramTexture(TextureColorSpace.Srgb,100,80,60,1024,1024,false);
                    var largeBinding=new MaterialProgramBinding("validation",binding.Uniforms,new Dictionary<string,Texture2DAsset>{{"image",large},{"normalData",normal}},cubes:binding.Cubes);
                    foreach(string kind in new[]{"texture-meaning","uniform-missing","mutable-uv","budget","base-texture"})
                    {
                        var bad=input with{Scene=input.Scene with{Meshes=input.Scene.Meshes.Select(m=>m with{Vertices=m.Vertices.ToArray(),Indices=m.Indices.ToArray()}).ToArray(),Materials=input.Scene.Materials.ToArray()}};
                        string code;
                        if(kind=="texture-meaning"){bad.Scene.Materials[0]=bad.Scene.Materials[0] with{ProgramBinding=wrongBinding};code="MATERIAL_TEXTURE_COLOR_SPACE";}
                        else if(kind=="uniform-missing"){bad.Scene.Materials[0]=bad.Scene.Materials[0] with{ProgramBinding=missingUniform};code="MATERIAL_UNIFORM_BINDING";}
                        else if(kind=="mutable-uv"){for(int v=0;v<bad.Scene.Meshes[0].Vertices.Length;v++){var vertex=bad.Scene.Meshes[0].Vertices[v];vertex.Uv=Vector2.Zero;bad.Scene.Meshes[0].Vertices[v]=vertex;}code="MATERIAL_TANGENT_UV_DEGENERATE";}
                        else if(kind=="base-texture"){bad.Scene.Materials[0]=bad.Scene.Materials[0] with{BaseTexture=normal};code="MATERIAL_TEXTURE_COLOR";}
                        else
                        {
                            bad=bad with{Scene=bad.Scene with{Materials=Enumerable.Range(0,17).Select(i=>bad.Scene.Materials[0] with{Id="budget"+i,ProgramBinding=largeBinding}).ToArray(),
                                Instances=Enumerable.Range(0,17).Select(i=>bad.Scene.Instances[0] with{ObjectId=(uint)(500+i),MaterialIndex=i,SourceEntityId="budget/"+i}).ToArray()}};
                            code="MATERIAL_PROGRAM_TEXTURE_BUDGET";
                        }
                        var held=renderer.Resources();SurfaceReject("material-validation-reject-"+legacy+"-"+kind,()=>renderer.DrawPipeline(bad),code);
                        var after=renderer.Resources();var hdr=MemoryMarshal.AsBytes(renderer.ReadPipelineTensor("extracted").AsSpan()).ToArray();
                        Check("material-validation-retain-"+legacy+"-"+kind,after.Created==held.Created&&after.Destroyed==held.Destroyed&&after.SubmittedSerial==held.SubmittedSerial
                            &&after.CompletedSerial==held.CompletedSerial&&hdr.AsSpan().SequenceEqual(acceptedHdr),"Rejected current binding, budget and mutable input preserve completed HDR and native state before any GPU submission.");
                    }
                    Check("material-validation-held-color-"+legacy,renderer.CapturePipeline(input).ColorRgba.AsSpan().SequenceEqual(acceptedColor),"Rejected inputs preserve the selected image and a following valid Draw remains exact.");
                    long priorRuns=MaterialValidationCount(renderer,"_materialBindingValidationRuns"),priorReuses=MaterialValidationCount(renderer,"_materialBindingValidationReuses");
                    Environment.SetEnvironmentVariable(variable,legacy?null:"1");_=renderer.DrawPipeline(input);
                    Check("material-validation-constructor-mode-"+legacy,legacy?MaterialValidationCount(renderer,"_materialBindingValidationRuns")>priorRuns:MaterialValidationCount(renderer,"_materialBindingValidationReuses")>priorReuses,"The comparison mode is fixed when each owner is constructed.");
                }
                finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
            }
            Environment.SetEnvironmentVariable(variable,null);
            using(var session=new PipelineDevelopmentSession(paths,settings,effects))
            {
                var input=MaterialProgramScene(report.BuildHash,binding,binding);var held=session.Capture(input);
                var failed=MaterialProgramScene(report.BuildHash,Binding(-1),binding);
                var rejection=session.TryApplyPrograms(1,library,settings,effects,failed);
                Check("material-validation-failed-gpu-candidate",!rejection.Applied&&rejection.Revision==1&&rejection.Code=="MATERIAL_NONFINITE_RESULT"
                    &&rejection.CandidateTeardown is{Live:0,AllocationBytes:0}&&session.Capture(input).ColorRgba.AsSpan().SequenceEqual(held.ColorRgba),"An immutable binding proof cannot certify shader output: a finite negative-emission GPU candidate is rejected and the previous accepted renderer remains selected.");
                if(rejection.CandidateTeardown is{} teardown)report.Teardowns.Add(teardown);session.Dispose();report.Teardowns.Add(session.Resources());
            }
            Check("material-validation-reclaimed",report.Teardowns.All(r=>r.Created==r.Destroyed&&r.Live==0&&r.AllocationBytes==0),"Comparison owners and rejected GPU candidate reclaim all tracked native resources.");
            report.Status="passed";report.GpuStatus="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        finally{Environment.SetEnvironmentVariable(variable,previous);Environment.SetEnvironmentVariable(cpuVariable,previousCpu);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }
}
