using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void OceanMotionGpu(ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report,string engineRoot)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(OceanWidth,OceanHeight,OceanWidth,OceanHeight);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var recipe=PriorityFft(n:32,chop:.3f);var scene=WaterScene(report.BuildHash,recipe);var input=scene.ToForwardFrameInput();var job=new RenderAuthoringJob(cooker);
        using var session=job.CreateSession(paths,settings,effects);OceanFftComposition? waves=null;GeometryDeformationMotionComposition? deformation=null;
        RenderStorageBuffer? decisions=null;RenderColor? resolved=null;RenderColor? currentColor=null;
        RenderColor Compose(RenderAuthoringComposer c)
        {
            c.Resources.UseResourceProfile(RenderResourceProfile.Extended);c.Resources.StorageBudget(ColorPipelineBuilder.MaximumStorageBufferBudget);waves=recipe.Compose(c,"fft","water");
            var layout=RenderGBufferLayout.StandardHalfWithSurfaceUv;
            var view=c.Deferred("waterGeometry","world","view",WaterBaseLighting("waterSceneColour",layout:layout),
                memoryBudget:RenderDeferredPipelineDefinition.MaximumMemoryBudget,guideStorage:RenderDeferredGuideStorage.GBufferImage);
            deformation=GeometryDeformationMotionAuthoring.Build(c,view,"water","waveMotion",waves.Vertices,recipe.Grid.Width,recipe.Grid.Height,1);
            var guide=c.Resources.StorageBuffer("waveGuide",RenderBufferExtent.Render);var gb=new RenderShaderBuilder(RenderShaderKind.Compute);var g=gb.Graph;var uv=g.Input<ShaderFloat2>("uv");
            var normal=g.Sample(gb.Image("normal",view.Attachment("normal-rough")),uv,g.Constant(0f));
            g.RegisterNative(new("waveGuideNormal",ShaderValueType.Float3,ShaderSemantic.WorldNormal,[new("n",ShaderValueType.Float4)],"dot(n.xyz,n.xyz)>0.0?normalize(n.xyz):float3(0.0)",[ShaderStage.Compute],["float32"]));
            c.Compute("waveGuide",guide,gb.Build("waveGuide",TemporalScreenSpaceEffects.SurfaceGuideRecord(g,
                g.SampleDepth(gb.Depth("depth",view.Depth),uv),g.Call<ShaderFloat3>("waveGuideNormal",null,ShaderValue.From(normal)))));
            var identity=c.Resources.StorageBuffer("waveIdentity",RenderBufferExtent.Render);var ib=new RenderShaderBuilder(RenderShaderKind.Compute);var ig=ib.Graph;
            c.Compute("waveIdentity",identity,ib.Build("waveIdentity",RenderMotionShader.SurfaceIdentity(ig,ib.Motion("identity",view.Motion),ig.Input<ShaderFloat2>("uv"))));
            var oldGuide=c.Resources.NumericHistory("waveGuideOld",new(1,0,0,0));var oldIdentity=c.Resources.NumericHistory("waveIdentityOld");var oldColor=c.Resources.History("waveColorOld");
            var cb=new RenderShaderBuilder();var cg=cb.Graph;var cuv=cg.Input<ShaderFloat2>("uv");var world=RenderViewShader.Reconstruct(cg,cuv,cg.SampleDepth(cb.Depth("depth",view.Depth),cuv));
            cg.RegisterNative(new("waveColourVariation",ShaderValueType.Float4,ShaderSemantic.LinearColor,
                [new("color",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("world",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],
                "float4(color.rgb*(0.6+0.35*cos(world.x*4.0+world.y*7.0)),color.a)",[ShaderStage.Compute],["float32"]));
            currentColor=c.Color("waveColour",view.Color,cb.Build("waveColour",cg.Call<ShaderFloat4>("waveColourVariation",null,
                ShaderValue.From(cg.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor)),ShaderValue.From(world.WorldPosition))));
            ShaderTemporalSurface Surface(RenderShaderBuilder b)
            {
                var graph=b.Graph;var coordinate=graph.Input<ShaderFloat2>("uv",ShaderSemantic.None);
                var motion=RenderMotionBufferShader.Sample(b,deformation.Motion,coordinate);
                return TemporalScreenSpaceEffects.ReprojectMotion(graph,motion,b.Motion("identity",view.Motion),
                    graph.Sample(b.Buffer("guide",guide,TextureFilter.Nearest),coordinate,graph.Constant(0f)),
                    b.NumericHistory("oldGuide",oldGuide),b.NumericHistory("oldIdentity",oldIdentity),graph.Constant(.002f),graph.Constant(.8f));
            }
            decisions=c.Resources.StorageBuffer("waveDecision",RenderBufferExtent.Render);var db=new RenderShaderBuilder(RenderShaderKind.Compute);
            c.Compute("waveDecision",decisions,db.Build("waveDecision",Surface(db).Decision));
            var rb=new RenderShaderBuilder();var surface=Surface(rb);var rg=rb.Graph;
            var temporal=TemporalAntiAliasing.ResolveSurface(rg,rg.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),rb.Color("current",currentColor,TextureFilter.Nearest),
                rb.History("oldColor",oldColor,TextureFilter.Nearest),surface,rg.Constant(.8f));
            resolved=c.Color("waveResolve",currentColor,rb.Build("waveResolve",temporal.Color));
            c.Resources.StoreHistory(oldGuide,guide);c.Resources.StoreHistory(oldIdentity,identity);c.Resources.StoreHistory(oldColor,resolved);
            return resolved;
        }
        try
        {
            var apply=job.TryApply(session,session.Revision,scene,"world",settings,effects,Compose,RenderTargetProfile.WindowsDeferred);
            AtmosphereTeardowns(apply,report);Check("ocean-motion-public-apply",apply.Applied,string.Join(';',apply.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            session.ResetTemporalHistory("motion-reference-cold");session.Draw(input);
            Check("ocean-motion-cold-invalid",session.ReadPipelineTensor(deformation!.Motion.ResourceId).Where((_,i)=>i%4==3).All(v=>v==0)
                &&session.InspectColorHistory().Length==4,"Cold Motion is invalid; previous vertices plus guide, identity and HDR use the existing four History slots.");
            float[] previous=session.ReadPipelineTensor(waves!.Vertices.ResourceId);var previousCamera=input.Scene.Camera;var oldColors=session.ReadColorHistory("waveColorOld");
            job.SetParameters(session,session.Revision,waves.TimePassId,recipe.WithTime(.2f));session.Draw(input);
            MotionOracle("deformation",previous,previousCamera);
            var choice=session.ReadPipelineTensor(decisions!.ResourceId);var ids=session.ReadDeferredGBuffer("objectId").ObjectIds;
            int accepted=Enumerable.Range(0,ids.Length).Count(i=>ids[i]==1&&choice[i*4+2]==1);
            Check("ocean-motion-temporal-accepts-water",accepted>100&&session.ReadPipelineTensor(resolved!.ResourceId).All(float.IsFinite),
                "True deformation Motion reaches depth/normal/exact-ID donor validation and HDR resolve; accepted water="+accepted);
            var currentColors=session.ReadPipelineTensor(currentColor!.ResourceId);var actualColors=session.ReadPipelineTensor(resolved!.ResourceId);double colorError=0;int blended=0;
            for(int pixel=0;pixel<ids.Length;pixel++)
            {
                int offset=pixel*4,px=pixel%OceanWidth,py=pixel/OceanWidth;
                int donor=(Math.Clamp((int)(choice[offset+1]*OceanHeight),0,OceanHeight-1)*OceanWidth+Math.Clamp((int)(choice[offset]*OceanWidth),0,OceanWidth-1))*4;
                bool use=choice[offset+2]==1&&choice[offset+3]==1;
                for(int channel=0;channel<4;channel++)
                {
                    float expected=currentColors[offset+channel];
                    if(use&&channel<3)
                    {
                        float lo=expected,hi=expected;
                        for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)
                        {int at=(Math.Clamp(py+dy,0,OceanHeight-1)*OceanWidth+Math.Clamp(px+dx,0,OceanWidth-1))*4+channel;lo=MathF.Min(lo,currentColors[at]);hi=MathF.Max(hi,currentColors[at]);}
                        expected+=.8f*(Math.Clamp(oldColors[donor+channel],lo,hi)-expected);
                    }
                    colorError=Math.Max(colorError,Math.Abs(actualColors[offset+channel]-expected));
                    if(channel==0&&ids[pixel]==1&&Math.Abs(actualColors[offset]-currentColors[offset])>1e-6)blended++;
                }
            }
            Check("ocean-motion-hdr-resolve-oracle",colorError<.00002&&blended>100,"Independent nearest-donor / 3x3 HDR clamp / .8 blend / alpha oracle: maximum="+colorError.ToString("R",CultureInfo.InvariantCulture)+", water pixels changed="+blended);
            previous=session.ReadPipelineTensor(waves.Vertices.ResourceId);previousCamera=input.Scene.Camera;
            var camera=WaterScene(report.BuildHash,recipe,.5f).Camera;var moved=input with{Scene=input.Scene with{Camera=camera}};
            session.Draw(moved);MotionOracle("camera",previous,previousCamera);
            Check("ocean-motion-moving-camera",session.InspectRenderMotion() is{ReprojectionValid:true},"Camera changes preserve exact instance identity and use the previous completed Camera.");
            var owned=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"deformation-motion.dpv"),owned);
            var package=DevelopmentPipelinePackage.Load(owned);
            Check("ocean-motion-owned-contract",package.ColorPipeline!.InspectHistory().Length==4&&package.Deferred!.Layout.Attachments.Any(a=>a.Id=="surface-uv"&&a.StorageFormat==RenderGBufferAttachmentFormat.Rg32Float),
                "Owned Plan stores exact grid correspondence and full-precision borrowed SurfaceUV without raising old limits.");
            using(var cold=package.CreateRenderer())
            {try{cold.DrawComposition(scene,"world");Check("ocean-motion-owned-cold",cold.ReadPipelineTensor(deformation.Motion.ResourceId).Where((_,i)=>i%4==3).All(v=>v==0),"Compiler-free restore starts with cold vertices and Camera, rather than fabricated prior Motion.");}finally{cold.Dispose();report.Teardowns.Add(cold.Resources());}}
            int cooks=cooker.CookCount;long created=session.Resources().Created;var ordinary=session.Draw(moved);
            Check("ocean-motion-ordinary",ordinary.ColorRgba.Length==0&&cooker.CookCount==cooks&&session.Resources().Created==created
                &&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Ordinary Motion/Temporal draw transfers no image/tensor and creates no native object.");
            var capture=session.Capture(moved);PngCapture.Write(Path.Combine(output,"deformation-motion.png"),capture.ColorRgba,OceanWidth,OceanHeight);
            var histories=session.InspectColorHistory().Select(h=>(h.Generation,h.Frames,h.ReadBuffer)).ToArray();
            var invalid=moved with{Scene=moved.Scene with{Instances=moved.Scene.Instances.Select(i=>i.ObjectId==1?i with{World=Matrix4x4.CreateTranslation(.1f,0,0)}:i).ToArray()}};
            Reject("ocean-motion-nonidentity-instance",()=>session.Draw(invalid));
            Check("ocean-motion-failed-frame-baseline",session.InspectColorHistory().Select(h=>(h.Generation,h.Frames,h.ReadBuffer)).SequenceEqual(histories),"Rejected World correspondence does not advance any previous vertex/Camera/Temporal baseline.");
            owned=job.SaveCurrent(session);long revision=session.Revision;
            var legacyEffects=effects with{GeometryValidationCompute=Path.Combine(engineRoot,"artifacts/compute-ocean/shaders-v1/a/geometry-validate.comp.spv")};
            var rejected=job.TryApply(session,revision,scene,"world",settings,legacyEffects,Compose,RenderTargetProfile.WindowsDeferred);AtmosphereTeardowns(rejected,report);
            Check("ocean-motion-legacy-guard-rejected",!rejected.Applied&&rejected.Diagnostics.Any(d=>d.Code=="RENDER_GEOMETRY_WORLD_GRID_GUARD_PRODUCT_REQUIRED")
                &&session.Revision==revision&&job.SaveCurrent(session).SequenceEqual(owned)
                &&session.InspectColorHistory().Select(h=>(h.Generation,h.Frames,h.ReadBuffer)).SequenceEqual(histories),
                "Legacy padding guard is specifically refused; current owned bytes and all successful History baselines are retained.");

            void MotionOracle(string label,float[] old,ForwardCamera oldCamera)
            {
                var motion=session.ReadPipelineTensor(deformation!.Motion.ResourceId);var parameter=session.ReadDeferredGBuffer("surface-uv").Values;
                var objects=session.ReadDeferredGBuffer("objectId").ObjectIds;double maximum=0,displacement=0;int count=0;
                for(int pixel=0;pixel<objects.Length;pixel++)
                {
                    int o=pixel*4;if(objects[pixel]!=1||motion[o+3]!=1)continue;
                    var uv=new Vector2(parameter[pixel*2],parameter[pixel*2+1]);var point=OceanPreviousTriangle(old,recipe.Grid.Width,recipe.Grid.Height,uv);
                    var clip=Vector4.Transform(new Vector4(point,1),oldCamera.ViewProjection);double u=.5+.5*clip.X/clip.W,v=.5+.5*clip.Y/clip.W,d=clip.Z/clip.W;
                    maximum=Math.Max(maximum,Math.Max(Math.Abs(motion[o]-u),Math.Max(Math.Abs(motion[o+1]-v),Math.Abs(motion[o+2]-d))));
                    var current=new Vector2((pixel%OceanWidth+.5f)/OceanWidth,(pixel/OceanWidth+.5f)/OceanHeight);
                    displacement=Math.Max(displacement,Vector2.Distance(new(motion[o],motion[o+1]),current));count++;
                }
                Check("ocean-motion-triangle-oracle-"+label,count>100&&maximum<.0002&&displacement>1e-5&&motion.All(float.IsFinite),
                    "Independent grid triangles from prior GPU vertices + prior Camera: pixels="+count+", maximum="+maximum.ToString("R",CultureInfo.InvariantCulture)+", motion="+displacement.ToString("R",CultureInfo.InvariantCulture));
            }
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
    }

    // Independent diagnostic oracle; does not call the producer's interpolation implementation.
    private static Vector3 OceanPreviousTriangle(float[] stream,int width,int height,Vector2 uv)
    {
        double x=uv.X*(double)(width-1),z=uv.Y*(double)(height-1);int cx=Math.Min((int)Math.Floor(x),width-2),cz=Math.Min((int)Math.Floor(z),height-2);
        double fx=x-cx,fz=z-cz;int a=cz*width+cx,b=a+width;int[] corners;double[] weights;
        if(fx+fz<=1){corners=[a,b,a+1];weights=[1-fx-fz,fz,fx];}else{corners=[a+1,b,b+1];weights=[1-fz,1-fx,fx+fz-1];}
        double[] result=new double[3];for(int i=0;i<3;i++)for(int c=0;c<3;c++)result[c]+=stream[corners[i]*8+c]*weights[i];
        return new((float)result[0],(float)result[1],(float)result[2]);
    }
}
