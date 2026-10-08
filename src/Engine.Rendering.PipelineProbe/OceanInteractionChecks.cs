using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void OceanInteractionGpu(ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report)
    {
        OceanInteractionEvent[] events=[new(){Position=new(-.3f,.2f),Amplitude=.15f,Wavelength=1.2f,Width=.5f,PropagationSpeed=.8f},
            new(){Kind=OceanInteractionKind.Wake,Position=new(-1,-.5f),Direction=Vector2.Normalize(new(1,.3f)),Length=2,Amplitude=.08f,Wavelength=1.4f,Width=.4f,PropagationSpeed=.5f}];
        var options=new OceanInteractionOptions{Origin=new(-3,-2.5f),Size=new(6,5),Resolution=32,MaximumHeightDisplacement=.3f,MinimumWavelength=.4f,MinimumWidth=.2f};
        double differential=0;
        foreach(var point in new[]{new Vector2(.2f,.3f),new Vector2(1.2f,-.8f),new Vector2(-.7f,.9f)})
        {
            var reference=OceanInteractionAuthoring.Evaluate(point,.5f,events,options);const float step=.0005f;
            double dx=(OceanInteractionAuthoring.Evaluate(point+new Vector2(step,0),.5f,events,options).X-OceanInteractionAuthoring.Evaluate(point-new Vector2(step,0),.5f,events,options).X)/(2*step);
            double dz=(OceanInteractionAuthoring.Evaluate(point+new Vector2(0,step),.5f,events,options).X-OceanInteractionAuthoring.Evaluate(point-new Vector2(0,step),.5f,events,options).X)/(2*step);
            differential=Math.Max(differential,Math.Max(Math.Abs(reference.Y-dx),Math.Abs(reference.Z-dz)));
        }
        Check("ocean-interaction-independent-gradient",differential<.001,"Independent scalar double packet versus central differences, maximum="+differential);
        Check("ocean-interaction-lifetime",OceanInteractionAuthoring.Evaluate(Vector2.Zero,-.1f,events,options)==Vector4.Zero&&OceanInteractionAuthoring.Evaluate(Vector2.Zero,3.1f,events,options)==Vector4.Zero,"Before/after finite events, no persistent height or source.");
        Reject("ocean-interaction-envelope",()=>OceanInteractionAuthoring.Evaluate(Vector2.Zero,.5f,events,options with{MaximumHeightDisplacement=.1f}));
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(OceanWidth,OceanHeight,OceanWidth,OceanHeight);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var recipe=PriorityFft(n:32,chop:.3f);var scene=WaterScene(report.BuildHash,recipe);var input=scene.ToForwardFrameInput();var job=new RenderAuthoringJob(cooker);
        using var session=job.CreateSession(paths,settings,effects);OceanFftFieldComposition? fields=null;OceanGeometryComposition? geometry=null;WaterFoamComposition? foam=null;OceanInteractionComposition? field=null;
        RenderShaderParameter<ShaderFloat>? geometryTime=null;OceanInteractionExpressions? geometryEvents=null;
        try
        {
            var result=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>
            {
                c.Resources.UseResourceProfile(RenderResourceProfile.Extended);fields=recipe.ComposeFields(c,"fft",includeChoppyMetrics:false);
                field=OceanInteractionAuthoring.Build(c,"interaction",events,options);
                geometry=OceanGeometryAuthoring.Build(c,recipe.Grid,"water","modifiedWater",options.ExpandBounds(recipe.Bounds),(b,uv)=>
                {
                    geometryTime=b.HistoryClockUniform("interactionGeometryTime",0);
                    var modified=OceanInteractionAuthoring.ModifySurface(b,fields.SampleSurface(b,uv),geometryTime.Expression,events,options);
                    geometryEvents=modified.Interaction;return modified.Surface;
                });
                foam=WaterFoamAuthoring.Build(c,"foam",(b,uv,world)=>OceanInteractionAuthoring.WorldFoamSource(b,world,b.RequireParameter<ShaderFloat>("waterFoamTime").Expression,events,options),new(){Resolution=32,Size=recipe.Settings.Size,Origin=new(-3,0,-2.5f)});
                var view=c.Deferred("waterGeometry","world","view",WaterBaseLighting("waterSceneColour",layout:RenderGBufferLayout.StandardHalf),
                    memoryBudget:RenderDeferredPipelineDefinition.MaximumMemoryBudget,guideStorage:RenderDeferredGuideStorage.GBufferImage,
                    layers:[new("background",RenderSceneSelection.Exclude(1),WaterBaseLighting("waterOpaqueColour",layout:RenderGBufferLayout.StandardHalf))]);
                return WaterSurfaceAuthoring.Build(c,view,view.Layers["background"],"water",accumulatedFoam:foam,options:new(){FoamStrength=0}).Color;
            },RenderTargetProfile.WindowsDeferred);
            AtmosphereTeardowns(result,report);Check("ocean-interaction-public-apply",result.Applied,string.Join(';',result.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            session.Draw(input);long generation=session.InspectColorHistory().Single().Generation;
            float time=.2f;job.SetParameters(session,session.Revision,"user-"+fields!.TimePassId,fields.WithTime(time));
            job.SetParameters(session,session.Revision,"user-"+geometry!.PassId,geometry.Shader.WithParameter(geometryTime!,time));
            job.SetParameters(session,session.Revision,field!.PassId,field.WithState(events,time));job.SetParameters(session,session.Revision,foam!.PassId,foam.WithTime(time));session.Draw(input);
            var vertices=session.ReadPipelineTensor(geometry.Vertices.ResourceId);var tensor=session.ReadPipelineTensor(field.Field.ResourceId);double maximum=0;
            foreach(var point in new[]{(0,0),(32,32),(16,16),(7,11),(26,29)})
            {
                var baseSurface=recipe.EvaluateChoppy(new((float)point.Item1/32,(float)point.Item2/32),time);var packet=OceanInteractionAuthoring.Evaluate(new(baseSurface.Vertex.Position.X,baseSurface.Vertex.Position.Z),time,events,options);
                var tx=baseSurface.TangentX;var tz=baseSurface.TangentZ;tx.Y+=tx.X*packet.Y+tx.Z*packet.Z;tz.Y+=tz.X*packet.Y+tz.Z*packet.Z;
                var normal=Vector3.Normalize(Vector3.Cross(tz,tx));var position=baseSurface.Vertex.Position+new Vector3(0,packet.X,0);
                float[] expected=[position.X,position.Y,position.Z,normal.X,normal.Y,normal.Z];int offset=(point.Item2*33+point.Item1)*8;
                for(int i=0;i<6;i++)maximum=Math.Max(maximum,Math.Abs(vertices[offset+i]-expected[i]));
            }
            foreach(var point in new[]{(0,0),(16,16),(7,11),(26,29)})
            {
                var world=options.Origin+new Vector2((point.Item1+.5f)/32,(point.Item2+.5f)/32)*options.Size;
                var p=OceanInteractionAuthoring.Evaluate(world,time,events,options);float[] expected=[p.X,p.Y,p.Z,p.W];int offset=(point.Item2*32+point.Item1)*4;
                for(int i=0;i<4;i++)maximum=Math.Max(maximum,Math.Abs(tensor[offset+i]-expected[i]));
            }
            Check("ocean-interaction-gpu-independent",maximum<.001&&vertices.All(float.IsFinite)&&tensor.All(float.IsFinite),"Real choppy geometry + ring/wake chain-rule normals and standalone field versus independent DFT/packet; maximum="+maximum);
            var foams=session.ReadPipelineTensor(foam.Field.ResourceId);Check("ocean-interaction-world-foam",foams.Where((_,i)=>i%4==0).Any(v=>v>0)&&generation==session.InspectColorHistory().Single().Generation,"Analytic world events inject accumulated foam while clock-only updates preserve History.");
            session.Draw(input);Check("ocean-interaction-same-clock",tensor.SequenceEqual(session.ReadPipelineTensor(field.Field.ResourceId))&&foams.SequenceEqual(session.ReadPipelineTensor(foam.Field.ResourceId)),"Same time repeats exact field and foam bits.");
            var capture=session.Capture(input);PngCapture.Write(Path.Combine(output,"interaction.png"),capture.ColorRgba,OceanWidth,OceanHeight);var owned=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"interaction.dpv"),owned);
            using(var cold=DevelopmentPipelinePackage.Load(owned).CreateRenderer())
            {try{cold.DrawComposition(scene,"world");Check("ocean-interaction-owned-field",tensor.SequenceEqual(cold.ReadPipelineTensor(field.Field.ResourceId))&&vertices.SequenceEqual(cold.ReadPipelineTensor(geometry.Vertices.ResourceId)),"Owned events/clock/geometry restore compiler-free; foam cache correctly restarts cold.");}finally{cold.Dispose();report.Teardowns.Add(cold.Resources());}}
            int cooked=cooker.CookCount;long created=session.Resources().Created;var moved=events.Select((e,i)=>i==0?e with{Position=new(.7f,.2f)}:e).ToArray();
            job.SetParameters(session,session.Revision,field.PassId,field.WithState(moved,time));session.Draw(input);
            Check("ocean-interaction-event-update",cooker.CookCount==cooked&&session.Resources().Created==created&&!tensor.SequenceEqual(session.ReadPipelineTensor(field.Field.ResourceId))&&session.InspectColorHistory().Single().Generation>generation,"Complete fixed-slot event update is a numeric appearance change; it conservatively clears History.");
            var ordinary=session.Draw(input);Check("ocean-interaction-ordinary",ordinary.ColorRgba.Length==0&&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Display transfers no image/tensor.");
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
    }
}
