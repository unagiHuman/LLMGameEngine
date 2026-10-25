using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Samples.ShadowFollow;
public static class SceneVerification
{
    public const int CheckCount=76;
    public static string Run()
    {
        var checks=new List<string>();
        void Check(bool ok,string name){if(!ok)throw new Exception(name);checks.Add(name);}
        void Reject(Action act,string name){bool refused=false;try{act();}catch(RenderContractException){refused=true;}Check(refused,name);}
        var demo=new SceneDemo(){FollowShadows=false};string initial=demo.Web.PacketJson;
        using var packet=JsonDocument.Parse(initial);var body=packet.RootElement.GetProperty("scene");
        Check(packet.RootElement.GetProperty("schemaVersion").GetInt32()==9,"explicit material Scene Light table packet schema9");
        Check(body.GetProperty("meshes").GetArrayLength()==5,"public owned PrimitiveFactory meshes");
        Check(body.GetProperty("materials").GetArrayLength()==7,"opaque alpha and additive materials");
        var frame=demo.Frame(new(6,4,8),-.55f,-.3f,16f/9,0).ToForwardFrameInput().Scene;
        Check(frame.Instances.Length==7&&frame.Materials.Count(m=>RenderSceneTransparency.IsSorted(m.Blend))==3,"three alpha objects share one mixed queue");
        var originalIds=frame.Instances.Select(i=>i.ObjectId).ToArray();
        var order=RenderSceneTransparency.Sort(frame).Select(i=>i.ObjectId).ToArray();
        Check(order.SequenceEqual(new uint[]{6,5,7}),"perspective back to front across material IDs");
        var reversed=demo.Frame(new(0,3,-10),MathF.PI,-.1f,16f/9,0).ToForwardFrameInput().Scene;
        Check(RenderSceneTransparency.Sort(reversed).Select(i=>i.ObjectId).SequenceEqual(new uint[]{7,5,6}),"camera reversal changes transparent order");
        var ties=frame with{Instances=frame.Instances.Select(i=>i with{World=Matrix4x4.Identity}).ToArray()};
        Check(RenderSceneTransparency.Sort(ties).Select(i=>i.ObjectId).SequenceEqual(new uint[]{5,6,7}),"equal depth uses stable ObjectId");
        Check(frame.Instances.Select(i=>i.ObjectId).SequenceEqual(originalIds),"sort leaves author instance array intact");
        var document=RenderSceneDocument.FromScene(frame,shadowEnabled:true,shadowSceneId:SurfaceRecipe.SceneId);var restored=RenderSceneDocumentJson.Parse(document.CanonicalJson);
        Check(restored.CanonicalJson==document.CanonicalJson,"alpha material and texture save roundtrip bytes");
        Check(!restored.ToForwardScene().Materials.Single(m=>m.Id=="cyan").BaseTexture!.Opaque,"straight texture alpha retained");
        var invalid=frame with{Materials=frame.Materials.Select(m=>m.Id=="red"?m with{BaseColorLinear=new(1,0,0,float.NaN)}:m).ToArray()};
        string before=demo.Web.FrameJson;long revision=demo.Web.Revision;
        Reject(()=>demo.Web.Update(invalid),"nonfinite alpha rejected");
        Check(before==demo.Web.FrameJson&&revision==demo.Web.Revision,"invalid frame preserves accepted Web generation");
        Reject(()=>(frame with{Instances=frame.Instances.Select(i=>i.ObjectId==5?i with{CastShadow=true}:i).ToArray()}).Validate(),"transparent shadow explicitly rejected");
        var badWorld=Matrix4x4.Identity;badWorld.M14=.1f;
        Reject(()=>(frame with{Instances=frame.Instances.Select(i=>i.ObjectId==5?i with{World=badWorld}:i).ToArray()}).Validate(),"projective alpha World rejected");
        var color=frame.Materials.Single(m=>m.Id=="red");
        Reject(()=>(color with{BaseColorLinear=new(1,0,0,1.01f)}).Validate(),"alpha above one rejected");
        Reject(()=>(color with{Blend=ForwardMaterialBlend.Opaque}).Validate(),"opaque factor alpha remains rejected");
        var ortho=frame with{Camera=frame.Camera with{Orthographic=true,ViewProjection=Matrix4x4.Identity}};
        Check(RenderSceneTransparency.Sort(ortho).Select(i=>i.ObjectId).SequenceEqual(new uint[]{7,5,6}),"orthographic uses clip Z depth");
        demo.ShowTransparency=false;var hidden=demo.Frame(new(6,4,8),-.55f,-.3f,16f/9,0).ToForwardFrameInput().Scene;
        Check(hidden.Materials.Where(m=>RenderSceneTransparency.IsSorted(m.Blend)).All(m=>m.BaseColorLinear.W==0),"zero coverage changes values while retaining owners");demo.ShowTransparency=true;
        string near=demo.Capture(new(6,4,8),-.55f,-.3f,16f/9,0),far=demo.Capture(new(16,10,24),-.55f,-.3f,16f/9,0),moved=demo.Capture(new(5,4,7),-.4f,-.2f,16f/9,64),reverse=demo.Capture(new(0,3,-10),MathF.PI,-.1f,16f/9,0);
        Check(near!=far&&near!=moved,"near far and mouse camera frames differ");
        Check(demo.Web.PacketJson==initial,"static resource packet remains immutable");
        Check(JsonDocument.Parse(demo.Plan.CanonicalJson).RootElement.GetProperty("schemaVersion").GetInt32()==11,"explicit sorted-alpha plan schema11");
        Check(demo.Plan.InspectPasses().Select(p=>p.Kind).SequenceEqual(new[]{"gbuffer-lighting","sorted-alpha-layer","tone"}),"alpha after lighting before Tone");
        Check(RenderAuthoringPlanJson.Parse(demo.Plan.CanonicalJson).CanonicalJson==demo.Plan.CanonicalJson,"plan full canonical roundtrip");
        Check(demo.Plan.InspectPasses()[1].TransparentSelection!.ObjectIds.SequenceEqual(new uint[]{5,6,7}),"explicit alpha subset retained");
        Check(RenderSceneDocument.FromScene(frame,shadowEnabled:true,shadowSceneId:SurfaceRecipe.SceneId).Check(demo.Plan,"webgpu",RenderTargetSupport.RenderAuthoringWebGpuProfile).CanExecute,"common Web target supports Deferred alpha");
        Check(RenderSceneDocument.FromScene(frame,shadowEnabled:true,shadowSceneId:SurfaceRecipe.SceneId).Check(demo.Plan,"windows").Diagnostics.Any(d=>d.Code=="TARGET_COMMON_GBUFFER_BACKEND_UNIMPLEMENTED"),"Windows requires explicit distributed Cook adapter");
        Check(!RenderSceneDocument.FromScene(frame with{Instances=frame.Instances.Where(i=>i.ObjectId!=5).ToArray()},shadowEnabled:true,shadowSceneId:SurfaceRecipe.SceneId).Check(demo.Plan,"webgpu",RenderTargetSupport.RenderAuthoringWebGpuProfile).CanExecute,"missing selected alpha fails before GPU mutation");
        Check(MaterialShaderAuthoring.IsStraightAlpha(demo.Plan.InspectPasses()[1].Program!),"dedicated straight-alpha surface IR");
        var authored=demo.Plan.InspectPasses()[1].Program!;
        Check(authored.SurfaceOutputs!.LightingRadiance is not null,"authored transparent radiance retained");
        Check(authored.Resources.Length==3&&authored.Resources.Any(r=>RenderShadowSampling.IsShadow(r.Kind)),"explicit normal texture, Scene Light table and owned shadow resources");
        Check(authored.IrSha256!=MaterialShaderAuthoring.StraightAlphaFragment().IrSha256,"custom and default transparent shaders are distinct");
        Check(ShaderProgram.ParseJson(authored.CanonicalJson).IrSha256==authored.IrSha256,"custom alpha IR exact roundtrip");
        Reject(()=>MaterialShaderAuthoring.ValidateBinding(authored,new MaterialProgramBinding("alpha")),"missing typed alpha resource inputs rejected");
        Check(MaterialShaderAuthoring.StraightAlphaFragment().SurfaceOutputs!.LightingRadiance is null,"default light response stays available");
        Check(!RenderSceneDocument.FromScene(frame with{Materials=frame.Materials.Select(m=>m.Id=="box-material"?m with{ProgramBinding=SurfaceRecipe.AlphaBinding()}:m).ToArray()},shadowEnabled:true,shadowSceneId:SurfaceRecipe.SceneId).Check(demo.Plan,"webgpu",RenderTargetSupport.RenderAuthoringWebGpuProfile).CanExecute,"opaque material cannot use alpha phase program");
        Check(frame.Materials.Where(m=>RenderSceneTransparency.IsSorted(m.Blend)).All(m=>m.ProgramBinding?.ProgramId=="alpha"),"every alpha material owns exact phase binding");
        Check(demo.Plan.InspectShadows().Length==1,"one opaque producer shared by lighting and alpha");
        bool Accepted(ForwardScene candidate)=>RenderSceneDocument.FromScene(candidate,shadowEnabled:true,shadowSceneId:SurfaceRecipe.SceneId).Check(demo.Plan,"webgpu",RenderTargetSupport.RenderAuthoringWebGpuProfile).CanExecute;
        Check(!Accepted(frame with{Materials=frame.Materials.Select(m=>m.Id=="red"?m with{ProgramBinding=null}:m).ToArray()}),"missing bound alpha material rejected before GPU");
        Check(!Accepted(frame with{Materials=frame.Materials.Select(m=>m.Id=="red"?m with{ProgramBinding=SurfaceRecipe.Binding()}:m).ToArray()}),"wrong named alpha program rejected before GPU");
        Reject(()=>{var b=new RenderAuthoringBuilder();var gb=b.GBuffer("g",RenderGBufferLayout.StandardHalf);var l=b.GBufferLightingBound("light",gb,SurfaceRecipe.LightingProgram(),SurfaceRecipe.LightingBinding());var a=b.SortedAlphaLayer("alpha",l,gb,RenderAuthoringSceneSelection.Include(5),SurfaceRecipe.AlphaFragment());b.Build(b.ToneMap("tone",a));},"bound phase requires explicit named program");
        Reject(()=>MaterialShaderAuthoring.ValidateBinding(authored,new("alpha",uniforms:new Dictionary<string,float[]>{{"gain",[1]}},textures:new Dictionary<string,Texture2DAsset>{{"normalMap",new(1,1,[128,128,255,255],TextureColorSpace.Srgb)}},shadows:SurfaceRecipe.AlphaBinding().Shadows)),"alpha normal texture color space validated");
        demo.CastShadows=false;var unshadowed=demo.Frame(new(6,4,8),-.55f,-.3f,16f/9,0).ToForwardFrameInput().Scene;Check(unshadowed.Instances.All(i=>!i.CastShadow),"opaque shadow caster switch preserves transparent noncasters");demo.CastShadows=true;
        var ng=new ShaderGraphBuilder();var nc=ng.Scale(ng.Input<ShaderFloat4>("sampled",ShaderSemantic.LinearColor),ng.Uniform<ShaderFloat>("gain"));var nf=ng.BuildBoundStraightAlphaSurface("noShadow",new(nc,ng.Constant(0f),ng.Constant(.5f),ng.Constant(Vector3.Zero,ShaderSemantic.LinearColor),ng.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal)));
        var nb=new RenderAuthoringBuilder();nb.MaterialProgram(SurfaceRecipe.ProgramId,SurfaceRecipe.Fragment());nb.MaterialProgram("alpha",nf);var ns=nb.GBuffer("surface",RenderGBufferLayout.StandardHalf);var lg=new ShaderGraphBuilder();var lp=lg.CurrentPixel(lg.GBufferSurface());var lf=lg.Build("unshadowed",lg.Compose(lg.DirectLighting(lp.Surface,lp.WorldPosition,lp.ViewDirection),lg.Constant(1f)));var nl=nb.GBufferLightingBound("lighting",ns,lf,new(lighting:new RenderLighting([RenderLight.Directional("sun",Vector3.UnitY,Vector3.One,2,false)])));var na=nb.SortedAlphaLayer("alpha",nl,ns,RenderAuthoringSceneSelection.Include(5,6,7),nf);var np=nb.Build(nb.ToneMap("tone",na));
        var noShadowScene=frame with{DirectionalShadowSelectionCamera=null,Materials=frame.Materials.Select(m=>RenderSceneTransparency.IsSorted(m.Blend)?m with{ProgramBinding=new("alpha",uniforms:new Dictionary<string,float[]>{{"gain",[1]}})}:m).ToArray()};using var nsPacket=JsonDocument.Parse(RenderSceneDocument.FromScene(noShadowScene).ToWebGpuPacketJson(np));Check(nsPacket.RootElement.GetProperty("schemaVersion").GetInt32()==8&&nsPacket.RootElement.GetProperty("scene").TryGetProperty("instanceCapacity",out _)&&!nsPacket.RootElement.GetProperty("scene").GetProperty("frame").TryGetProperty("shadow",out _),"bound uniform-only packet schema8 retains explicit capacity without a shadow producer");
        Check(document.JsonSchemaVersion==6,"owned Light table document schema6");
        Check(frame.Materials.Where(m=>RenderSceneTransparency.IsSorted(m.Blend)).All(m=>m.ProgramBinding!.Lighting!.Count==3),"each alpha material owns Directional Point Spot table");
        Check(body.GetProperty("materials").EnumerateArray().Where(m=>m.GetProperty("blend").GetString()!="Opaque").All(m=>m.GetProperty("program").GetProperty("lighting").GetProperty("definition").GetProperty("lights").GetArrayLength()==3),"all three typed lights exported");
        Reject(()=>MaterialShaderAuthoring.ValidateBinding(authored,SurfaceRecipe.AlphaBinding().WithLighting(null)),"missing material light table rejected");
        var sun=SurfaceRecipe.Sun();
        Reject(()=>MaterialShaderAuthoring.ValidateBinding(authored,SurfaceRecipe.AlphaBinding().WithLighting(new RenderLighting([RenderLight.Directional(sun.Id,Vector3.UnitY,Vector3.One,3,true)]))),"shadow direction mismatch rejected");
        Check(SurfaceRecipe.AlphaBinding().WithLighting(new RenderLighting()).StaticContentSha256==SurfaceRecipe.AlphaBinding().StaticContentSha256,"light value update preserves static material identity");
        Check(SurfaceRecipe.AlphaBinding().WithLighting(new RenderLighting()).ContentSha256!=SurfaceRecipe.AlphaBinding().ContentSha256,"light value update changes owned material identity");
        var sg=new ShaderGraphBuilder();var sc=new ShaderMaterialSurface(sg.Input<ShaderFloat4>("sampled",ShaderSemantic.LinearColor),sg.Constant(0f),sg.Constant(.5f),sg.Constant(Vector3.Zero,ShaderSemantic.LinearColor),sg.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal));var sf=sg.BuildBoundStraightAlphaSurface("lightsOnly",sc with{LightingRadiance=sg.DirectLighting(sc,sg.Input<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition),sg.Input<ShaderFloat3>("worldViewDirection",ShaderSemantic.WorldDirection))});
        var sb=new RenderAuthoringBuilder();sb.MaterialProgram(SurfaceRecipe.ProgramId,SurfaceRecipe.Fragment());sb.MaterialProgram("alpha",sf);var ss=sb.GBuffer("surface",RenderGBufferLayout.StandardHalf);var sl=sb.GBufferLightingBound("lighting",ss,lf,new(lighting:new RenderLighting([RenderLight.Directional("sun",Vector3.UnitY,Vector3.One,2,false)])));var sa=sb.SortedAlphaLayer("alpha",sl,ss,RenderAuthoringSceneSelection.Include(5,6,7),sf);var sp=sb.Build(sb.ToneMap("tone",sa));
        var lightOnly=frame with{DirectionalShadowSelectionCamera=null,Materials=frame.Materials.Select(m=>RenderSceneTransparency.IsSorted(m.Blend)?m with{ProgramBinding=new("alpha",lighting:new RenderLighting([RenderLight.Point("fill",new(1,3,2),Vector3.One,20,10)]))}:m).ToArray()};var sd=RenderSceneDocument.FromScene(lightOnly);using var lightPacket=JsonDocument.Parse(sd.ToWebGpuPacketJson(sp));
        Check(lightPacket.RootElement.GetProperty("schemaVersion").GetInt32()==9&&!lightPacket.RootElement.GetProperty("scene").GetProperty("frame").TryGetProperty("shadow",out _),"Light table without Shadow uses schema9 and no hidden producer");
        Check(RenderSceneDocumentJson.Parse(sd.CanonicalJson).CanonicalJson==sd.CanonicalJson,"unshadowed material Light table exact save roundtrip");
        var cascade=SurfaceRecipe.Shadow();
        Check(cascade.IsCascaded&&cascade.CascadeCount==3&&cascade.Filter==RenderShadowFilter.Interpolated,"three explicit interpolated cascade maps");
        Check(RenderShadowSampling.RequiresCascades(authored),"transparent IR requests the cascade sampler ABI");
        var shadowBytes=Convert.FromBase64String(body.GetProperty("materials").EnumerateArray().First(m=>m.GetProperty("id").GetString()=="red").GetProperty("program").GetProperty("shadows")[0].GetProperty("uniformDataBase64").GetString()!);var shadowValues=Enumerable.Range(0,shadowBytes.Length/4).Select(i=>BitConverter.ToSingle(shadowBytes,i*4)).ToArray();
        Check(shadowBytes.Length==384,"transparent cascade exports 384byte owned parameters");
        Check(shadowValues[92]==3&&shadowValues[93]==0&&shadowValues[94]==2&&new[]{16,36,56,76}.All(i=>shadowValues[i]==2),"cascade count interval and material Light ordinal exact");
        Check(cascade.MatchesSelectionView(frame.DirectionalShadowSelectionCamera!)&&cascade.MatchesSelectionView(reversed.DirectionalShadowSelectionCamera!),"display camera moves with explicit captured cascade selection Camera");
        Check(MathF.Abs(cascade.BlendWidth(0)-.3f)<1e-6f&&MathF.Abs(cascade.BlendWidth(1)-.3f)<1e-6f,"both cascade boundaries retain the declared blend width");
        Check(new Vector4(shadowValues[80],shadowValues[81],shadowValues[82],shadowValues[83])==new Vector4(-cascade.SelectionView.M13,-cascade.SelectionView.M23,-cascade.SelectionView.M33,-cascade.SelectionView.M43),"world position uses captured ViewDepth selection plane");
        var priorFrame=demo.Web.FrameJson;long priorRevision=demo.Web.Revision;
        Reject(()=>demo.Web.Update(frame with{DirectionalShadowSelectionCamera=SurfaceRecipe.SelectionCamera() with{Eye=new(1,3,12)}}),"unrefitted selection Camera rejected");
        Check(demo.Web.FrameJson==priorFrame&&demo.Web.Revision==priorRevision,"selection rejection preserves accepted frame and revision");
        var single=new RenderDirectionalShadow("sun-map",SurfaceRecipe.SceneId,SurfaceRecipe.Sun(),cascade.Cascades[0].ViewProjection,1024,.0008f,1,RenderShadowFilter.Interpolated);
        Reject(()=>MaterialShaderAuthoring.ValidateBinding(authored,SurfaceRecipe.AlphaBinding().WithShadows(new Dictionary<string,RenderDirectionalShadow>{{"sunShadow",single}})),"single map binding cannot satisfy cascade Fragment");
        demo.CascadeBoundary=1;string boundaryA=demo.Capture(new(6,4,8),-.55f,-.3f,16f/9,0);var af=demo.Frame(new(6,4,8),-.55f,-.3f,16f/9,0).ToForwardFrameInput().Scene;Check(af.Instances.Single(i=>i.ObjectId==5).World.M43==2.5f,"transparent receiver reaches first split center");
        demo.CascadeBoundary=2;string boundaryB=demo.Capture(new(6,4,8),-.55f,-.3f,16f/9,0);var bf=demo.Frame(new(6,4,8),-.55f,-.3f,16f/9,0).ToForwardFrameInput().Scene;Check(bf.Instances.Single(i=>i.ObjectId==5).World.M43==1f,"transparent receiver reaches second split center");demo.CascadeBoundary=0;
        var follow=new SceneDemo(){FollowShadows=true};string followNear=follow.Capture(new(6,4,8),-.55f,-.3f,16f/9,0);var nearShadow=follow.ShadowValues!;
        var followFrame=follow.Frame(new(6,4,8),-.55f,-.3f,16f/9,0);var refitPlan=follow.Plan.WithDirectionalShadowValues(nearShadow);
        Check(nearShadow.MatchesSelectionView(followFrame.Camera),"follow selection is the display Camera");
        Check(refitPlan.InspectShadows()[0].Definition.ContentSha256==nearShadow.ContentSha256&&nearShadow.HasSameLayout(SurfaceRecipe.Shadow()),"refit changes only same-layout CPU intent");
        Check(RenderSceneDocument.FromScene(followFrame.ToForwardFrameInput().Scene,shadowEnabled:true,shadowSceneId:SurfaceRecipe.SceneId).Check(refitPlan,"webgpu",RenderTargetSupport.RenderAuthoringWebGpuProfile).CanExecute,"refitted Scene and Plan pass target validation");
        string followFar=follow.Capture(new(16,10,24),-.55f,-.3f,16f/9,0);var farShadow=follow.ShadowValues!;
        Check(nearShadow.Cascades.Zip(farShadow.Cascades).All(p=>p.First.ViewProjection!=p.Second.ViewProjection),"all cascade projections follow Camera translation");
        Check(nearShadow.Cascades.Zip(farShadow.Cascades).All(p=>p.First.Id==p.Second.Id&&p.First.Size==p.Second.Size&&p.First.NearDepth==p.Second.NearDepth&&p.First.FarDepth==p.Second.FarDepth),"refit preserves map IDs sizes and split layout");
        using var followJson=JsonDocument.Parse(followNear);Check(followJson.RootElement.GetProperty("shadow").GetProperty("values").GetProperty("cascades").GetArrayLength()==3,"frame carries bounded owned Shadow values");
        string initialPacket=follow.Web.PacketJson;follow.Capture(new(7,4,8),-.4f,-.25f,16f/9,0);Check(follow.Web.PacketJson==initialPacket,"frame-only updates preserve initial packet and resources");
        string held=follow.Web.FrameJson;long heldRevision=follow.Web.Revision;var current=follow.Frame(new(7,4,8),-.4f,-.25f,16f/9,0).ToForwardFrameInput().Scene;var currentValues=follow.ShadowValues!;
        Reject(()=>follow.Web.Update(current,currentValues.WithFilter(RenderShadowFilter.Nearest)),"value update rejects filter layout changes");
        Check(follow.Web.FrameJson==held&&follow.Web.Revision==heldRevision,"layout rejection holds frame and revision");
        Reject(()=>follow.Web.Update(current with{DirectionalShadowSelectionCamera=SurfaceRecipe.SelectionCamera()},currentValues),"refit update rejects mismatched selection Camera");
        Reject(()=>follow.Web.Update(current with{Materials=current.Materials.Select(m=>RenderSceneTransparency.IsSorted(m.Blend)?m with{ProgramBinding=m.ProgramBinding!.WithUniforms(new Dictionary<string,float[]>{{"gain",[.8f]}})}:m).ToArray()},currentValues),"Shadow update does not authorize other material resources");
        Check(follow.Capture(new(6,4,8),-.55f,-.3f,16f/9,0)==followNear,"near Camera restoration yields exact refitted Frame JSON");
        if(checks.Count!=CheckCount)throw new Exception("CHECK_COUNT");
        using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();w.WriteString("status","passed");w.WriteStartArray("checks");foreach(string c in checks)w.WriteStringValue(c);w.WriteEndArray();
            foreach(var item in new[]{("packet",initial),("near",near),("far",far),("moved",moved),("reverse",reverse)}){w.WritePropertyName(item.Item1);w.WriteRawValue(item.Item2);}
            w.WriteStartObject("followFrames");w.WritePropertyName("near");w.WriteRawValue(followNear);w.WritePropertyName("far");w.WriteRawValue(followFar);w.WriteEndObject();
            w.WritePropertyName("boundaryA");w.WriteRawValue(boundaryA);w.WritePropertyName("boundaryB");w.WriteRawValue(boundaryB);
            w.WriteStartObject("variants");foreach(var variant in new[]{("dim",.2f,false),("flat",1.2f,true),("invalid",-1f,false)}){var variantScene=frame with{Materials=frame.Materials.Select(m=>RenderSceneTransparency.IsSorted(m.Blend)?m with{ProgramBinding=SurfaceRecipe.AlphaBinding(variant.Item2,variant.Item3)}:m).ToArray()};w.WritePropertyName(variant.Item1);w.WriteRawValue(RenderSceneDocument.FromScene(variantScene,shadowEnabled:true,shadowSceneId:SurfaceRecipe.SceneId).ToWebGpuPacketJson(demo.Plan));}w.WriteEndObject();
            // The exported Host text ABI is bounded at 1 MiB. Keep shared meshes/frame once;
            // all changed material definitions and GPU bytes still come from the public C# packet.
            w.WriteStartObject("lightVariants");foreach(var type in new[]{RenderLightType.Directional,RenderLightType.Point,RenderLightType.Spot}){var lights=SurfaceRecipe.LightsWithout(type);var changed=frame with{Materials=frame.Materials.Select(m=>RenderSceneTransparency.IsSorted(m.Blend)?m with{ProgramBinding=SurfaceRecipe.AlphaBinding(lighting:lights)}:m).ToArray()};using var proof=JsonDocument.Parse(RenderSceneDocument.FromScene(changed,shadowEnabled:true,shadowSceneId:SurfaceRecipe.SceneId).ToWebGpuPacketJson(demo.Plan));w.WritePropertyName("no-"+type.ToString().ToLowerInvariant());proof.RootElement.GetProperty("scene").GetProperty("materials").WriteTo(w);}w.WriteEndObject();w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
