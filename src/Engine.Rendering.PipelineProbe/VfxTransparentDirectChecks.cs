using System.Numerics;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void VfxTransparentDirectCpu(RenderAuthoringJob job,string output,string? legacyOwned=null)
    {
        var legacy=new VfxTemporalFixture(new string('a',64));var direct=new VfxTemporalFixture(new string('a',64),directLayer:true);
        foreach(var fixture in new[]{legacy,direct}){fixture.Controller.Burst(0,1,1);fixture.Controller.Seek(.5f);}
        var legacyBuild=job.Build(legacy.Compose,VfxTemporalProfile(),VfxTemporalFacts());
        var directBuild=job.Build(direct.Compose,VfxTemporalProfile(),VfxTemporalFacts());
        Check("transparent-direct-public-cook",legacyBuild.Succeeded&&directBuild.Succeeded,
            string.Join(';',legacyBuild.Diagnostics.Concat(directBuild.Diagnostics).Select(d=>d.Code+":"+d.Message)));
        var old=legacyBuild.RequirePlan();var plan=directBuild.RequirePlan();
        var oldPasses=old.Inspect();var passes=plan.Inspect();
        Check("transparent-direct-three-passes-one-buffer",oldPasses.Count(p=>p.Id.StartsWith("user-sprite-temporal-",StringComparison.Ordinal))==4
            &&passes.Count(p=>p.Id.StartsWith("user-sprite-temporal-",StringComparison.Ordinal))==3&&oldPasses.Length==passes.Length+1
            &&old.Composition!.InspectResources().Count(r=>r.Kind=="buffer")==plan.Composition!.InspectResources().Count(r=>r.Kind=="buffer")+1
            &&!plan.Composition!.InspectResources().Any(r=>r.Id=="user-color-sprite-temporal-layer")
            &&old.InspectBuffers().Length==plan.InspectBuffers().Length,
            "The direct path omits the full-resolution layer Color pass and its color buffer, retaining all numerical particle buffers.");
        Check("transparent-direct-four-histories-and-common-ir",plan.InspectHistory().Length==4
            &&plan.InspectHistory().Count(h=>h.ResetScope==RenderHistoryResetScope.Shared)==2
            &&plan.InspectHistory().Count(h=>h.ResetScope==RenderHistoryResetScope.View)==2
            &&legacy.Material.Program.IrSha256==direct.Material.Program.IrSha256
            &&passes.Where(p=>p.Id.StartsWith("user-temporal-smoke-",StringComparison.Ordinal)||p.Id=="user-sprite-temporal-surface")
                .All(p=>old.ShaderPackage(p.Id).Manifest.SourceSha256==plan.ShaderPackage(p.Id).Manifest.SourceSha256
                    &&old.ShaderPackage(p.Id).Program.IrSha256==plan.ShaderPackage(p.Id).Program.IrSha256)
            &&old.ShaderPackage("user-sprite-temporal-resolve").Program.IrSchemaVersion==plan.ShaderPackage("user-sprite-temporal-resolve").Program.IrSchemaVersion,
            "Particle and packed-surface programs keep exact IR/Source; direct sampling needs no new IR version or History entry.");
        var temporal=direct.Temporal!;var legacyTemporal=legacy.Temporal!;var image=temporal.CurrentLayerImage!;
        Check("transparent-direct-explicit-same-view-image",temporal.CurrentLayer is null&&image.ResourceId==direct.View!.TransparentColor.ResourceId
            &&image.Extent==RenderBufferExtent.Render&&image.Format==RenderImageFormat.Rgba32Float&&image.Semantic==ShaderSemantic.LinearColor
            &&new[]{"user-sprite-temporal-resolve","user-sprite-temporal-compose"}.All(id=>passes.Single(p=>p.Id==id).Samples
                .Any(s=>s.Resource==image.ResourceId&&s.Kind=="texture2D"&&s.Semantic==ShaderSemantic.LinearColor
                    &&s.Filter==TextureFilter.Nearest&&s.Address==TextureAddress.Clamp))
            &&legacyTemporal.CurrentLayer is not null&&legacyTemporal.CurrentLayerImage is null,
            "The helper exposes a native same-view render-extent linear layer, with explicit nearest/clamp sampled bindings in resolve and compose.");
        var guarded=job.Build(c=>
        {
            var view=c.Forward("scene","world","view");var b=new RenderShaderBuilder();
            var graded=c.Color("direct-graded",view.Color,b.Build("directGradedMain",b.Graph.Constant(Vector4.One,ShaderSemantic.LinearColor)));
            return TransparentTemporalHistoryAuthoring.BuildFromImage(c,view,graded,"direct-graded-temporal").Color;
        },VfxTemporalProfile(),VfxTemporalFacts());
        Check("transparent-direct-raw-view-required",!guarded.Succeeded&&guarded.Diagnostics.Any(d=>
            d.Code=="TRANSPARENT_TEMPORAL_RAW_VIEW_COLOR_REQUIRED"||d.Message.Contains("TRANSPARENT_TEMPORAL_RAW_VIEW_COLOR_REQUIRED",StringComparison.Ordinal)),
            "The direct layer route retains the explicit raw view.Color subtraction guard.");
        var noProfile=job.Build(direct.Compose,RenderTargetProfile.WindowsLight,VfxTemporalFacts());
        Check("transparent-direct-profile-required",!noProfile.Succeeded&&noProfile.Diagnostics.Any(d=>d.Code.Contains("TARGET",StringComparison.Ordinal)),
            "Direct sampling retains the existing transparent Temporal/Forward-field/scoped-History feature requirements.");
        VfxTransparentDirectShaderGuards();
        File.WriteAllText(Path.Combine(output,"direct-legacy-plan.json"),ColorPipelineJson.Write(old));
        File.WriteAllText(Path.Combine(output,"direct-image-plan.json"),ColorPipelineJson.Write(plan));
        string Reference(PostShaderPackage package)=>"direct-owned/"+package.Manifest.CacheKey+"/package.json";
        var packages=plan.Passes.Where(p=>p.Shader is not null).Select(p=>p.Shader!).GroupBy(Reference,StringComparer.Ordinal)
            .ToDictionary(g=>g.Key,g=>g.First().ExportFiles(),StringComparer.Ordinal);
        string ownedJson=ColorPipelineJson.Write(plan,Reference,_=>throw new RenderContractException("VERIFY_DIRECT_NO_TEXTURE"));
        foreach(var package in packages)
        {
            string folder=Path.Combine(output,Path.GetDirectoryName(package.Key)!);Directory.CreateDirectory(folder);
            foreach(var file in package.Value)File.WriteAllBytes(Path.Combine(folder,file.Key),file.Value);
        }
        var restored=ColorPipelineJson.Read(Encoding.UTF8.GetBytes(ownedJson),output,reference=>PostShaderPackage.LoadFiles(
            packages.TryGetValue(reference,out var files)?files:throw new RenderContractException("VERIFY_DIRECT_PACKAGE_REFERENCE")));
        Check("transparent-direct-owned-byte-roundtrip",ownedJson==ColorPipelineJson.Write(restored,Reference,_=>throw new RenderContractException("VERIFY_DIRECT_NO_TEXTURE"))
            &&restored.InspectHistory().Length==4&&restored.Inspect().Single(p=>p.Id=="user-sprite-temporal-resolve").Samples.Any(s=>s.Resource==image.ResourceId),
            "Exported product bytes and an explicit resolver restore the direct image binding and all four History declarations without a Cook folder.");
        File.WriteAllText(Path.Combine(output,"direct-owned-plan.json"),ownedJson);
        if(legacyOwned is not null)
        {
            var baseline=DevelopmentPipelinePackage.Load(File.ReadAllBytes(legacyOwned)).ColorPipeline??throw new RenderContractException("VERIFY_DIRECT_LEGACY_PLAN_REQUIRED");
            var entries=new[]{"transparentTemporalPackMain","transparentTemporalLayerMain","transparentTemporalResolveMain","transparentTemporalCompositeMain"};
            Check("transparent-direct-old-owned-source-preserved",entries.All(entry=>
                baseline.Passes.Single(p=>p.Shader?.Program.EntryPoint==entry).Shader!.Manifest.SourceSha256
                    ==old.Passes.Single(p=>p.Shader?.Program.EntryPoint==entry).Shader!.Manifest.SourceSha256),
                "All four legacy Temporal generated Source hashes match the supplied previously accepted owned DPV.");
        }
    }

    private static void VfxTransparentDirectShaderGuards()
    {
        var graph=new ShaderGraphBuilder();var foreign=new ShaderGraphBuilder();
        ShaderTemporalSurface Surface(ShaderGraphBuilder g)=>TransparentTemporalSurface.Reproject(g,g.Constant(new Vector4(.5f,.5f,.5f,1)),
            g.Constant(new Vector4(.5f,1,.4f,0)),g.Constant(new Vector4(.5f,1,.4f,0)),g.Constant(.01f));
        var surface=Surface(graph);var otherSurface=Surface(foreign);var current=graph.Constant(Vector4.One,ShaderSemantic.LinearColor);
        var source=graph.Texture2D("directCurrent",ShaderSemantic.LinearColor);var previous=graph.ColorBuffer("directPrevious");var weight=graph.Constant(.5f);
        var resolved=TemporalAntiAliasing.ResolveSurfaceSampled(graph,current,source,previous,surface,weight);
        Reject("transparent-direct-old-entry-stays-buffer",()=>TemporalAntiAliasing.ResolveSurface(graph,current,source,previous,surface,weight));
        Reject("transparent-direct-buffer-source-refused",()=>TemporalAntiAliasing.ResolveSurfaceSampled(graph,current,previous,previous,surface,weight));
        Reject("transparent-direct-numeric-source-refused",()=>TemporalAntiAliasing.ResolveSurfaceSampled(graph,current,graph.StorageBuffer("directNumeric"),previous,surface,weight));
        Reject("transparent-direct-depth-source-refused",()=>TemporalAntiAliasing.ResolveSurfaceSampled(graph,current,graph.Depth2D("directDepth"),previous,surface,weight));
        Reject("transparent-direct-nonlinear-source-refused",()=>TemporalAntiAliasing.ResolveSurfaceSampled(graph,current,graph.Texture2D("directNonColor",ShaderSemantic.None),previous,surface,weight));
        Reject("transparent-direct-current-semantic-refused",()=>TemporalAntiAliasing.ResolveSurfaceSampled(graph,graph.Constant(Vector4.One),source,previous,surface,weight));
        Reject("transparent-direct-image-history-refused",()=>TemporalAntiAliasing.ResolveSurfaceSampled(graph,current,source,graph.Texture2D("directWrongHistory"),surface,weight));
        Reject("transparent-direct-foreign-source-refused",()=>TemporalAntiAliasing.ResolveSurfaceSampled(graph,current,foreign.Texture2D("foreignCurrent"),previous,surface,weight));
        Reject("transparent-direct-foreign-history-refused",()=>TemporalAntiAliasing.ResolveSurfaceSampled(graph,current,source,foreign.ColorBuffer("foreignPrevious"),surface,weight));
        Reject("transparent-direct-foreign-surface-refused",()=>TemporalAntiAliasing.ResolveSurfaceSampled(graph,current,source,previous,otherSurface,weight));
        Reject("transparent-direct-foreign-current-refused",()=>TemporalAntiAliasing.ResolveSurfaceSampled(graph,foreign.Constant(Vector4.One,ShaderSemantic.LinearColor),source,previous,surface,weight));
        Reject("transparent-direct-foreign-weight-refused",()=>TemporalAntiAliasing.ResolveSurfaceSampled(graph,current,source,previous,surface,foreign.Constant(.5f)));
        Check("transparent-direct-typed-sampled-entry",graph.Build("directTypedResolve",resolved.Color).Resources.Any(r=>r.Name==source.Name&&r.Kind=="texture2D"),
            "The explicit sampled entry builds from a linear float4 2D resource; it does not claim an asset-versus-RenderImage origin proof.");
    }

    private sealed record VfxDirectFrame(string Name,float[] Full,float[] Current,float[] Resolved,float[] Final,float[] Motion,float[] Guide);

    private static void VfxTransparentDirectPairGpu(RenderAuthoringJob job,ForwardShaderPaths paths,RenderPipelineSettings settings,
        RenderPipelineShaderPaths effects,string output,PipelineReport report)
    {
        var pairSettings=settings with{RenderWidth=97,RenderHeight=65,OutputWidth=97,OutputHeight=65};
        int width=pairSettings.RenderWidth,height=pairSettings.RenderHeight;
        ForwardCamera Camera(float yaw,float roll)
        {
            var eye=new Vector3(6*MathF.Sin(yaw),0,6*MathF.Cos(yaw));var direction=Vector3.Normalize(-eye);
            var up=Vector3.Transform(Vector3.UnitY,Quaternion.CreateFromAxisAngle(direction,roll));
            var projection=Matrix4x4.CreateOrthographic(.45f*width/height,.45f,.1f,30);projection.M22=-projection.M22;
            return ForwardCamera.Create(eye,Vector3.Zero,new(3,6,4),Vector3.Zero) with
                {Orthographic=true,ViewProjection=Matrix4x4.CreateLookAt(eye,Vector3.Zero,up)*projection,Ambient=.1f,Exposure=1};
        }
        var camera=Camera(0,0);var changed=Camera(.08f,.3f);
        VfxDirectFrame[] Run(bool directLayer,bool zero)
        {
            var fixture=new VfxTemporalFixture(report.BuildHash,tint:zero?Vector3.Zero:null,directLayer:directLayer);
            fixture.Controller.Burst(0,1,1);fixture.Controller.Seek(.5f);var source=fixture.Frame(camera);
            string route=directLayer?"image":"legacy",kind=zero?"zero":"color";var frames=new List<VfxDirectFrame>();
            using var session=job.CreateSession(paths,pairSettings,effects);report.Device=session.DeviceInfo;
            try
            {
                var applied=job.TryApply(session,session.Revision,source,"world",pairSettings,effects,fixture.Compose,VfxTemporalProfile());AtmosphereTeardowns(applied,report);
                Check("transparent-direct-pair-apply-"+route+"-"+kind,applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                session.ResetTemporalHistory("direct-pair-cold");var particles=fixture.Particles!;var view=fixture.View!;var temporal=fixture.Temporal!;
                for(int index=0;index<4;index++)
                {
                    if(index>0){fixture.Controller.Seek(.5f+index*.125f);job.SetParameters(session,session.Revision,particles.Emitter.PassId,particles.WithFrame(fixture.Controller.Frame()));}
                    var frame=session.Draw(fixture.Frame(index==3?changed:camera).ToForwardFrameInput());
                    Check("transparent-direct-normal-no-transfer-"+route+"-"+kind+"-"+index,frame.ColorRgba.Length==0
                        &&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Normal draw transfers no image or particle records; subsequent reads are explicit diagnostics.");
                    if(directLayer)
                    {
                        string layer=view.TransparentColor.ResourceId;var graph=frame.Graph;
                        int raster=Array.FindIndex(graph.Passes,p=>p.Id=="transparent-pass");
                        string[] readers=["user-sprite-temporal-resolve","user-sprite-temporal-compose"];
                        // The first image reader needs the color-write transition. The second reader retains
                        // compute-sampled-read access, so the Graph correctly omits a redundant read/read barrier.
                        Check("transparent-direct-native-layer-read-"+kind+"-"+index,raster>=0
                            &&graph.Passes[raster].Accesses.Any(a=>a.ResourceId==layer&&a.Access=="color-write")
                            &&readers.All(id=>Array.FindIndex(graph.Passes,p=>p.Id==id)>raster
                                &&graph.Passes.Single(p=>p.Id==id).Accesses.Any(a=>a.ResourceId==layer&&a.Access=="compute-sampled-read")
                                &&graph.Passes.Single(p=>p.Id==id).SourceSymbol=="ColorPipelineBuilder.Shader"
                                &&graph.Passes.Single(p=>p.Id==id).ShaderSha256.Length==64
                                &&frame.ExecutedBarriers.Any(b=>b.Plan.BeforePass==id&&b.Plan.NextAccess=="compute-write"
                                    &&graph.Passes.Single(p=>p.Id==id).Accesses.Any(a=>a.ResourceId==b.Plan.ResourceId&&a.Access=="compute-write")
                                    &&b.ImageHandle==0&&b.BufferHandle!=0&&b.Execution=="vkCmdPipelineBarrier-buffer"))
                            &&frame.ExecutedBarriers.Any(b=>b.Plan.ResourceId==layer&&b.Plan.BeforePass==readers[0]
                                &&b.Plan.PreviousAccess=="color-write"&&b.Plan.NextAccess=="compute-sampled-read"
                                &&b.Plan.SourceMask=="color-write"&&b.Plan.DestinationMask=="shader-read"
                                &&b.ImageHandle!=0&&b.BufferHandle==0&&b.SourceAccess!=0&&b.DestinationAccess!=0&&b.Execution=="vkCmdPipelineBarrier-image"),
                            "Both actual shader passes read the native layer after Raster; a native image receipt proves its color-attachment-write to compute-sampled-read transition before resolve.");
                    }
                    frames.Add(new(index==0?"cold":index==3?"camera-change":"warm-"+index,
                        session.ReadPipelineTensor(view.Color.ResourceId),VfxTemporalCurrentLayer(fixture,session),
                        session.ReadPipelineTensor(temporal.ResolvedLayer!.ResourceId),session.ReadPipelineTensor(temporal.Color.ResourceId),
                        session.ReadPipelineImage(view.TransparentMotion.ResourceId),session.ReadPipelineImage(view.TransparentGuide.ResourceId)));
                }
                File.WriteAllBytes(Path.Combine(output,"direct-pair-"+route+"-"+kind+".dpv"),job.SaveCurrent(session));
                Check("transparent-direct-pair-history-"+route+"-"+kind,session.InspectColorHistory().Length==4
                    &&session.InspectColorHistory().All(h=>h.Valid),"Both routes advance two Shared and two View Histories without changing their budget.");
            }
            finally{session.Dispose();report.Teardowns.Add(session.Resources());}
            return frames.ToArray();
        }
        foreach(bool zero in new[]{false,true})
        {
            var legacy=Run(false,zero);var direct=Run(true,zero);string kind=zero?"zero":"color";
            for(int index=0;index<legacy.Length;index++)
            {
                var a=legacy[index];var b=direct[index];double error=new[]{VfxDirectError(a.Full,b.Full),VfxDirectError(a.Current,b.Current),
                    VfxDirectError(a.Resolved,b.Resolved),VfxDirectError(a.Final,b.Final),VfxDirectError(a.Motion,b.Motion),VfxDirectError(a.Guide,b.Guide)}.Max();
                Check("transparent-direct-pair-"+kind+"-"+a.Name,error<.00005,"Sequential owners at the same clock/Camera match raw HDR, current/resolved layer, final HDR and both guides; maximum error="+error);
                bool alpha=Enumerable.Range(0,width*height).All(pixel=>a.Final[pixel*4+3]==a.Full[pixel*4+3]
                    &&b.Final[pixel*4+3]==b.Full[pixel*4+3]&&a.Resolved[pixel*4+3]==a.Current[pixel*4+3]&&b.Resolved[pixel*4+3]==b.Current[pixel*4+3]);
                Check("transparent-direct-alpha-"+kind+"-"+a.Name,alpha,"Resolve preserves current layer alpha; final composition preserves current full-frame alpha exactly.");
                if(zero)Check("transparent-direct-zero-background-"+a.Name,VfxDirectRgbMaximum(b.Current)<.000001
                    &&VfxDirectRgbMaximum(b.Resolved)<.000001&&VfxDirectError(b.Full,b.Final)<.00001,
                    "Zero-RGB smoke retains the current attenuated opaque background without importing a moving old background donor.");
            }
            int edges=0;double edgeError=0;
            for(int pixel=0;pixel<width*height;pixel++)
            {
                if(pixel%width!=0&&pixel%width!=width-1&&pixel/width!=0&&pixel/width!=height-1)continue;
                if(direct[2].Current[pixel*4+3]>.01f)edges++;
                for(int channel=0;channel<4;channel++)edgeError=Math.Max(edgeError,Math.Abs(legacy[2].Resolved[pixel*4+channel]-direct[2].Resolved[pixel*4+channel]));
            }
            Check("transparent-direct-covered-rectangle-edge-"+kind,width!=height&&width%2==1&&height%2==1&&edges>=4&&edgeError<.00005,
                "A clipped sprite covers the rectangular render border and exercises nearest/clamp 3x3 reads there; covered="+edges+" error="+edgeError);
            Check("transparent-direct-cold-warm-camera-"+kind,Enumerable.Range(0,width*height).All(pixel=>direct[0].Motion[pixel*4+3]==0)
                &&Enumerable.Range(0,width*height).Count(pixel=>direct[2].Guide[pixel*4+2]>.01f&&direct[2].Motion[pixel*4+3]==1)>=8
                &&VfxDirectError(direct[2].Motion,direct[3].Motion)>.0001,
                "Cold correspondence is invalid, warm covered points are valid, and an actual roll/yaw change updates the previous-point reprojection.");
        }
        Check("transparent-direct-pair-owner-reclaim",report.Teardowns.All(r=>r.Created==r.Destroyed&&r.Live==0&&r.AllocationBytes==0),
            "Sequential accepted/candidate owners reclaim all tracked native allocations after the diagnostic comparisons.");
    }

    private static double VfxDirectError(float[] a,float[] b)
    {
        if(a.Length!=b.Length||a.Any(v=>!float.IsFinite(v))||b.Any(v=>!float.IsFinite(v)))return double.PositiveInfinity;
        double error=0;for(int i=0;i<a.Length;i++)error=Math.Max(error,Math.Abs(a[i]-b[i]));return error;
    }
    private static double VfxDirectRgbMaximum(float[] values)
    {
        double maximum=0;for(int i=0;i<values.Length;i++)if(i%4!=3)maximum=Math.Max(maximum,Math.Abs(values[i]));return maximum;
    }
}
