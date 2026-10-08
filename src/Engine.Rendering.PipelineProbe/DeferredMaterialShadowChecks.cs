using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    // A small independent geometry/depth/PCF fixture. This tests same-frame Material
    // Shadow execution, rather than ocean appearance or a sampled map as its own oracle.
    private static int DeferredMaterialShadowRun(string[] args)
    {
        var options=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=0;i<args.Length;i++)if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;
        if(options.Count!=3)return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        const string profile="ENGINE_GPU_PROFILE_DIRECTORY",serial="ENGINE_RENDER_LEGACY_DEFERRED_SUBMISSIONS",split="ENGINE_RENDER_LEGACY_DEFERRED_FRAME_SUBMISSION";
        string? oldProfile=Environment.GetEnvironmentVariable(profile),oldSerial=Environment.GetEnvironmentVariable(serial),oldSplit=Environment.GetEnvironmentVariable(split);
        try
        {
            Environment.SetEnvironmentVariable(profile,Path.Combine(output,"profile"));Environment.SetEnvironmentVariable(serial,null);Environment.SetEnvironmentVariable(split,null);
            using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));var job=new RenderAuthoringJob(cooker);string shaders=options["--shaders"];
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
            var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(65,49,65,49);
            using var session=job.CreateSession(paths,settings,effects);
            try
            {
                RenderDirectionalShadow? declared=null;RenderShaderDefinition? material=null;
                var sun=RenderLight.Directional("sun",Vector3.UnitZ,Vector3.One,2,true);
                RenderGBufferLightingDefinition Lighting(RenderDirectionalShadow map,string entry,bool visibilityOnly=false)
                {
                    var b=new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);var g=b.Graph;var visibility=g.ShadowVisibility(b.Shadow("sunDepth",map),b.Pixel.WorldPosition);
                    return b.BuildRadiance(entry,g.Scale(visibilityOnly?g.Constant(Vector3.One,ShaderSemantic.LinearColor):g.Rgb(b.Surface.BaseColor),visibility),!visibilityOnly);
                }
                var build=job.Build(c=>
                {
                    declared=c.DirectionalShadow("sunMap","world",sun,ShadowProjection,32,.001f,1);
                    var b=new RenderShaderBuilder(RenderShaderKind.Material);var g=b.Graph;var surface=b.MaterialSurface();
                    var visibility=g.ShadowVisibility(b.Shadow("sunDepth",declared),g.Input<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition));
                    material=b.BuildSurface("shadowInSurface",surface with{Roughness=visibility,Emission=g.Scale(g.Constant(Vector3.One,ShaderSemantic.LinearColor),visibility)});
                    c.Material("shadowed",material);
                    var view=c.Deferred("geometry","world","view",Lighting(declared,"mainLighting"),outputs:new Dictionary<string,RenderGBufferLightingDefinition>{{"visibility",Lighting(declared,"visibilityOutput",true)}},guideStorage:RenderDeferredGuideStorage.GBufferImage,
                        layers:[new("receiverOnly",RenderSceneSelection.Include(1),Lighting(declared,"layerLighting"))]);
                    var post=new RenderShaderBuilder(RenderShaderKind.Color);var pg=post.Graph;
                    var uv=pg.Input<ShaderFloat2>("uv");var incoming=pg.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
                    var position=RenderViewShader.Reconstruct(pg,uv,pg.SampleDepth(post.Depth("sceneDepth",view.Depth),uv));
                    var postVisibility=pg.ShadowVisibility(post.Shadow("sunDepth",declared),position.WorldPosition);
                    pg.EnsureNative(new("materialShadowPost",ShaderValueType.Float4,ShaderSemantic.LinearColor,
                        [new("color",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("visibility",ShaderValueType.Float)],
                        "float4(color.rgb*lerp(1.0,visibility,0.125),color.a)",[ShaderStage.Compute],["float32"]));
                    return c.Color("material-shadow-post",view.Color,post.Build("materialShadowPostMain",
                        pg.Call<ShaderFloat4>("materialShadowPost",null,ShaderValue.From(incoming),ShaderValue.From(postVisibility))));
                },RenderTargetProfile.WindowsDeferred,session.Capabilities);
                Check("material-shadow-deferred-build",build.Succeeded,string.Join(';',build.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                var initial=ShadowScene(report.BuildHash,material);var application=session.TryApplyAuthoring(session.Revision,build.RequirePlan(),settings,effects,initial,"world",build.MaterialPrograms);
                Check("material-shadow-deferred-apply",application.Applied,application.Code??"Applied");if(application.PreviousTeardown is{} previous)report.Teardowns.Add(previous);
                var map=declared!;byte[] lastPixels=[];long lastSource=0;
                for(int stage=0;stage<4;stage++)
                {
                    float shift=stage==1?.35f:0;bool caster=stage!=2;
                    var scene=ShadowScene(report.BuildHash,material,caster,shift);var input=scene.ToForwardFrameInput();var before=session.Resources();var drawn=session.Draw(input);var after=session.Resources();
                    Check("material-shadow-zero-transfer-"+stage,drawn.ColorRgba.Length==0&&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0}&&after.SubmittedSerial-before.SubmittedSerial==1,"Same-frame Shadow + Surface + Lighting/output/Layer + Post use one completed owner submission and no ordinary image transfer.");
                    var capture=session.Capture(input);lastPixels=capture.ColorRgba;
                    var observation=session.InspectDirectionalShadows().Single();var lighting=session.InspectDeferredLighting();var geometry=session.InspectDeferredGeometry();var extra=session.InspectDeferredOutput("visibility");var layer=session.InspectDeferredLayer("receiverOnly");
                    Check("material-shadow-exact-alias-"+stage,lighting.OwnedShadowMapCount==0&&lighting.ShadowCasterDraws==0&&lighting.SharedMaterialShadowProducerId=="sunMap"&&extra.OwnedShadowMapCount==0&&extra.ShadowCasterDraws==0&&extra.SharedMaterialShadowProducerId=="sunMap"&&layer.Lighting.OwnedShadowMapCount==0&&layer.Lighting.ShadowCasterDraws==0&&layer.Lighting.SharedMaterialShadowProducerId=="sunMap"&&session.InspectDeferredShadows().Single().Image==observation.Image&&session.InspectDeferredOutputShadows("visibility").Single().ImageView==observation.ImageView,"Material owns one depth map; main Lighting, additional output and selected Layer borrow the exact image/view and retain separate sampling metadata, with zero additional caster draws.");
                    Check("material-shadow-completed-generation-"+stage,observation.SourceCompletedSubmission==geometry.SourceCompletedSubmission&&observation.SourceCompletedSubmission>lastSource&&!observation.ValuesPending&&observation.DrawnContentSha256==map.ContentSha256&&lighting.SourceDrawRevision==geometry.DrawRevision,"Map receipt is published only after the shared Fence and advances on every completed frame, including same-clock geometry changes.");lastSource=observation.SourceCompletedSubmission;
                    var passes=capture.Graph.Passes;int writer=Array.FindIndex(passes,p=>p.Id==observation.PassId);var readers=passes.Where(p=>p.SourceSymbol=="ForwardRenderer.DrawGBuffer").ToArray();
                    Check("material-shadow-source-graph-"+stage,writer>=0&&passes.Count(p=>p.Accesses.Any(a=>a.ResourceId==observation.ResourceId&&a.Access=="depth-write"))==1&&readers.Length==2&&readers.All(p=>Array.IndexOf(passes,p)>writer&&p.Accesses.Any(a=>a.ResourceId==observation.ResourceId&&a.Access=="sampled-read"))&&capture.ExecutedBarriers.Any(b=>b.Plan.ResourceId==observation.ResourceId&&b.Plan.PreviousAccess=="depth-write"&&b.Plan.NextAccess=="sampled-read"),"Inspect exposes one same-frame Shadow writer before both Surface readers, plus the actual depth-write to Fragment/Compute-read transition.");
                    var postPass=passes.Single(p=>p.Id=="user-material-shadow-post");const string legacyShadow="gbuffer-lighting-geometry-shadow";
                    Check("material-shadow-generic-graph-"+stage,postPass.Accesses.Count(a=>a.ResourceId==observation.ResourceId&&a.Access=="compute-sampled-read")==1&&Array.IndexOf(passes,postPass)>writer&&capture.Graph.Resources.Count(r=>r.Id==observation.ResourceId&&r.Kind=="depth")==1&&passes.Count(p=>p.Accesses.Any(a=>a.ResourceId==observation.ResourceId&&a.Access=="depth-write"))==1&&!capture.Graph.Resources.Any(r=>r.Id==legacyShadow)&&!passes.Any(p=>p.Accesses.Any(a=>a.ResourceId==legacyShadow)),"The public Color Shadow reader names the actual Material-owned producer, with exactly one depth declaration/writer and no stale generic Lighting alias.");
                    var depth=session.ReadDirectionalShadow("sunMap");
                    var normal=session.ReadDeferredGBuffer("normal-rough").Values;var emission=session.ReadDeferredGBuffer("emission-coverage").Values;var hdr=session.ReadDeferredLighting().Values;var witness=session.ReadPipelineTensor(build.RequirePlan().Deferred!.Outputs["visibility"].ResourceId);var layerEmission=session.ReadDeferredLayerGBuffer("receiverOnly","emission-coverage").Values;
                    var postValues=session.ReadPipelineTensor(build.RequirePlan().Passes.Single(p=>p.Id==postPass.Id).Output);
                    float postMaximum=0;float maximum=MaterialShadowIndependentDepth(map,depth,shift,caster);int occluded=0,lit=0,partial=0;
                    for(int y=0;y<49;y++)for(int x=0;x<65;x++)
                    {
                        var world=new Vector3(2f*(x+.5f)/65-1,2f*(y+.5f)/49-1,.25f);if(MathF.Abs(world.X)>=.79f||MathF.Abs(world.Y)>=.79f)continue;
                        float expected=MaterialShadowIndependentVisibility(map,world,shift,caster);if(expected==0)occluded++;else if(expected==1)lit++;else partial++;
                        int offset=(y*65+x)*4;maximum=MathF.Max(maximum,MathF.Abs(normal[offset+3]-expected));
                        for(int channel=0;channel<3;channel++){maximum=MathF.Max(maximum,MathF.Abs(emission[offset+channel]-expected));maximum=MathF.Max(maximum,MathF.Abs(layerEmission[offset+channel]-expected));maximum=MathF.Max(maximum,MathF.Abs(witness[offset+channel]-expected));float baseValue=channel==0?ShadowBase.X:channel==1?ShadowBase.Y:ShadowBase.Z;maximum=MathF.Max(maximum,MathF.Abs(hdr[offset+channel]-(baseValue+1)*expected));postMaximum=MathF.Max(postMaximum,MathF.Abs(postValues[offset+channel]-(baseValue+1)*expected*(.875f+.125f*expected)));}
                        postMaximum=MathF.Max(postMaximum,MathF.Abs(postValues[offset+3]-1));
                    }
                    Check("material-shadow-independent-output-"+stage,maximum<.0002f&&lit>100&&(!caster||occluded>20&&partial>0)&&observation.CasterDraws==(caster?1:0),"Independent projected caster/depth/PCF equations match Material Roughness/Emission, selected Layer, Lighting and output; max="+maximum+", shadow="+occluded+", partial="+partial+". Excluding caster object 2 from Layer Surface does not remove it from global Shadow subject.");
                    Check("material-shadow-generic-independent-"+stage,postMaximum<.0002f,"Same-Depth world reconstruction and generic Shadow sampling match the independent projected-caster PCF equation through the public HDR Color pass; max="+postMaximum+"; alpha is retained.");
                }
                var saved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"deferred-material-shadow.dpv"),saved);var owned=DevelopmentPipelinePackage.Load(saved);
                var deferred=owned.Deferred??throw new RenderContractException("VERIFY_MATERIAL_SHADOW_OWNED_DEFERRED");
                Check("material-shadow-owned-closure",owned.MaterialPrograms!.DeclaredShadows["sunMap"].ContentSha256==map.ContentSha256&&deferred.Binding.Shadows.Values.Single().ContentSha256==map.ContentSha256,"Owned Material and Deferred declarations preserve the same producer and current sampling metadata.");
                using(var restored=owned.CreateRenderer())
                {
                    var cold=restored.CaptureComposition(ShadowScene(report.BuildHash,null),"world");
                    Check("material-shadow-owned-cold",cold.ColorRgba.SequenceEqual(lastPixels)&&restored.InspectDeferredLighting().OwnedShadowMapCount==0&&restored.InspectDeferredLighting().SharedMaterialShadowProducerId=="sunMap","Cold owned reconstruction creates one map and evaluates Surface visibility without the original authoring callbacks.");
                    var timings=restored.LastDeferredGpuStageTimings();
                    MaterialShadowTimingEvidence(Path.Combine(output,"cold-timing-scope.json"),restored,timings);
                    Check("material-shadow-offscreen-timing-scope",restored.IsGpuProfilingEnabled&&timings.Length==0,"This offscreen CaptureComposition does not activate the existing shared-display profiler, so it returns no Source timing records despite opt-in QueryPool creation. Actual Shadow-inclusive Geometry cost, no additional Shadow stage and raw span partitioning must be checked through DrawSharedGpuFrame in the Live Profile run.");
                    var standalone=restored.CreateGBufferProducer("standaloneSurface","world","view",deferred.DefaultGeometry,deferred.GeometryPrograms,65,49);
                    var reader=restored.CreateGBufferLightingProducer("standaloneLighting",standalone,deferred.Lighting,deferred.Binding);
                    try
                    {
                        var first=restored.DrawGBuffer(standalone,ShadowScene(report.BuildHash,null),"world");var firstLighting=restored.DrawGBufferLighting(reader);
                        var rough=restored.ReadGBuffer(standalone,"normal-rough",32,24,1,1).Values;
                        Check("material-shadow-public-low-level",first.DrawRevision==1&&firstLighting.SourceDrawRevision==first.DrawRevision&&rough[3]==0&&restored.InspectGBufferLighting(reader).OwnedShadowMapCount==1,"Public DrawGBuffer→DrawGBufferLighting consumes its exact completed source Frame. Standalone Lighting retains its independent map ownership contract.");
                        var second=restored.DrawGBuffer(standalone,ShadowScene(report.BuildHash,null,false),"world");_=restored.DrawGBufferLighting(reader);
                        var clear=restored.ReadGBuffer(standalone,"normal-rough",32,24,1,1).Values;
                        Check("material-shadow-public-new-frame",second.DrawRevision==2&&clear[3]==1&&restored.ReadGBufferLightingShadow(reader).All(d=>d==1)&&restored.InspectGBufferLighting(reader).SourceDrawRevision==2,"A changed caster table clears the Material and standalone Lighting maps and produces a new source revision; no prior-frame map is accepted by reference relaxation.");
                    }
                    finally{restored.ReleaseGBufferLightingProducer(reader);restored.ReleaseGBufferProducer(standalone);}
                    restored.Dispose();report.Teardowns.Add(restored.Resources());
                }
                var changed=map.WithProjection(map.ViewProjection*Matrix4x4.CreateTranslation(.125f,0,0));var moved=ShadowScene(report.BuildHash,material).WithDirectionalShadowValues(changed);
                long created=session.Resources().Created,cooks=cooker.CookCount;
                job.SetDirectionalShadowValues(session,session.Revision,changed,moved);
                Check("material-shadow-values-pending",session.InspectDirectionalShadows().Single().ValuesPending&&session.InspectDeferredLighting().ValuesPending,"A changed projection is pending until a new same-frame map is drawn; the prior content hash cannot authorize it.");
                _=session.Draw(moved.ToForwardFrameInput());var updated=session.InspectDirectionalShadows().Single();var currentDepth=session.ReadDirectionalShadow("sunMap");
                Check("material-shadow-projection-fresh",!updated.ValuesPending&&updated.DrawnContentSha256==changed.ContentSha256&&updated.SourceCompletedSubmission>lastSource&&MaterialShadowIndependentDepth(changed,currentDepth,0,true)<.0001f&&session.Resources().Created==created&&cooker.CookCount==cooks,"Projection update redraws the existing owner image before Material sampling, with no native replacement or Cook.");
                var foreign=map.WithProjection(map.ViewProjection*Matrix4x4.CreateTranslation(-.125f,0,0));var wrong=ShadowScene(report.BuildHash,material).WithDirectionalShadowValues(foreign);var retained=session.ReadDeferredGBuffer("emission-coverage").Values;long submitted=session.Resources().SubmittedSerial,revision=session.Revision;
                VolumeFogReject("material-shadow-unaccepted-hash",()=>session.Draw(wrong.ToForwardFrameInput()),"RENDER_SHADOW_PRODUCER_REQUIRED");
                Check("material-shadow-reject-retains",session.Revision==revision&&session.Resources().SubmittedSerial==submitted&&session.InspectDirectionalShadows().Single().DrawnContentSha256==changed.ContentSha256&&session.ReadDeferredGBuffer("emission-coverage").Values.SequenceEqual(retained),"Unaccepted same-ID metadata is refused before Submit and preserves the old completed Surface/map generation.");
                var rejected=job.TryApply(session,session.Revision,moved,"world",settings,effects,c=>
                {
                    _=c.DirectionalShadow("sunMap","world",sun,ShadowProjection,32,.001f,1);c.Material("shadowed",material!);
                    return c.Deferred("geometry","world","view",Lighting(foreign,"foreignLighting"),guideStorage:RenderDeferredGuideStorage.GBufferImage).Color;
                },RenderTargetProfile.WindowsDeferred);
                Check("material-shadow-owner-candidate-rejected",!rejected.Applied&&rejected.Diagnostics.Any(d=>d.Code=="RENDER_SHADOW_OWNER")&&session.Revision==revision,"A candidate cannot borrow a same-ID different owner handle or mismatch Material/Lighting declarations.");
                report.Device=session.DeviceInfo;
            }
            finally{session.Dispose();report.Teardowns.Add(session.Resources());}
            Check("material-shadow-native-reclaimed",report.Teardowns.Count>=3&&report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0&&t.Created==t.Destroyed),"Initial, cold and accepted owners each reclaim every owned map, descriptor, framebuffer, Buffer and diagnostic staging allocation; borrowers never destroy the owner twice.");
            report.Status="passed";report.GpuStatus="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        finally{Environment.SetEnvironmentVariable(profile,oldProfile);Environment.SetEnvironmentVariable(serial,oldSerial);Environment.SetEnvironmentVariable(split,oldSplit);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }
    private static float MaterialShadowIndependentDepth(RenderDirectionalShadow map,float[] actual,float shift,bool caster)
    {
        float maximum=0;for(int y=0;y<map.Size;y++)for(int x=0;x<map.Size;x++)maximum=MathF.Max(maximum,MathF.Abs(actual[y*map.Size+x]-MaterialShadowTexelDepth(map,x,y,shift,caster)));return maximum;
    }
    private static void MaterialShadowTimingEvidence(string path,ForwardRenderer renderer,DeferredGpuStageTiming[] timings)
    {
        using var stream=File.Create(path);using var writer=new Utf8JsonWriter(stream,new(){Indented=true});
        writer.WriteStartObject();writer.WriteString("call","CreateRenderer -> CaptureComposition -> LastDeferredGpuStageTimings");writer.WriteBoolean("profilingEnabledAtConstruction",renderer.IsGpuProfilingEnabled);writer.WriteString("submissionMode",renderer.DeferredFrameSubmissionMode);writer.WriteNumber("sourceCompletedSubmission",renderer.InspectDeferredGeometry().SourceCompletedSubmission);writer.WriteNumber("sourceDrawRevision",renderer.InspectDeferredGeometry().DrawRevision);writer.WriteNumber("stageCount",timings.Length);writer.WriteString("measurementEntry","DrawSharedGpuFrame / ProfiledDrawSharedGpuFrame");writer.WriteStartArray("stages");
        foreach(var stage in timings)
        {
            var timestamp=stage.Timestamp;writer.WriteStartObject();writer.WriteString("name",stage.Name);writer.WriteString("passId",stage.PassId);writer.WriteNumber("completedSubmission",stage.CompletedSubmission);writer.WriteNumber("sourceDrawRevision",stage.SourceDrawRevision);if(stage.Milliseconds is{} ms)writer.WriteNumber("milliseconds",ms);else writer.WriteNull("milliseconds");writer.WriteString("unavailableReason",stage.UnavailableReason);writer.WriteString("queryPool",timestamp.QueryPoolHandle.ToString(System.Globalization.CultureInfo.InvariantCulture));writer.WriteNumber("startQuery",timestamp.StartQuery);writer.WriteNumber("endQuery",timestamp.EndQuery);if(timestamp.StartTicks is{} start)writer.WriteString("startTicks",start.ToString(System.Globalization.CultureInfo.InvariantCulture));else writer.WriteNull("startTicks");if(timestamp.EndTicks is{} end)writer.WriteString("endTicks",end.ToString(System.Globalization.CultureInfo.InvariantCulture));else writer.WriteNull("endTicks");writer.WriteNumber("periodNanoseconds",timestamp.PeriodNanoseconds);writer.WriteNumber("validBits",timestamp.ValidBits);if(timestamp.QueryResult is{} result)writer.WriteNumber("queryResult",result);else writer.WriteNull("queryResult");writer.WriteEndObject();
        }
        writer.WriteEndArray();writer.WriteEndObject();
    }
    private static float MaterialShadowTexelDepth(RenderDirectionalShadow map,int x,int y,float shift,bool caster)
    {
        if(!caster)return 1;
        var projection=map.ViewProjection;float qx=2f*(x+.5f)/map.Size-1-projection.M31*.6f-projection.M41,qy=2f*(y+.5f)/map.Size-1-projection.M32*.6f-projection.M42;
        float determinant=projection.M11*projection.M22-projection.M21*projection.M12;
        float wx=(qx*projection.M22-qy*projection.M21)/determinant,wy=(qy*projection.M11-qx*projection.M12)/determinant;
        return MathF.Abs(wx-shift)<.2f&&MathF.Abs(wy)<.2f?wx*projection.M13+wy*projection.M23+.6f*projection.M33+projection.M43:1;
    }
    private static float MaterialShadowIndependentVisibility(RenderDirectionalShadow map,Vector3 world,float shift,bool caster)
    {
        var q=Vector4.Transform(new Vector4(world,1),map.ViewProjection);q/=q.W;float u=q.X*.5f+.5f,v=q.Y*.5f+.5f;if(u<0||u>=1||v<0||v>=1||q.Z<0||q.Z>1)return 1;
        int cx=(int)MathF.Floor(u*map.Size),cy=(int)MathF.Floor(v*map.Size),count=0;float sum=0;
        for(int dy=-map.PcfRadius;dy<=map.PcfRadius;dy++)for(int dx=-map.PcfRadius;dx<=map.PcfRadius;dx++){count++;int x=cx+dx,y=cy+dy;if(x<0||y<0||x>=map.Size||y>=map.Size||q.Z-map.DepthBias<=MaterialShadowTexelDepth(map,x,y,shift,caster))sum++;}return sum/count;
    }
}
