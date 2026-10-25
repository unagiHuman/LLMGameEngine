using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Samples.BrowserSurface;

public static class SceneVerification
{
    public static string Run()
    {
        var checks=new List<string>();
        void Check(bool value,string name){if(!value)throw new Exception(name);checks.Add(name);}
        var demo=new SceneDemo(){CrossfadeLod=false,AnimateLights=true};string initial=demo.Web.PacketJson;
        using var packet=JsonDocument.Parse(initial);var scene=packet.RootElement.GetProperty("scene");
        Check(scene.GetProperty("meshes").GetArrayLength()==8,"public PrimitiveFactory meshes including owned LOD levels");
        Check(scene.GetProperty("materials").GetArrayLength()==6&&scene.GetProperty("materials").EnumerateArray().Any(m=>m.GetProperty("texture").GetProperty("width").GetInt32()==2),"public materials and owned texture");
        Check(scene.GetProperty("frame").GetProperty("instances").GetArrayLength()==6,"SceneGraph bound instances");
        Check(scene.GetProperty("materials").EnumerateArray().All(m=>new[]{"surface","emitter"}.Contains(m.GetProperty("program").GetProperty("id").GetString())),"owned custom Shader Graph material");
        Check(demo.Plan.InspectShadows().Single().Definition.Filter==RenderShadowFilter.Interpolated&&scene.GetProperty("frame").GetProperty("shadow").GetProperty("sceneId").GetString()==SurfaceRecipe.SceneId,"owned interpolated shadow producer");
        Check(SurfaceRecipe.Fragment().Resources.Any(r=>r.Name=="normalMap")&&SurfaceRecipe.Sun().CastShadow,"data normal map and directional light");
        string near=demo.Capture(new(6,4,8),-.55f,-.3f,16f/9,0),far=demo.Capture(new(16,10,24),-.55f,-.3f,16f/9,0);
        Check(near!=far,"near far camera updates");
        string moved=demo.Capture(new(5,4,7),-.4f,-.2f,16f/9,64);
        Check(moved!=near,"camera and child transform updates");
        demo.CastShadows=false;string unshadowed=demo.Capture(new(6,4,8),-.55f,-.3f,16f/9,0);demo.CastShadows=true;
        demo.Polished=false;string matte=demo.Capture(new(6,4,8),-.55f,-.3f,16f/9,0);demo.Polished=true;
        Check(unshadowed!=near&&matte!=near,"shadow and material values change without recook");
        Check(demo.Web.PacketJson==initial,"immutable owned resource packet");
        var frame=demo.Frame(new(6,4,8),-.55f,-.3f,16f/9,0).ToForwardFrameInput().Scene;
        string before=demo.Web.FrameJson;long revision=demo.Web.Revision;
        try{demo.Web.Update(frame with{Meshes=frame.Meshes.Select(m=>m with{Id=m.Id+"-replacement"}).ToArray()});throw new Exception("accepted resource edit");}catch(RenderContractException){}
        Check(before==demo.Web.FrameJson&&revision==demo.Web.Revision,"resource edit rejected atomically");
        try{demo.Web.Update(frame with{Camera=frame.Camera with{Eye=new(float.NaN,0,0)}});throw new Exception("accepted invalid camera");}catch(RenderContractException){}
        Check(before==demo.Web.FrameJson&&revision==demo.Web.Revision,"invalid camera retains accepted frame");
        string Mesh(string json){using var d=JsonDocument.Parse(json);return d.RootElement.GetProperty("instances").EnumerateArray().Single(i=>i.GetProperty("objectId").GetUInt32()==2).GetProperty("meshId").GetString()!;}
        Check(Mesh(near)=="sphere"&&Mesh(far)=="sphere-low","near high and far low mesh selected in shared C#");
        Check(Mesh(demo.Capture(new(0,1,20),0,0,16f/9,0))=="sphere-medium","middle distance selects middle topology");
        var lod=demo.LodGroups.Single();
        Check(lod.SelectLevel(new(0,0,15),Matrix4x4.Identity)==1&&lod.SelectLevel(new(0,0,25),Matrix4x4.Identity)==2,"exact distance boundary selects farther level");
        Check(lod.SelectLevel(new(100,0,0),Matrix4x4.CreateTranslation(100,0,0))==0,"LOD evaluates transformed world center");
        var ids=lod.MeshIds;var distances=lod.Distances;ids[0]="bad";distances[0]=1;
        Check(lod.MeshIds[0]=="sphere"&&lod.Distances[0]==15,"LOD definition owns caller and exported arrays");
        bool bad=false;try{_ = new RenderSceneLodGroup("sphere",["sphere","sphere-low"],[float.NaN]);}catch(RenderContractException){bad=true;}
        Check(bad,"nonfinite LOD declaration rejected");
        var original=frame.Instances.ToArray();bad=false;try{RenderSceneLod.Apply(frame,[new("sphere",["missing"],[])]);}catch(RenderContractException){bad=true;}
        Check(bad&&frame.Instances.SequenceEqual(original),"missing LOD resource retains input scene");
        var selected=RenderSceneLod.Apply(frame with{Camera=frame.Camera with{Eye=new(16,10,24)}},demo.LodGroups);
        Check(selected.Instances.Zip(frame.Instances).All(p=>p.First.ObjectId==p.Second.ObjectId&&p.First.MaterialIndex==p.Second.MaterialIndex&&p.First.World==p.Second.World&&p.First.CastShadow==p.Second.CastShadow),"LOD preserves identity pose material and shadow flags");
        int[] triangles=lod.MeshIds.Select(id=>frame.Meshes.Single(m=>m.Id==id).Indices.Length/3).ToArray();
        Check(triangles[0]>triangles[1]&&triangles[1]>triangles[2],"LOD uses three actual decreasing mesh topologies");
        var lights=demo.LightValues(0);var movedLights=demo.LightValues(64);
        Check(lights.Lights.Single(l=>l.Id=="fill").Position==new Vector3(4,4,3)&&movedLights.Lights.Single(l=>l.Id=="fill").Position==new Vector3(5,4,3),"point light follows parented SceneGraph node");
        var spot=new RenderSceneLight(RenderLight.Spot("test",Vector3.Zero,-Vector3.UnitY,Vector3.One,2,10,.1f,.5f),Matrix4x4.CreateRotationZ(MathF.PI/2)*Matrix4x4.CreateTranslation(2,3,4)).Resolve();
        Check(spot.Position==new Vector3(2,3,4)&&Vector3.Distance(spot.EmissionDirection,Vector3.UnitX)<1e-6f,"spot emission direction follows node rotation");
        demo.LocalLights=false;var disabled=demo.LightValues(0);demo.LocalLights=true;
        Check(disabled.Count==3&&disabled.Lights.Where(l=>l.Type!=RenderLightType.Directional).All(l=>l.Intensity==0)&&disabled.Lights.Single(l=>l.Id=="sun").Intensity==3,"disabled local lights preserve binding slots and directional shadow");
        bad=false;try{new RenderSceneLight(SurfaceRecipe.Sun(),Matrix4x4.CreateScale(0)).Resolve();}catch(RenderContractException){bad=true;}
        Check(bad&&lights.Count==3,"invalid light pose rejected without changing previous immutable set");
        var hysteresis=VerifyHysteresis(frame,lod,Check);
        var crossfade=VerifyCrossfade(frame,lod,demo.Plan,Check); SsgiVerification.Run(demo.Plan,Check);
        using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream))
        {w.WriteStartObject();w.WriteString("status","passed");w.WritePropertyName("checks");w.WriteStartArray();foreach(string c in checks)w.WriteStringValue(c);w.WriteEndArray();w.WritePropertyName("packet");w.WriteRawValue(initial);w.WritePropertyName("near");w.WriteRawValue(near);w.WritePropertyName("far");w.WriteRawValue(far);w.WritePropertyName("moved");w.WriteRawValue(moved);w.WritePropertyName("lights");w.WriteRawValue(lights.ToJson());w.WritePropertyName("movedLights");w.WriteRawValue(movedLights.ToJson());w.WriteEndObject();}
        // Keep portable LOD bytes alongside the scene packet for exact cross-runtime comparison.
        string json=Encoding.UTF8.GetString(stream.ToArray());
        return json[..^1]+",\"hysteresisSave\":\""+Convert.ToBase64String(hysteresis)+"\",\"crossfadeSave\":\""+Convert.ToBase64String(crossfade.Save)+"\",\"crossfadePacket\":"+crossfade.Packet+"}";
    }
    private static byte[] VerifyHysteresis(ForwardScene scene,RenderSceneLodGroup group,Action<bool,string> check)
    {
        var state=new RenderSceneLodState();
        ForwardScene At(float d)=>scene with{Camera=scene.Camera with{Eye=new(0,1,d)}};
        int Level(ForwardScene selected)=>Array.IndexOf(group.MeshIds,selected.Meshes[selected.Instances.Single(i=>i.SourceEntityId=="sphere").MeshIndex].Id);
        int Select(float d)=>Level(state.Apply(At(d),[group]));
        check(Select(14.9f)==0,"hysteresis initial selection uses actual distance");
        int retained=0,legacy=0,previous=0;
        for(int i=0;i<40;i++){float d=i%2==0?15.1f:14.9f;retained+=Select(d)==0?0:1;int level=group.SelectLevel(new(0,0,d),Matrix4x4.Identity);legacy+=level!=previous?1:0;previous=level;}
        check(retained==0&&legacy==40,"forty boundary oscillations retain detail while stateless selection changes forty times");
        check(Select(16)==1&&Select(15)==1&&Select(14)==1,"outward exact upper threshold switches and inward lower equality retains");
        var saved=state.Save();var restored=new RenderSceneLodState();
        restored.Restore(saved,At(15),[group]);
        check(Level(restored.Apply(At(15),[group]))==1&&restored.Save().SequenceEqual(saved),"saved middle level survives restore inside ambiguous band");
        var fresh=new RenderSceneLodState();check(Level(fresh.Apply(At(14.9f),[group]))==0,"same band admits near selection from fresh history");
        check(Select(13.99f)==0&&Select(26)==2&&Select(23.99f)==1&&Select(1)==0,"inward crossing and multi-level teleports resolve in one frame");
        check(group.SelectLevel(new(0,0,26),Matrix4x4.Identity,0)==2&&group.SelectLevel(new(0,0,1),Matrix4x4.Identity,2)==0,"explicit previous-level overload handles both teleport directions");
        var zero=new RenderSceneLodGroup("sphere",group.MeshIds,group.Distances);
        check(new[]{0f,14.9f,15,25,100,float.MaxValue}.All(d=>Enumerable.Range(0,3).All(p=>zero.SelectLevel(new(d,0,0),Matrix4x4.Identity,p)==zero.SelectLevel(new(d,0,0),Matrix4x4.Identity))),"zero width matches legacy including ties and extreme finite distance");
        bool Refused(Action action){try{action();return false;}catch(RenderContractException){return true;}}
        check(new[]{-1f,float.NaN,float.PositiveInfinity,15f}.All(h=>Refused(()=>new RenderSceneLodGroup("sphere",group.MeshIds,group.Distances,h))),"negative nonfinite and unreachable near-band widths rejected");
        check(Refused(()=>new RenderSceneLodGroup("sphere",["sphere"],[],1f)),"single-level group rejects unused hysteresis");
        check(Refused(()=>group.SelectLevel(Vector3.Zero,Matrix4x4.Identity,-1))&&Refused(()=>group.SelectLevel(Vector3.Zero,Matrix4x4.Identity,3)),"out-of-range previous levels rejected");
        state.Restore(saved,At(15),[group]);var held=state.Save();
        check(Refused(()=>state.Apply(At(100),[group,new("missing",["sphere"],[])]))&&held.SequenceEqual(state.Save()),"late missing reference preserves all accepted history");
        check(Refused(()=>state.Apply(At(100),[group,group]))&&held.SequenceEqual(state.Save()),"duplicate group failure preserves history");
        check(Refused(()=>state.Apply(scene with{Camera=scene.Camera with{Eye=new(float.NaN,0,0)}},[group]))&&held.SequenceEqual(state.Save()),"invalid view preserves history");
        byte[] corrupt=held.ToArray();corrupt[20]^=1;
        check(Refused(()=>state.Restore(corrupt,At(15),[group]))&&held.SequenceEqual(state.Save()),"corrupt save rejected atomically");
        check(Refused(()=>state.Restore(held[..^1],At(15),[group]))&&held.SequenceEqual(state.Save()),"truncated save rejected atomically");
        check(Refused(()=>state.Restore(held.Concat(new byte[]{0}).ToArray(),At(15),[group]))&&held.SequenceEqual(state.Save()),"trailing save data rejected atomically");
        var changed=new RenderSceneLodGroup("sphere",group.MeshIds,[16,26],1f);
        check(Refused(()=>state.Restore(held,At(15),[changed]))&&held.SequenceEqual(state.Save()),"save definition mismatch retains history");
        check(Refused(()=>state.Restore(held,At(15),[]))&&held.SequenceEqual(state.Save()),"save group-set mismatch retains history");
        ForwardScene Incarnation(string value)=>At(14.9f) with{Instances=scene.Instances.Select(i=>i.SourceEntityId=="sphere"?i with{MotionIdentity=value}:i).ToArray()};
        state.Restore(held,Incarnation("a"),[group]);
        check(Level(state.Apply(Incarnation("a"),[group]))==1,"explicit restore binds history to new runtime incarnation");
        check(Level(state.Apply(Incarnation("b"),[group]))==0,"reused instance incarnation resets ambiguous history");
        var replaced=At(14.9f) with{Instances=scene.Instances.Select(i=>i.SourceEntityId=="sphere"?i with{ObjectId=42}:i).ToArray()};
        state.Restore(held,At(14.9f),[group]);
        check(Level(state.Apply(replaced,[group]))==0,"changed object ID resets ambiguous history");
        var replacementHeld=state.Save();
        check(Refused(()=>state.Restore(held,replaced,[group]))&&replacementHeld.SequenceEqual(state.Save()),"saved object ID mismatch cannot bind another instance");
        byte[] Mutate(int offset,int value){var bytes=held.ToArray();System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset),value);System.Security.Cryptography.SHA256.HashData(bytes.AsSpan(0,bytes.Length-32)).CopyTo(bytes,bytes.Length-32);return bytes;}
        check(Refused(()=>state.Restore(Mutate(12,int.MaxValue),At(15),[group]))&&replacementHeld.SequenceEqual(state.Save()),"valid-checksum oversized name rejected before allocation");
        check(Refused(()=>state.Restore(Mutate(8,-1),At(15),[group]))&&replacementHeld.SequenceEqual(state.Save()),"valid-checksum negative entry count rejected");
        check(Refused(()=>state.Restore(Mutate(26,3),At(15),[group]))&&replacementHeld.SequenceEqual(state.Save()),"valid-checksum invalid selected level rejected");
        state.Restore(held,At(14.9f),[group]);check(Level(state.Apply(At(14.9f),[changed]))==0,"changed declaration resets history");
        state.Apply(At(1),[]);check(state.Count==0,"removed group history is pruned");
        state.Apply(At(100),[group]);state.Clear();check(state.Count==0&&Select(14.9f)==0,"explicit clear starts fresh selection");
        var other=new RenderSceneLodGroup("box",["sphere","sphere-medium","sphere-low"],[15,25],1f);
        state.Apply(At(100),[group,other]);var ordered=state.Save();state.Apply(At(100),[other,group]);
        check(state.Count==2&&ordered.SequenceEqual(state.Save()),"per-instance histories serialize in stable ordinal order");
        check(Level(new RenderSceneLodState().Apply(At(15),[group]))==1,"initial exact boundary retains legacy farther convention");
        return saved;
    }
    private static (byte[] Save,string Packet) VerifyCrossfade(ForwardScene scene,RenderSceneLodGroup group,RenderAuthoringPlan plan,Action<bool,string> check)
    {
        ForwardScene At(float d)=>scene with{Camera=scene.Camera with{Eye=new(0,1,d)}};
        ForwardInstance Sphere(ForwardScene s)=>s.Instances.Single(i=>i.SourceEntityId=="sphere");
        bool Refused(Action action){try{action();return false;}catch(RenderContractException){return true;}}
        var state=new RenderSceneLodCrossfadeState();
        check(new[]{0L,-1,10000001}.All(d=>Refused(()=>new RenderSceneLodCrossfadeState(d))),"crossfade duration is bounded positive integer time");
        var first=state.Apply(At(14.9f),[group],0);
        check(first.LodCrossfadeEnabled&&Sphere(first).LodCrossfade is null,"crossfade initial selection owns no transient pair");
        var start=state.Apply(At(16),[group],0);
        check(Sphere(start).LodCrossfade is{Weight:0}&&RenderLodCrossfade.DrawInstances(start).Count==6,"outward crossing starts at exact old endpoint with one draw");
        var quarter=state.Apply(At(15),[group],62500);var q=Sphere(quarter);
        check(q.LodCrossfade is{Weight:.25f},"integer clock advances transition to one quarter");
        var draws=RenderLodCrossfade.DrawInstances(quarter).Where(i=>i.ObjectId==2).ToArray();
        bool Covered(ForwardInstance i,int x,int y){var m=i.LodCrossfade?.DrawMask??Vector2.Zero;float rank=RenderLodCrossfade.Rank(x,y);return m==Vector2.Zero||rank>=m.X&&rank<m.Y;}
        check(Enumerable.Range(0,64).All(n=>draws.Count(i=>Covered(i,n%8,n/8))==1),"ordered masks complement at every tile pixel without double coverage or holes");
        check(Enumerable.Range(0,64).Count(n=>Covered(draws[1],n%8,n/8))==16&&draws.Count(i=>i.CastShadow)==1,"quarter coverage owns sixteen ranks and one dominant shadow caster");
        byte[] held=state.Save();state.Apply(At(15),[group],62500);
        check(held.SequenceEqual(state.Save()),"repeated timestamp does not advance or restart transition");
        var middle=state.Apply(At(15),[group],125000);byte[] saved=state.Save();
        var restored=new RenderSceneLodCrossfadeState();restored.Restore(saved,At(15),[group],9000000);
        check(Sphere(restored.Apply(At(15),[group],9000000)).LodCrossfade is{Weight:.5f},"mid-transition checkpoint restores with explicit clock rebase");
        check(Sphere(restored.Apply(At(15),[group],9062500)).LodCrossfade is{Weight:.75f},"rebased clock resumes remaining transition time");
        held=restored.Save();check(Refused(()=>restored.Apply(At(15),[group],9062499))&&held.SequenceEqual(restored.Save()),"backwards clock retains accepted crossfade state");
        byte[] corrupt=saved.ToArray();corrupt[35]^=1;
        check(Refused(()=>restored.Restore(corrupt,At(15),[group],10000000))&&held.SequenceEqual(restored.Save()),"corrupt transition save is rejected atomically");
        check(Refused(()=>restored.Restore(saved[..^1],At(15),[group],10000000))&&held.SequenceEqual(restored.Save()),"truncated transition save is rejected atomically");
        check(Refused(()=>new RenderSceneLodCrossfadeState(500000).Restore(saved,At(15),[group],0)),"duration mismatch cannot reinterpret saved elapsed time");
        var reverse=state.Apply(At(13.9f),[group],125000);
        var a=RenderLodCrossfade.DrawInstances(middle).Where(i=>i.ObjectId==2).OrderBy(i=>i.MeshIndex).ToArray();var b=RenderLodCrossfade.DrawInstances(reverse).Where(i=>i.ObjectId==2).OrderBy(i=>i.MeshIndex).ToArray();
        check(a.Zip(b).All(p=>p.First.MeshIndex==p.Second.MeshIndex&&p.First.LodCrossfade!.DrawMask==p.Second.LodCrossfade!.DrawMask&&p.First.CastShadow==p.Second.CastShadow),"reversal preserves exact per-mesh pixel masks and shadow tie break");
        var longFade=new RenderSceneLodCrossfadeState(9000001);longFade.Apply(At(1),[group],0);longFade.Apply(At(16),[group],0);var longForward=RenderLodCrossfade.DrawInstances(longFade.Apply(At(15),[group],2179688)).Where(i=>i.ObjectId==2).OrderBy(i=>i.MeshIndex).ToArray();var longReverse=RenderLodCrossfade.DrawInstances(longFade.Apply(At(13.9f),[group],2179688)).Where(i=>i.ObjectId==2).OrderBy(i=>i.MeshIndex).ToArray();
        check(longForward.Zip(longReverse).All(p=>p.First.LodCrossfade!.DrawMask==p.Second.LodCrossfade!.DrawMask),"non-power-of-two nine-second duration reverses without float-rank drift");
        check(Sphere(state.Apply(At(15),[group],187500)).LodCrossfade is{Weight:.75f},"reverse transition proceeds toward restored near mesh");
        var ended=state.Apply(At(15),[group],250000);
        check(RenderLodCrossfade.DrawInstances(ended).Single(i=>i.ObjectId==2).MeshIndex==Sphere(first).MeshIndex,"reverse completion returns exact high topology with one draw");
        var jump=state.Apply(At(100),[group],500000);
        check(jump.Meshes[Sphere(jump).MeshIndex].Id=="sphere-low"&&Sphere(jump).LodCrossfade is{Weight:0},"multi-level teleport starts one bounded pair");
        var waiting=state.Apply(At(20),[group],625000);
        check(waiting.Meshes[Sphere(waiting).MeshIndex].Id=="sphere-low"&&Sphere(waiting).LodCrossfade is{Weight:.5f},"third requested level waits for active pair rather than cutting it");
        var queued=state.Apply(At(20),[group],750000);
        check(queued.Meshes[Sphere(queued).MeshIndex].Id=="sphere-medium"&&Sphere(queued).LodCrossfade is{Weight:0},"completed pair starts the latest requested level from its exact endpoint");
        restored.Restore(saved,At(14.9f),[group],0);
        var reused=At(14.9f) with{Instances=scene.Instances.Select(i=>i.SourceEntityId=="sphere"?i with{MotionIdentity="replacement"}:i).ToArray()};
        check(Sphere(restored.Apply(reused,[group],0)).LodCrossfade is null,"instance incarnation replacement resets active transition");
        held=state.Save();check(Refused(()=>state.Apply(At(100),[group,new("missing",["sphere"],[])],750001))&&held.SequenceEqual(state.Save()),"late reference failure preserves all transition histories");
        var invalid=middle with{Instances=middle.Instances.Select(i=>i.SourceEntityId=="sphere"?i with{LodCrossfade=i.LodCrossfade! with{Weight=float.NaN}}:i).ToArray()};
        check(Refused(invalid.Validate),"nonfinite transition weight rejected before GPU preparation");
        check(Refused(()=>(middle with{LodCrossfadeEnabled=false}).Validate()),"transition requires explicit scene ownership capability");
        var document=RenderSceneDocument.FromScene(middle,shadowEnabled:true,shadowSceneId:SurfaceRecipe.SceneId);
        check(document.JsonSchemaVersion==7&&RenderSceneDocumentJson.Parse(document.CanonicalJson).CanonicalJson==document.CanonicalJson,"owned Scene schema7 preserves intermediate pair in strict roundtrip");
        string packet=document.ToWebGpuPacketJson(plan,new("test",Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("{}"u8)),"{}",Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("{}"u8)),new string('a',64),0,1,1));using var parsed=JsonDocument.Parse(packet);
        check(parsed.RootElement.GetProperty("schemaVersion").GetInt32()==11&&parsed.RootElement.GetProperty("scene").GetProperty("lodCrossfadeEnabled").GetBoolean(),"Web packet11 declares crossfade instance capacity and semantic ownership");
        state.Apply(At(1),[],750001);check(state.Count==0,"removed groups prune pending transition history");state.Clear();
        check(state.Count==0&&Sphere(state.Apply(At(1),[group],0)).LodCrossfade is null,"clear permits a fresh integer clock and initial endpoint");
        return(saved,packet);
    }
}
