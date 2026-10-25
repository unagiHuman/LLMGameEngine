using System.Numerics;
using System.Security.Cryptography;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Rendering;

string output=Path.GetFullPath(args[0]);Directory.CreateDirectory(output);int checks=0;
void Check(bool value,string name){if(!value)throw new Exception("FAIL "+name);checks++;Console.WriteLine("PASS "+name);}
void Reject(Action action,string code){try{action();throw new Exception("Expected "+code);}catch(GameException e)when(e.Code==code){Check(true,code);}catch(AssetImportException e)when(e.Code==code){Check(true,code);}}
void Near(Vector3 value,Vector3 expected,string name)=>Check(Vector3.Distance(value,expected)<2e-5f,name);
var json=Fixtures.Model();var asset=GltfSceneImporter.Import(Fixtures.Json(json),options:new(IncludeSkinsAndAnimations:true));
Check(asset.Animations.Count==2,"two clips with different channel coverage");
var blended=asset.BlendAnimations(0,2,1,2,.5f);
Near(blended.Get("node/1").LocalTransform.Translation,new(0,1.5f,0),"missing translation uses authored rest component");
Near(Vector3.TransformNormal(Vector3.UnitX,blended.Get("node/1").LocalTransform),new(MathF.Sqrt(.5f),MathF.Sqrt(.5f),0),"local quaternion Slerp matches analytic 45 degrees");
Check(asset.BlendAnimations(0,2,1,2,0).ToJson()==asset.SampleAnimation(0,2).ToJson()&&asset.BlendAnimations(0,2,1,2,1).ToJson()==asset.SampleAnimation(1,2).ToJson(),"blend endpoints exactly preserve source poses");
Reject(()=>asset.BlendAnimations(0,0,1,0,float.NaN),"GLTF_ANIMATION_BLEND");
var shearJson=json.DeepClone();shearJson["nodes"]![0]!["matrix"]=System.Text.Json.Nodes.JsonNode.Parse("[1,0.2,0,0,0,1,0,0,0,0,1,0,0,0,0,1]");
var shear=GltfSceneImporter.Import(Fixtures.Json(shearJson),options:new(IncludeSkinsAndAnimations:true));Check(shear.BlendAnimations(0,1,1,1,.5f).Get("node/0").LocalTransform==shear.CreateHierarchy().Get("node/0").LocalTransform,"unanimated matrix shear is preserved without decomposition");
GltfAnimationMarker[] events=[new(0,0,"start"),new(0,.5,"step",7),new(0,1.5,"step",9),new(0,2,"end"),new(1,.5,"move",11),new(1,1.5,"move",13)];
var mixer=new GltfAnimationMixer(asset,events:events);Check(mixer.Frame.Events.Count==0,"initial markers are silent");
mixer.Advance(.5);Check(mixer.Frame.Events.Count==1&&mixer.Frame.Events[0].Value==7&&mixer.Frame.Events[0].Weight==1,"exact marker boundary emits once with payload");mixer.Advance(0);Check(mixer.Frame.Events.Count==0,"zero delta clears transient edges");
mixer.Advance(.1);Check(mixer.Frame.Events.Count==0,"subsequent interval does not duplicate boundary");
mixer.Seek(1.75);Check(mixer.Frame.Events.Count==0,"seek skips crossed markers silently");mixer.Advance(.25);Check(mixer.Frame.Events.Select(e=>e.Name).SequenceEqual(new[]{"end","start"}),"restart boundary emits authored end then start");
mixer.Advance(2);Check(mixer.Frame.Events.Select(e=>e.Name).SequenceEqual(new[]{"step","step","end","start"}),"large delta retains every crossed marker in chronological order");
var finite=new GltfAnimationMixer(asset,settings:new(){Iterations=1},events:events);finite.Advance(2);Check(finite.Frame.Events.Count==3&&finite.Frame.Primary.Clock.State==TweenPlaybackState.Completed,"finite traversal emits end without a phantom next cycle");finite.Advance(1);Check(finite.Frame.Events.Count==0,"completed player emits no duplicate markers");
var reverse=new GltfAnimationMixer(asset,settings:new(){Reverse=true,Iterations=1},events:events);reverse.Advance(2);Check(reverse.Frame.Events.Select(e=>e.Value).SequenceEqual(new[]{9,7,0})&&reverse.Frame.Events.All(e=>e.Reversed),"reverse events traverse in time order and finish at zero marker");
var ping=new GltfAnimationMixer(asset,settings:new(){Loop=TweenLoopMode.PingPong},events:events);ping.Advance(4);Check(ping.Frame.Events.Select(e=>e.Name).SequenceEqual(new[]{"step","step","end","step","step","start"}),"ping-pong endpoints fire once per arrival");
mixer=new(asset,events:events);mixer.Crossfade(1,2);Check(mixer.Frame.Weight==0&&mixer.Frame.IncomingClipIndex==1,"fade starts with unchanged primary pose");
mixer.Advance(.5);Check(mixer.Frame.Events.Count==2&&mixer.Frame.Events[0].Weight==.75f&&mixer.Frame.Events[1].Weight==.25f,"both fade voices emit their weight at marker time");
mixer.Pause();var held=mixer.Save();mixer.Advance(1);Check(mixer.Save().SequenceEqual(held),"pause freezes both clocks and fade");mixer.Play();mixer.SetSpeed(2);mixer.Advance(.25);Check(mixer.Frame.Weight==.375f&&mixer.Frame.Primary.ClipSeconds==1&&mixer.Frame.Incoming!.ClipSeconds==1,"fade wall time is independent from clip speed");
byte[] snapshot=mixer.Save();Check(snapshot.Length==529,"active fade snapshot contains both voices");var restored=new GltfAnimationMixer(asset,events:events);restored.Restore(snapshot);Check(restored.Save().SequenceEqual(snapshot)&&restored.Frame.Events.Count==0&&restored.CreatePose().ToJson()==mixer.CreatePose().ToJson(),"fade restore is exact and silent");
mixer.Advance(.3);restored.Advance(.3);Check(mixer.Save().SequenceEqual(restored.Save())&&mixer.Frame.Events.SequenceEqual(restored.Frame.Events),"restored fade continues with identical clocks and events");
var before=mixer.Save();var beforeFrame=mixer.Frame;Reject(()=>mixer.Crossfade(0,.5),"ANIMATION_FADE_BUSY");Reject(()=>mixer.Seek(1),"ANIMATION_FADE_BUSY");Check(before.SequenceEqual(mixer.Save())&&ReferenceEquals(beforeFrame,mixer.Frame),"busy operations retain clocks and pending edges");
Reject(()=>mixer.SetSpeed(-1),"ANIMATION_SPEED");Reject(()=>mixer.Advance(double.NaN),"ANIMATION_DELTA_TIME");Check(before.SequenceEqual(mixer.Save()),"invalid advance and speed retain the complete mix");
var corrupt=before.ToArray();corrupt[110]^=1;Reject(()=>mixer.Restore(corrupt),"ANIMATION_MIX_SNAPSHOT_HASH");Check(before.SequenceEqual(mixer.Save()),"corrupt snapshot cannot replace accepted fade");
var malformed=before.ToArray();BitConverter.GetBytes(double.NaN).CopyTo(malformed,80);SHA256.HashData(malformed.AsSpan(0,malformed.Length-32)).CopyTo(malformed.AsSpan(malformed.Length-32));Reject(()=>mixer.Restore(malformed),"ANIMATION_MIX_SNAPSHOT_FORMAT");Check(before.SequenceEqual(mixer.Save()),"valid hash with invalid fade data is rejected atomically");
var definitions=new GltfAnimationMixer(asset,events:events.Select(e=>e with{Value=e.Value+1}));Reject(()=>definitions.Restore(before),"ANIMATION_MIX_SNAPSHOT_SETTINGS");
mixer.Advance(2);Check(mixer.Frame.ClipIndex==1&&mixer.Frame.Incoming is null&&mixer.Frame.Events.All(e=>e.Weight>0&&e.Weight<=1),"overshooting completion promotes incoming and clips outgoing events");Check(mixer.Save().Length==329,"completed fade drops the second voice snapshot");
mixer.Crossfade(0,1);mixer.Advance(.2);mixer.Crossfade(1,0,.75);Check(mixer.Frame.Incoming is null&&mixer.Frame.Primary.ClipSeconds==.75,"explicit cut can interrupt a fade");
mixer.SetSpeed(0);mixer.Crossfade(0,1);mixer.Advance(.5);Check(mixer.Frame.Weight==.5f&&mixer.Frame.Primary.ClipSeconds==.75&&mixer.Frame.Incoming!.ClipSeconds==0&&mixer.Frame.Events.Count==0,"speed zero holds clip poses while fade advances");
var bounded=new GltfAnimationMixer(asset,events:events,eventCapacity:1);bounded.Advance(.5);byte[] accepted=bounded.Save();var acceptedFrame=bounded.Frame;Reject(()=>bounded.Advance(4),"ANIMATION_EVENT_OVERFLOW");Check(bounded.Save().SequenceEqual(accepted)&&ReferenceEquals(acceptedFrame,bounded.Frame),"overflow retains both clock and previous event batch");
Reject(()=>bounded.Advance(10000),"ANIMATION_EVENT_OVERFLOW");Check(bounded.Save().SequenceEqual(accepted),"bounded cycle scan rejects excessive traversal without mutation");
Reject(()=>new GltfAnimationMixer(asset,events:[new(0,2.1,"late")]),"ANIMATION_EVENT_DEFINITION");Reject(()=>new GltfAnimationMixer(asset,events:[new(0,0,"")]),"ANIMATION_EVENT_DEFINITION");
var builder=new RenderSceneBuilder().AddCamera("main",ForwardCamera.Game);using(var instance=GltfAnimatedInstance.Register(asset,builder,"mixed")){restored.Apply(instance);Check(instance.PoseJson==restored.CreatePose().ToJson(),"public mixer applies to the existing owned render instance");}
Check(builder.InspectAuthoring().Elements.All(e=>e.Kind==RenderSceneElementKind.Camera),"mixed instance releases its registrations");
var real=GltfSceneImporter.ImportFile(args[1],new(IncludeSkinsAndAnimations:true));Check(real.Animations.Select(a=>a.Name).SequenceEqual(new[]{"Survey","Walk","Run"})&&real.Skins[0].Joints.Count<=32,"official Fox three-clip model fits bounded importer");
var fox=new GltfAnimationMixer(real);fox.Advance(.3);fox.Crossfade(2,.8);fox.Advance(.4);using(var instance=GltfAnimatedInstance.Register(real,builder,"fox")){fox.Apply(instance);var binding=new ForwardBinding("mix",GameFormat.Hash("{}"),"{}",GameFormat.Hash("{}"),GameFormat.Hash("{}"),0,1,1);Check(builder.BuildFrame(binding,"main",shadowEnabled:false).MeshCount>0,"official multi-clip blended mesh validates for rendering");File.WriteAllText(Path.Combine(output,"fox-pose.json"),instance.PoseJson);}
File.WriteAllBytes(Path.Combine(output,"mix.bin"),restored.Save());File.WriteAllBytes(Path.Combine(output,"fox.bin"),fox.Save());File.WriteAllText(Path.Combine(output,"pose.json"),restored.CreatePose().ToJson());Console.WriteLine($"Animation mixer: {checks} checks passed.");
