using System.Text.Json.Nodes;
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

static class ProfileGpu
{
    static void Check(bool condition,string name) { if(!condition)throw new Exception(name);Console.WriteLine("PASS "+name); }
    public static void Run(RenderAuthoringJob job,ForwardShaderPaths paths,RenderPipelineShaderPaths effects,RenderPipelineSettings settings,
        ForwardFrameInput scene,byte[] oldPixels,RenderDeviceCapabilities capabilities,string output,Func<ForwardCamera,ForwardFrameInput> richScene)
    {
        var profile=RenderTargetProfile.WindowsLight;
        var legacy=job.Build(c=>c.Forward("geometry","world","view").Color,profile,capabilities).RequirePlan();
        using(var renderer=new ForwardRenderer(paths,settings,effects with{ColorPipeline=legacy}))
            Check(oldPixels.SequenceEqual(renderer.CapturePipeline(scene).ColorRgba),"profile-default-old-pixels");
        var oldFile=Path.Combine(Directory.GetParent(output)!.FullName,"old-profile.json");
        var oldJson=File.ReadAllText(oldFile);var oldPlan=ColorPipelineJson.Load(oldFile);
        Check(ColorPipelineJson.Write(oldPlan)==oldJson&&oldPlan.Composition!.ToneMapExposure is null,"profile-old-format-load");
        var built=job.Build(c=>{c.SetToneMap(ToneMapOperator.AcesFilmic,2f);return c.Forward("geometry","world","view").Color;},profile,capabilities);
        Check(built.Succeeded,"profile-aces-cook");var plan=built.RequirePlan();
        var planFile=Path.Combine(output,"profile-plan.json");File.WriteAllText(planFile,ColorPipelineJson.Write(plan));
        var restored=ColorPipelineJson.Load(planFile);
        Check(restored.Composition!.ToneMapExposure==2f&&restored.Composition.ToneMapOperator==ToneMapOperator.AcesFilmic&&ColorPipelineJson.Write(restored)==File.ReadAllText(planFile),"profile-save-load");
        var recompiled=RenderTargetCompositionBuilder.Recompile(restored,profile,capabilities);
        Check(recompiled.Composition!.ToneMapExposure==2f&&recompiled.Composition.ToneMapOperator==ToneMapOperator.AcesFilmic,"profile-saved-recompile");
        byte[] pixels;
        using(var renderer=new ForwardRenderer(paths,settings,effects with{ColorPipeline=plan})) pixels=renderer.CapturePipeline(scene).ColorRgba;
        using(var renderer=new ForwardRenderer(paths,settings with{Exposure=4,Contrast=.25f,Saturation=.2f},effects with{ColorPipeline=recompiled}))
            Check(pixels.SequenceEqual(renderer.CapturePipeline(scene).ColorRgba),"profile-gpu-restore-and-no-double-exposure");
        var reinhard=job.Build(c=>{c.SetToneMap(ToneMapOperator.Reinhard,2f);return c.Forward("geometry","world","view").Color;},profile,capabilities).RequirePlan();
        using(var reinhardSession=new PipelineDevelopmentSession(paths,settings,effects with{ColorPipeline=reinhard}))
        {
            _=reinhardSession.Capture(scene);var hdr=reinhardSession.ReadPipelineTensor("extracted");var mapped=reinhardSession.ReadPipelineTensor("user-color-target-tone");double maximum=0;
            for(int i=0;i<hdr.Length;i++)if(i%4!=3){double x=Math.Max(0,hdr[i]*2.0);double y=x/(1+x);double expected=y<=.0031308?12.92*y:1.055*Math.Pow(y,1/2.4)-.055;maximum=Math.Max(maximum,Math.Abs(mapped[i]-expected));}
            Console.WriteLine("profile Reinhard maximum oracle error="+maximum);
            Check(maximum<.00003,"profile-reinhard-exposure-oracle");
        }
        using(var session=new PipelineDevelopmentSession(paths,settings,effects with{ColorPipeline=plan}))
        {
            long revision=session.Revision;var before=session.Capture(scene).ColorRgba;
            foreach(var (name,eye) in new[]{("near",new Vector3(0,2.2f,4.5f)),("move1",new Vector3(.15f,2.2f,4.5f)),("move2",new Vector3(.3f,2.2f,4.5f)),("far",new Vector3(0,4,9))})
            {
                var camera=ForwardCamera.Create(eye,new(0,.4f,0),new(3,5,4),Vector3.Zero);var capture=session.Capture(richScene(camera));
                File.WriteAllBytes(Path.Combine(output,"profile-"+name+".rgba"),capture.ColorRgba);
                var timing=capture.PassTimings.Single(t=>t.PassId=="user-target-tone");
                Console.WriteLine($"profile {name} GPU tone ms={timing.GpuMilliseconds}; native peak={session.Resources().PeakAllocationBytes}");
            }
            var sceneBuilder=new RenderSceneBuilder();foreach(var mesh in scene.Scene.Meshes)sceneBuilder.AddMesh(mesh);foreach(var material in scene.Scene.Materials)sceneBuilder.AddMaterial(material);
            foreach(var instance in scene.Scene.Instances)sceneBuilder.AddInstance(instance.SourceEntityId,scene.Scene.Meshes[instance.MeshIndex].Id,scene.Scene.Materials[instance.MaterialIndex].Id,instance.World,instance.ObjectId,instance.CastShadow);
            var sceneFrame=sceneBuilder.AddCamera("view",scene.Scene.Camera).BuildFrame(scene.Binding,"view",profile:scene.Profile,shadowEnabled:scene.ShadowEnabled,instanced:scene.Instanced);
            var rejected=job.TryApply(session,revision,sceneFrame,"world",settings,effects,c=>{c.SetToneMap((ToneMapOperator)99,1);return c.Forward("geometry","world","view").Color;},profile);
            Check(!rejected.Applied&&rejected.Diagnostics.Any(d=>d.Code=="TONEMAP_OPERATOR_UNSUPPORTED")&&session.Revision==revision&&before.SequenceEqual(session.Capture(scene).ColorRgba),"profile-rejected-candidate-retains-owner");
            session.Dispose();Check(session.Resources() is{Live:0,AllocationBytes:0},"profile-gpu-teardown");
        }
        var tampered=JsonNode.Parse(File.ReadAllText(planFile))!;tampered["composition"]!["toneExposure"]=3f;
        var bad=Path.Combine(output,"tampered.json");File.WriteAllText(bad,tampered.ToJsonString());
        try{ColorPipelineJson.Load(bad);throw new Exception("mismatched exposure accepted");}
        catch(RenderContractException e){Check(e.Code=="TONEMAP_PROFILE_DECLARATION","profile-saved-exposure-mismatch-rejected");}
        tampered["composition"]!["toneExposure"]=2f;tampered["composition"]!["toneOperator"]="unsupported";File.WriteAllText(bad,tampered.ToJsonString());
        try{ColorPipelineJson.Load(bad);throw new Exception("unknown operator accepted");}
        catch(RenderContractException e){Check(e.Code=="TONEMAP_OPERATOR_UNSUPPORTED","profile-saved-unknown-operator-rejected");}
    }
}
