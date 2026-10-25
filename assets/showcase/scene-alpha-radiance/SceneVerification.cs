using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Samples.AlphaRadiance;
public static class SceneVerification
{
    public const int CheckCount=34;
    public static string Run()
    {
        var checks=new List<string>();
        void Check(bool ok,string name){if(!ok)throw new Exception(name);checks.Add(name);}
        void Reject(Action act,string name){bool refused=false;try{act();}catch(RenderContractException){refused=true;}Check(refused,name);}
        var demo=new SceneDemo();string initial=demo.Web.PacketJson;
        using var packet=JsonDocument.Parse(initial);var body=packet.RootElement.GetProperty("scene");
        Check(packet.RootElement.GetProperty("schemaVersion").GetInt32()==7,"explicit alpha packet schema7");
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
        var document=RenderSceneDocument.FromScene(frame);var restored=RenderSceneDocumentJson.Parse(document.CanonicalJson);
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
        Check(RenderSceneDocument.FromScene(frame).Check(demo.Plan,"webgpu",RenderTargetSupport.RenderAuthoringWebGpuProfile).CanExecute,"common Web target supports Deferred alpha");
        Check(RenderSceneDocument.FromScene(frame).Check(demo.Plan,"windows").Diagnostics.Any(d=>d.Code=="TARGET_COMMON_GBUFFER_BACKEND_UNIMPLEMENTED"),"Windows requires explicit distributed Cook adapter");
        Check(!RenderSceneDocument.FromScene(frame with{Instances=frame.Instances.Where(i=>i.ObjectId!=5).ToArray()}).Check(demo.Plan,"webgpu",RenderTargetSupport.RenderAuthoringWebGpuProfile).CanExecute,"missing selected alpha fails before GPU mutation");
        Check(MaterialShaderAuthoring.IsStraightAlpha(demo.Plan.InspectPasses()[1].Program!),"dedicated straight-alpha surface IR");
        var authored=demo.Plan.InspectPasses()[1].Program!;
        Check(authored.SurfaceOutputs!.LightingRadiance is not null,"authored transparent radiance retained");
        Check(authored.Resources.Length==0,"no hidden light table or shadow inheritance");
        Check(authored.IrSha256!=MaterialShaderAuthoring.StraightAlphaFragment().IrSha256,"custom and default transparent shaders are distinct");
        Check(ShaderProgram.ParseJson(authored.CanonicalJson).IrSha256==authored.IrSha256,"custom alpha IR exact roundtrip");
        Reject(()=>{var g=new ShaderGraphBuilder();var c=g.Input<ShaderFloat4>("sampled",ShaderSemantic.LinearColor);var r=g.Uniform<ShaderFloat>("extra");g.BuildStraightAlphaSurface("badBound",new(c,r,r,g.Constant(Vector3.Zero,ShaderSemantic.LinearColor),g.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal)));},"external alpha uniforms remain explicitly unsupported");
        Check(MaterialShaderAuthoring.StraightAlphaFragment().SurfaceOutputs!.LightingRadiance is null,"default light response stays available");
        if(checks.Count!=CheckCount)throw new Exception("CHECK_COUNT");
        using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();w.WriteString("status","passed");w.WriteStartArray("checks");foreach(string c in checks)w.WriteStringValue(c);w.WriteEndArray();
            foreach(var item in new[]{("packet",initial),("near",near),("far",far),("moved",moved),("reverse",reverse)}){w.WritePropertyName(item.Item1);w.WriteRawValue(item.Item2);}w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
