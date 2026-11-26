using System.Numerics;
using System.Text.Json.Nodes;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Rendering;

string output=Path.GetFullPath(args[0]);Directory.CreateDirectory(output);int checks=0;
void Check(bool value,string name){if(!value)throw new Exception("FAIL "+name);checks++;Console.WriteLine("PASS "+name);}
void Near(Vector3 actual,Vector3 expected,string name)=>Check(Vector3.Distance(actual,expected)<2e-5f,name);
void Reject(Action action,string code){try{action();throw new Exception("Expected "+code);}catch(AssetImportException e)when(e.Code==code){Check(true,code);}catch(GameException e)when(e.Code==code){Check(true,code);}catch(RenderContractException e)when(e.Code==code){Check(true,code);}}
GltfSceneAsset Import(JsonNode json)=>GltfSceneImporter.Import(Fixtures.Json(json),options:new(IncludeSkinsAndAnimations:true));
var model=Fixtures.Model();var asset=Import(model);
var expanded = Fixtures.BudgetedModel();
File.WriteAllBytes(Path.Combine(output, "budgeted-skin.gltf"), Fixtures.Json(expanded));
Reject(() => Import(expanded), "GLTF_ATTRIBUTE_UNSUPPORTED");
var expandedOptions = new GltfImportOptions(IncludeSkinsAndAnimations: true) { SkinDeviceBudget = new() };
var expandedAsset = GltfSceneImporter.Import(Fixtures.Json(expanded), options: expandedOptions);
Check(expandedAsset.Skins[0].Joints.Count == 33 && expandedAsset.Primitives[0].SkinVertices[0].Weights.Length == 8, "budgeted 33-joint palette and eight influences imported");
Reject(() => GltfSceneImporter.Import(Fixtures.Json(expanded), options: expandedOptions with { SkinDeviceBudget = new(inputBytes: 256) }), "DEVICE_BUDGET_INPUT");
var skinBuilder = new RenderSceneBuilder().AddCamera("main", ForwardCamera.Game);
using (var expandedActor = GltfAnimatedInstance.Register(expandedAsset, skinBuilder, "expanded"))
{
    string skinHash = GameFormat.Hash("{}");
    var skinFrame = skinBuilder.BuildFrame(new("extended", skinHash, "{}", skinHash, skinHash, 0, 1, 1), "main", shadowEnabled: false);
    Near(skinFrame.ToForwardFrameInput().Scene.Meshes[0].Vertices[0].Position, new(1, .125f, 0), "second set contributes to deformed position");
}
var blended = asset.BlendWeightedAnimations([new(0, 0, 1), new(0, 1, 1), new(0, 2, 1)]);
Near(Vector3.TransformNormal(Vector3.UnitX, blended.Get("node/1").LocalTransform), new(MathF.Sqrt(.5f), MathF.Sqrt(.5f), 0), "three weighted actions produce 45 degree rotation");
Reject(() => asset.BlendWeightedAnimations(new GltfAnimationAction[9]), "GLTF_ANIMATION_ACTION_CAPACITY");
var maskedLayer = new GltfAnimationLayer(new(0, 2, 1), new HashSet<string> { "node/0" });
Check(asset.BlendAnimationLayers([maskedLayer]).ToJson() == asset.CreateHierarchy().ToJson(), "joint mask excludes the animated joint");
var additiveLayer = new GltfAnimationLayer(new(0, 2, .5f), new HashSet<string> { "node/1" }, 0);
var additivePose = asset.BlendAnimationLayers([new(new(0, 1, 1)), additiveLayer]);
Near(Vector3.TransformNormal(Vector3.UnitX, additivePose.Get("node/1").LocalTransform), Vector3.UnitY, "half additive rotation layers over the ordinary pose");
Reject(() => asset.BlendAnimationLayers([maskedLayer with { JointMask = new HashSet<string> { "root" } }]), "GLTF_ANIMATION_JOINT_MASK");
Reject(() => asset.BlendAnimationLayers([additiveLayer with { AdditiveReferenceSeconds = double.NaN }]), "GLTF_ANIMATION_ADDITIVE_REFERENCE");
Check(asset.Skins.Count==1&&asset.Skins[0].Joints.Count==2&&asset.Animations.Count==1,"owned skin hierarchy and clip imported");
Reject(()=>GltfSceneImporter.Import(Fixtures.Json(model)),"GLTF_ANIMATION_UNSUPPORTED");
Check(asset.Animations[0].Tracks[0].Path==GltfAnimationPath.Rotation&&asset.Animations[0].Duration==2,"TRS clip contract retained");
Near(new(asset.SampleAnimation(0,1).Get("node/1").WorldTransform.M41,asset.SampleAnimation(0,1).Get("node/1").WorldTransform.M42,0),new(0,1,0),"unanimated translation retains authored component");
ForwardVertex[] Deform(GltfSceneAsset value,double time){var pose=value.SampleAnimation(0,time);var skin=value.Skins[0];var result=new ForwardVertex[3];CpuSkinning.Apply(value.Primitives[0].SkinVertices.AsSpan(),skin.InverseBindMatrices.ToArray(),skin.Joints.Select(j=>pose.Get(j).WorldTransform).ToArray(),result);return result;}
Near(Deform(asset,0)[2].Position,new(1,1,0),"bind pose restores original vertex");
Near(Deform(asset,1)[2].Position,new(MathF.Sqrt(.5f),1+MathF.Sqrt(.5f),0),"two-joint transform matches independent analytic rotation");
Near(Deform(asset,2)[2].Position,new(0,2,0),"last key is sampled exactly without loop wrap");
Near(Deform(asset,-1)[2].Position,new(1,1,0),"clip sample clamps before first key");
Near(Deform(Import(Fixtures.Model(integer:true)),2)[1].Position,new(0,1,0),"normalized integer weights are retained and normalized");
var one=Import(Fixtures.Model(single:true));Near(Deform(one,1)[2].Position,new(1,1,0),"one joint supported by the new span overload");
Check(Import(Fixtures.Model(inverse:false)).Skins[0].InverseBindMatrices.All(m=>m==Matrix4x4.Identity),"omitted inverse bind defaults to identity");
var cubic=Import(Fixtures.Model("CUBICSPLINE","translation"));Near(cubic.SampleAnimation(0,1).Get("node/1").LocalTransform.Translation,new(0,1.5f,0),"cubic Hermite scales tangents by segment seconds");
var step=Import(Fixtures.Model("STEP","translation"));Near(step.SampleAnimation(0,1).Get("node/1").LocalTransform.Translation,Vector3.Zero,"step keeps first key");Near(step.SampleAnimation(0,2).Get("node/1").LocalTransform.Translation,new(0,2,0),"step changes at exact next key");
Near(Deform(Import(Fixtures.Model("CUBICSPLINE")),1)[2].Position,new(MathF.Sqrt(.5f),1+MathF.Sqrt(.5f),0),"cubic quaternion normalized after interpolation");
var exposed=asset.Primitives[0].SkinVertices;exposed[0].Weights[0]=0;Check(asset.Primitives[0].SkinVertices[0].Weights[0]==1,"caller cannot mutate owned skin attributes");
var invalid=model.DeepClone();invalid["skins"]![0]!["joints"]=new JsonArray(0,0);Reject(()=>Import(invalid),"GLTF_SKIN_JOINTS");
invalid=model.DeepClone();invalid["skins"]![0]!["joints"]=new JsonArray(0);Reject(()=>Import(invalid),"GLTF_SKIN_VERTEX_JOINT");
invalid=model.DeepClone();invalid["animations"]![0]!["channels"]!.AsArray().Add(invalid["animations"]![0]!["channels"]![0]!.DeepClone());Reject(()=>Import(invalid),"GLTF_ANIMATION_DUPLICATE");
invalid=model.DeepClone();invalid["animations"]![0]!["channels"]![0]!["target"]!["path"]="weights";Reject(()=>Import(invalid),"GLTF_ANIMATION_PATH");
invalid=model.DeepClone();invalid["meshes"]![0]!["primitives"]![0]!["attributes"]!["JOINTS_1"]=0;Reject(()=>Import(invalid),"GLTF_ATTRIBUTE_UNSUPPORTED");
invalid=model.DeepClone();invalid["accessors"]![4]!["type"]="VEC4";Reject(()=>Import(invalid),"GLTF_ACCESSOR_TYPE");
var destination=new[]{new ForwardVertex(new(17,18,19),Vector3.UnitY,Vector2.Zero)};var saved=destination[0];
var weighted=new SkinVertex(new(1,1,0),Vector3.Normalize(new(1,1,0)),Vector2.Zero,[0,0,0,0],[1,0,0,0]);
CpuSkinning.Apply(new[]{weighted}.AsSpan(),new[]{Matrix4x4.Identity},new[]{Matrix4x4.CreateScale(2,1,1)},destination);
Near(destination[0].Normal,Vector3.Normalize(new(.5f,1,0)),"nonuniform scale uses blended inverse transpose");
destination[0]=saved;Reject(()=>CpuSkinning.Apply(new[]{weighted}.AsSpan(),new[]{Matrix4x4.Identity},new[]{Matrix4x4.CreateScale(0)},destination),"SKIN_POSE");Check(destination[0].Position==saved.Position,"failed skinning keeps all destination bytes");
var late=new[]{saved,saved};Reject(()=>CpuSkinning.Apply(new[]{weighted,weighted with{Weights=[0,0,0,0]}}.AsSpan(),new[]{Matrix4x4.Identity},new[]{Matrix4x4.Identity},late),"SKIN_INVALID_WEIGHT");Check(late.All(v=>v.Position==saved.Position),"late vertex failure preserves the whole destination");
var builder=new RenderSceneBuilder().AddCamera("main",ForwardCamera.Game);string hash=GameFormat.Hash("{}");var binding=new ForwardBinding("skeletal",hash,"{}",hash,hash,0,1,1);
Reject(()=>GltfRenderBinding.Register(asset,builder,"static"),"GLTF_ANIMATED_BINDING_REQUIRED");
using var a=GltfAnimatedInstance.Register(asset,builder,"a");using var b=GltfAnimatedInstance.Register(asset,builder,"b",Matrix4x4.CreateTranslation(3,0,0),10);
a.ApplyClip(0,2);var frame=builder.BuildFrame(binding,"main",shadowEnabled:false).ToForwardFrameInput();Near(frame.Scene.Meshes[0].Vertices[2].Position,new(0,2,0),"skinned mesh node transform is ignored");Near(frame.Scene.Meshes[1].Vertices[2].Position,new(4,1,0),"per-instance placement and independent rest pose");
var before=a.PoseJson;long revision=builder.Revision;var broken=a.CreatePose();broken.RemoveSubtree("node/1");Reject(()=>a.ApplyPose(broken),"SCENE_NODE_MISSING");Check(a.PoseJson==before&&builder.Revision==revision,"failed pose keeps owner and renderer revision");
var huge=a.CreatePose();huge.SetLocalTransform("node/1",Matrix4x4.CreateTranslation(float.MaxValue,0,0));Reject(()=>a.ApplyPose(huge),"GLTF_ANIMATION_RENDER_REJECTED");Check(a.PoseJson==before&&builder.Revision==revision,"render-invalid candidate cannot publish its pose");
var player=new GltfAnimationPlayer(asset);player.Advance(.5);player.SetSpeed(2);byte[] state=player.Save();var restored=new GltfAnimationPlayer(asset);restored.Restore(state);Check(state.SequenceEqual(restored.Save())&&state.Length==200,"200 byte player snapshot retains clock and speed");
player.Advance(.25);restored.Advance(.25);Check(player.Save().SequenceEqual(restored.Save()),"restored player continues identically");
player.Pause();double held=player.Frame.ClipSeconds;player.Advance(1);Check(player.Frame.ClipSeconds==held,"pause holds clip pose");player.Play();player.Seek(2.5);Check(Math.Abs(player.Frame.ClipSeconds-.5)<1e-9,"shared clock loops at clip duration");
var reversed=new GltfAnimationPlayer(asset,settings:new(){Reverse=true,Iterations=1});reversed.Advance(2);Check(reversed.Frame.ClipSeconds==0&&reversed.Frame.Clock.State==TweenPlaybackState.Completed,"finite reverse ends at initial pose");
var ping=new GltfAnimationPlayer(asset,settings:new(){Loop=TweenLoopMode.PingPong});ping.Advance(2.5);Check(ping.Frame.Clock.Reversed&&ping.Frame.ClipSeconds==1.5,"ping-pong reverses traversal");
byte[] accepted=player.Save();var corrupt=accepted.ToArray();corrupt[90]^=1;Reject(()=>player.Restore(corrupt),"ANIMATION_SNAPSHOT_HASH");Check(player.Save().SequenceEqual(accepted),"failed restore keeps complete player");
var other=new GltfAnimationPlayer(one);Reject(()=>other.Restore(accepted),"ANIMATION_SNAPSHOT_ASSET");Reject(()=>player.SetSpeed(-1),"ANIMATION_SPEED");Reject(()=>player.Advance(double.NaN),"ANIMATION_DELTA_TIME");Check(player.Save().SequenceEqual(accepted),"invalid playback inputs preserve accepted state");
player.Apply(a);b.Dispose();a.Dispose();Check(builder.InspectAuthoring().Elements.All(e=>e.Kind==RenderSceneElementKind.Camera),"instance disposal releases all owned CPU registrations");
if(args.Length>1){var real=GltfSceneImporter.ImportFile(args[1],new(IncludeSkinsAndAnimations:true));Check(real.Skins[0].Joints.Count==19&&real.Animations[0].Tracks.Count==57,"official CesiumMan 19 joints and 57 channels imported");var realPlayer=new GltfAnimationPlayer(real);realPlayer.Advance(.25);using var realInstance=GltfAnimatedInstance.Register(real,builder,"real");realPlayer.Apply(realInstance);var realFrame=builder.BuildFrame(binding,"main",shadowEnabled:false);Check(realFrame.MeshCount==1&&realFrame.ToForwardFrameInput().Scene.Meshes[0].Vertices.Length>3000,"real CPU deformed character validates in current renderer");File.WriteAllText(Path.Combine(output,"real-pose.json"),realInstance.PoseJson);File.WriteAllBytes(Path.Combine(output,"real-player.bin"),realPlayer.Save());}
File.WriteAllBytes(Path.Combine(output,"player.bin"),player.Save());File.WriteAllText(Path.Combine(output,"pose.json"),asset.SampleAnimation(0,1).ToJson());Console.WriteLine($"Skeletal animation: {checks} checks passed.");
