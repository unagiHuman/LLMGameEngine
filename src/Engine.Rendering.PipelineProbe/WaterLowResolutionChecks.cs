using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int WaterLowResolutionRun(string[] args)
    {
        if(args.Length!=3)return 2;
        string root=Path.GetFullPath(args[0]),shaders=Path.GetFullPath(args[1]),output=Path.GetFullPath(args[2]);
        if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll")));
        try{using var cooker=new ShaderDevelopmentCooker(root,Path.Combine(output,"cook"));WaterLowResolutionGpuChecks(cooker,shaders,output,report);report.Status="passed";report.GpuStatus="passed";}
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        return report.Status=="passed"?0:1;
    }
    // Actual compute/restore/pixel witness: all combinations use the same scene, camera and depth guide.
    private static void WaterLowResolutionGpuChecks(ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(OceanWidth,OceanHeight,OceanWidth,OceanHeight);
        var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var job=new RenderAuthoringJob(cooker);var fft=WaterFft();var scene=WaterScene(report.BuildHash,fft);var input=scene.ToForwardFrameInput();
        var lighting=WaterBaseLighting("lowWaterLighting");var background=WaterBaseLighting("lowWaterBackground");
        var configurations=new[]
        {
            new WaterSurfaceOptions(),
            new WaterSurfaceOptions{ReflectionResolution=WaterPassResolution.Half},
            new WaterSurfaceOptions{ReflectionResolution=WaterPassResolution.Half,ColourResolution=WaterPassResolution.Half},
            new WaterSurfaceOptions{ReflectionResolution=WaterPassResolution.Half,ColourResolution=WaterPassResolution.Half,SignalResolution=WaterPassResolution.Half}
        };
        using var session=job.CreateSession(paths,settings,effects);
        try
        {
            byte[]? full=null;float[]? fullSignal=null;float[]? fullHdr=null;
            for(int index=0;index<configurations.Length;index++)
            {
                var selected=configurations[index];WaterSurfaceComposition? water=null;RenderStorageBuffer? hdr=null;
                var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>
                {
                    c.Resources.UseResourceProfile(RenderResourceProfile.Extended);fft.Compose(c,"fft","water");
                    var view=c.Deferred("waterGeometry","world","view",lighting,guideStorage:RenderDeferredGuideStorage.GBufferImage,
                        layers:[new("background",RenderSceneSelection.Exclude(1),background)]);
                    water=WaterSurfaceAuthoring.BuildAuthoredShared(c,view,view.Layers["background"],"water",new(),
                        (b,p,n)=>new(n,b.Graph.Constant(.1f)),shared=>
                        {
                            var b=shared.CreateReflectionShader("water-reflection");var g=b.Graph;
                            var uv=g.Input<ShaderFloat2>("uv");var n=shared.Sample(b,uv).Normal;
                            var amount=g.Max(g.Dot(n,g.Constant(Vector3.UnitY,ShaderSemantic.WorldNormal)),g.Constant(0f));
                            var rgb=g.Scale(g.Constant(new Vector3(.8f,.9f,1.2f),ShaderSemantic.LinearColor),amount);
                            return shared.BuildReflection("water-reflection",view.Color,b,"waterLowTestReflection",g.Compose(rgb,g.Constant(1f)));
                        },signalLifetime:RenderResourceLifetime.Retained,options:selected);
                    // Capture the water result before downstream tone/FXAA, which can
                    // legitimately change neighbouring non-water display pixels.
                    var captureBuilder=new RenderShaderBuilder(RenderShaderKind.Compute);var cg=captureBuilder.Graph;
                    var cp=cg.Input<ShaderFloat2>("uv");var sample=cg.Sample(captureBuilder.Color("waterResult",water.Color,TextureFilter.Nearest),cp,cg.Constant(0f));
                    cg.RegisterNative(new("captureWater",ShaderValueType.Float4,ShaderSemantic.None,[new("c",ShaderValueType.Float4,ShaderSemantic.LinearColor)],"c",[ShaderStage.Compute],["float32"]));
                    hdr=c.Resources.StorageBuffer("water-hdr-witness",RenderBufferExtent.Render);
                    c.Compute("water-hdr-witness",hdr,captureBuilder.Build("waterHdrWitness",cg.Call<ShaderFloat4>("captureWater",null,ShaderValue.From(sample))));
                    // The lens consumes unit-alpha HDR and rejects invalid values.
                    // Exercise it on frame zero, including Half colour reconstruction.
                    return LensPsfAuthoring.Build(c,"water-lowres-lens",water.Color,
                        LensPsfKernel.FromPupil(LensPsfQuality.Low),new());
                },RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(applied,report);
                Check("water-lowres-apply-"+index,applied.Applied,string.Join(";",applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                var active=water!;var capture=session.Capture(input);SaveCompositionCapture("water-lowres-"+index,capture,report,output);
                var values=session.ReadPipelineTensor(active.Signal.ResourceId);
                var hdrValues=session.ReadPipelineTensor(hdr!.ResourceId);
                Check("water-lowres-colour-finite-alpha-"+index,
                    hdrValues.All(float.IsFinite)&&hdrValues.Where((_,i)=>i%4==3).All(x=>x>=0&&x<=1),
                    "Frame-zero reconstructed HDR is finite and its alpha stays in [0,1], including before the validating lens.");
                var saved=job.SaveCurrent(session);var package=DevelopmentPipelinePackage.Load(saved);var buffers=package.ColorPipeline!.InspectBuffers();
                bool HasHalf(string id)=>buffers.Any(x=>x.Id==id&&x.Extent.RelativeLevel==1);
                Check("water-lowres-inspect-"+index,
                    HasHalf("water-signal-half")== (selected.SignalResolution==WaterPassResolution.Half)
                    && HasHalf("water-colour-half")== (selected.ColourResolution==WaterPassResolution.Half)
                    && HasHalf("water-reflection-half")== (selected.ReflectionResolution==WaterPassResolution.Half),
                    "Saved pipeline inspection exposes the selected half-resolution buffers and their relative level.");
                if(index==3)
                {
                    using var cold=package.CreateRenderer();
                    try
                    {
                        var restored=cold.CaptureComposition(scene,"world");
                        Check("water-lowres-cold-exact",restored.ColorRgba.SequenceEqual(capture.ColorRgba),"Half passes survive a compiler-free saved pipeline reload with exact pixels.");
                    }
                    finally{cold.Dispose();report.Teardowns.Add(cold.Resources());}
                }
                Check("water-lowres-finite-"+index,values.All(float.IsFinite)&&values.Where((_,i)=>i%4==3).All(x=>x>=0&&x<=1),"Full-size reconstructed optical values are finite and foam remains in range.");
                if(index==0){full=capture.ColorRgba;fullSignal=values.ToArray();fullHdr=hdrValues;}
                else
                {
                    int changed=Enumerable.Range(0,capture.ColorRgba.Length/4).Count(i=>!capture.ColorRgba.AsSpan(i*4,4).SequenceEqual(full!.AsSpan(i*4,4)));
                    int outside=Enumerable.Range(0,hdrValues.Length/4).Count(i=>fullSignal![4*i]<-.5f&&!hdrValues.AsSpan(i*4,4).SequenceEqual(fullHdr!.AsSpan(i*4,4)));
                    Check("water-lowres-difference-"+index,true,$"Changed pixels={changed}; inspect saved native images for edge and thin-foam quality.");
                    Check("water-lowres-nonwater-preserved-"+index,outside==0,$"Pre-tone HDR pixels outside the Full optical water mask changed={outside}.");
                }
                bool rejected=false;try{active.WithOptions(selected with{SignalResolution=selected.SignalResolution==WaterPassResolution.Full?WaterPassResolution.Half:WaterPassResolution.Full});}catch(RenderContractException e){rejected=e.Message.Contains("WATER_RESOLUTION_REQUIRES_REBUILD",StringComparison.Ordinal);}
                Check("water-lowres-structural-update-"+index,rejected,"Resolution changes require a new candidate.");
                if(index==3)
                {
                    var next=active.WithOptions(selected with{FoamStrength=0});
                    job.SetParameters(session,session.Revision,active.SignalPassId,next.Signal);
                    job.SetParameters(session,session.Revision,active.CompositePassId,next.Composite);
                    _=session.Capture(input);
                    Check("water-lowres-value-update",session.ReadPipelineTensor(active.Signal.ResourceId).Where((_,i)=>i%4==3).All(x=>x==0),"Value changes still reach the Half signal without rebuilding.");
                    long revision=session.Revision;var accepted=job.SaveCurrent(session);
                    var unsupported=job.TryApply(session,revision,scene,"world",settings,effects,c=>
                    {
                        c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
                        var view=c.Deferred("waterGeometry","world","view",lighting,guideStorage:RenderDeferredGuideStorage.GBufferImage,
                            layers:[new("background",RenderSceneSelection.Exclude(1),background)]);
                        return WaterSurfaceAuthoring.Build(c,view,view.Layers["background"],"water",selected).Color;
                    },RenderTargetProfile.WindowsDeferred);
                    AtmosphereTeardowns(unsupported,report);
                    Check("water-lowres-reflection-factory-required",!unsupported.Applied&&unsupported.Diagnostics.Any(d=>d.Code=="WATER_LOW_RESOLUTION_REFLECTION_FACTORY_REQUIRED")
                        &&session.Revision==revision&&job.SaveCurrent(session).SequenceEqual(accepted),"An unsupported Half reflection is diagnosed and the accepted candidate is retained.");
                }
            }
            // The real coastal scene supplies authored foam, scattering and transmission.
            // Exercise both the foam-only and combined eager radiance guards on Half colour.
            RenderAuthoringApplyResult ApplyRadiance(bool combined,int invalid)
                =>job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>
                {
                    c.Resources.UseResourceProfile(RenderResourceProfile.Extended);fft.Compose(c,"fft","water");
                    var view=c.Deferred("waterGeometry","world","view",lighting,guideStorage:RenderDeferredGuideStorage.GBufferImage,
                        layers:[new("background",RenderSceneSelection.Exclude(1),background)]);
                    var appearance=new WaterSurfaceAppearance
                    {
                        FoamRadiance=(b,p,n,f)=>b.Graph.Constant(invalid==1?new Vector3(-1,0,0):new Vector3(.8f),ShaderSemantic.LinearColor),
                        ScatteringRadiance=combined?(b,p,n,i)=>b.Graph.Constant(new Vector3(.1f,.2f,.3f),ShaderSemantic.LinearColor):null,
                        TransmissionRadiance=combined?(b,p,n,i)=>b.Graph.Constant(new Vector3(.05f),ShaderSemantic.LinearColor):null,
                        RefractedFallbackOpticalPath=combined?(b,p,i,n,r,m)=>b.Graph.Constant(invalid==2?-1f:1f):null,
                        FallbackRadiance=combined?(b,p,i)=>b.Graph.Constant(invalid==3?new Vector4(-1,0,0,1):new Vector4(.1f,.2f,.3f,1),ShaderSemantic.LinearColor):null,
                        RefractionDonorConfidence=combined?(b,p,r,path)=>b.Graph.Constant(invalid==4?-1f:.8f):null,
                        RefractionDonorSurfaceConfidence=combined?(b,donor)=>b.Graph.Constant(invalid==5?-1f:.8f):null
                    };
                    return WaterSurfaceAuthoring.BuildAuthoredShared(c,view,view.Layers["background"],"water",appearance,
                        (b,p,n)=>new(n,b.Graph.Constant(.1f)),shared=>
                        {
                            var b=shared.CreateReflectionShader("water-reflection");var g=b.Graph;
                            var rgba=g.Constant(new Vector4(.1f,.2f,.3f,1),ShaderSemantic.LinearColor);
                            return shared.BuildReflection("water-reflection",view.Color,b,"waterLowRadianceReflection",rgba);
                        },options:new(){ColourResolution=WaterPassResolution.Half,ReflectionResolution=WaterPassResolution.Half}).Color;
                },RenderTargetProfile.WindowsDeferred);
            foreach(bool combined in new[]{false,true})
            {
                var radiance=ApplyRadiance(combined,0);AtmosphereTeardowns(radiance,report);
                Check("water-lowres-authored-radiance-"+combined,radiance.Applied,string.Join(";",radiance.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                _=session.Capture(input);long revision=session.Revision;var accepted=job.SaveCurrent(session);
                for(int bad=1;bad<=(combined?5:1);bad++)
                {
                    var invalid=ApplyRadiance(combined,bad);AtmosphereTeardowns(invalid,report);
                    Check("water-lowres-radiance-guard-"+combined+"-"+bad,!invalid.Applied&&session.Revision==revision&&job.SaveCurrent(session).SequenceEqual(accepted),
                        "Invalid authored values are rejected without replacing the accepted Half candidate: "+string.Join(";",invalid.Diagnostics.Select(d=>d.Code)));
                }
            }
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        Check("water-lowres-reclaimed",report.Teardowns.All(t=>t.Created==t.Destroyed&&t.Live==0&&t.AllocationBytes==0),"Every attempted low-resolution owner is recovered.");
    }
}
