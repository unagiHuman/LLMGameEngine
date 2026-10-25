using System.Security.Cryptography;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Gameplay.Scene;

if(args.Length!=1)throw new ArgumentException("new-output");string output=Path.GetFullPath(args[0]);GameFormat.NewDirectory(output);int checks=0;
void Check(bool ok,string name){if(!ok)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
void Bad(string code,Action action){try{action();throw new Exception("ACCEPTED "+code);}catch(Exception e)when(e is GameException g&&g.Code==code||e is AssetImportException a&&a.Code==code){Check(true,code);}}
var atlas=FlipbookSamples.Atlas();var clip=FlipbookSamples.Variable(atlas);var loaded=SpriteFlipbookClip.FromJson(clip.ToJson(),[atlas]);
Check(clip.Duration==1&&clip.Frames.Count==4&&loaded.ContentSha256==clip.ContentSha256&&loaded.ToJson()==clip.ToJson(),"clip descriptor retains ordered atlas frames and variable durations");
var keys=new[]{new SpriteFlipbookKey(atlas.Get("walk0"),.1),new SpriteFlipbookKey(atlas.Get("walk1"),.2)};var decimalClip=new SpriteFlipbookClip("decimal",keys);keys[0]=new(atlas.Get("walk3"),9);
Check(decimalClip.Frames[0].Sprite.Name=="walk0"&&decimalClip.StartTime(1)==.1,"clip copies its input sequence");
Check(clip.FrameIndexAt(-1)==0&&clip.FrameIndexAt(9)==3&&clip.FrameIndexAt(.125)==1&&clip.FrameIndexAt(.375)==2,"forward boundaries select the next interval and endpoints clamp");
Check(clip.FrameIndexAt(.125,true)==0&&clip.FrameIndexAt(.375,true)==1&&clip.FrameIndexAt(1,true)==3,"reverse boundaries select the previous interval");
Check(FlipbookSamples.Uniform(atlas).Duration==.5,"uniform FPS creates real per-frame durations");
Check(new SpriteFlipbookClip("repeat",[new(atlas.Get("walk0"),.1),new(atlas.Get("walk0"),.2)]).Frames.Count==2,"repeated source frames are a legal animation sequence");
Bad("FLIPBOOK_ID",()=>new SpriteFlipbookClip("\ud800",[new(atlas.Get("walk0"),1)]));Bad("FLIPBOOK_FRAME_CAPACITY",()=>new SpriteFlipbookClip("empty",[]));
Bad("FLIPBOOK_FRAME_CAPACITY",()=>new SpriteFlipbookClip("many",Enumerable.Repeat(new SpriteFlipbookKey(atlas.Get("walk0"),1),4097)));
Bad("FLIPBOOK_FRAME",()=>new SpriteFlipbookClip("zero",[new(atlas.Get("walk0"),0)]));Bad("FLIPBOOK_DURATION",()=>new SpriteFlipbookClip("long",[new(atlas.Get("walk0"),1e9),new(atlas.Get("walk1"),1)]));
Bad("FLIPBOOK_FRAME_RATE",()=>SpriteFlipbookClip.Uniform("fps",atlas,["walk0"],0));Bad("FLIPBOOK_FRAME_INDEX",()=>clip.EndTime(4));Bad("FLIPBOOK_SAMPLE_TIME",()=>clip.FrameIndexAt(double.NaN));
Bad("FLIPBOOK_ATLAS_MISSING",()=>SpriteFlipbookClip.FromJson(clip.ToJson(),[]));Bad("FLIPBOOK_ATLAS_REGISTRY",()=>SpriteFlipbookClip.FromJson(clip.ToJson(),Enumerable.Repeat(atlas,33)));
Bad("FLIPBOOK_DESCRIPTOR_FORMAT",()=>SpriteFlipbookClip.FromJson(clip.ToJson().Replace("\"schema\":1","\"schema\":1,\"schema\":1"),[atlas]));
var decimalPlayer=new SpriteFlipbookPlayer(decimalClip);Check(decimalPlayer.Advance(.1).FrameIndex==1,"player samples clip seconds directly at a non-binary frame boundary");
var player=new SpriteFlipbookPlayer(clip,new(){Delay=.25,Iterations=2});Check(player.Advance(.125) is{FrameIndex:0,Clock.Waiting:true},"initial delay holds the first frame");
Check(player.Advance(.25) is{FrameIndex:1,FrameChanged:true},"crossing a variable duration updates the source frame");
Check(player.Advance(1.875) is{FrameIndex:3,Clock.State:TweenPlaybackState.Completed,Clock.CyclesCrossed:2,Clock.JustCompleted:true},"large advances retain final frame and report skipped cycles");
Check(!player.Advance(1).Clock.JustCompleted&&!player.Frame.FrameChanged,"terminal state does not replay events");
player.Play();Check(player.Frame.FrameIndex==0&&player.Frame.Clock.ElapsedSeconds==0,"playing a terminal clip restarts it");player.Advance(.5);player.Pause();byte[] paused=player.Save();player.Advance(8);Check(player.Save().SequenceEqual(paused),"pause freezes the exact saved clock");
player.SetSpeed(0);player.Play();byte[] playingZero=player.Save();player.Advance(5);Check(player.Frame.Clock.State==TweenPlaybackState.Playing&&player.Save().SequenceEqual(playingZero),"zero speed freezes without changing playback state");
player.SetSpeed(2);double time=player.Frame.Clock.ElapsedSeconds;player.Advance(.125);Check(player.Frame.Clock.ElapsedSeconds==time+.25,"speed scales advance without changing clip definitions");
player.Cancel();byte[] cancelled=player.Save();player.Advance(.5);Check(player.Save().SequenceEqual(cancelled)&&player.Frame.Clock.State==TweenPlaybackState.Cancelled,"cancel holds the current frame");
player.Seek(.6875);Check(player.Frame.FrameIndex==2&&player.Frame.Clock.State==TweenPlaybackState.Paused&&!player.Frame.Clock.JustCompleted,"seek scrubs absolute timeline without completion events");
var reverse=new SpriteFlipbookPlayer(clip,new(){Reverse=true,Iterations=1});Check(reverse.Frame.FrameIndex==3&&reverse.Advance(.625).FrameIndex==1&&reverse.Advance(.375).FrameIndex==0&&reverse.Frame.Clock.State==TweenPlaybackState.Completed,"reverse traverses variable frames and keeps its first frame at the end");
var ping=new SpriteFlipbookPlayer(clip,new(){Iterations=2,Loop=TweenLoopMode.PingPong});Check(ping.Advance(1).FrameIndex==3&&ping.Frame.Clock.Reversed&&ping.Advance(1).FrameIndex==0,"ping-pong shares the turning frame and ends at the correct endpoint");
var loop=new SpriteFlipbookPlayer(clip);Check(loop.Advance(9.25) is{FrameIndex:1,Clock.CycleIndex:9,Clock.CyclesCrossed:9},"infinite loops skip directly to the current frame");
loop.Seek(.4375);loop.SetSpeed(1.5);byte[] saved=loop.Save();var resumed=new SpriteFlipbookPlayer(loaded,new(){Speed=.25});resumed.Restore(saved);Check(resumed.Save().SequenceEqual(saved)&&resumed.Frame.Speed==1.5&&!resumed.Frame.FrameChanged,"snapshot preserves runtime speed and restores without old notifications");
for(int i=0;i<25;i++){loop.Advance(.125);resumed.Advance(.125);}Check(loop.Save().SequenceEqual(resumed.Save())&&loop.Frame.FrameIndex==resumed.Frame.FrameIndex&&loop.Frame.Clock==resumed.Frame.Clock,"restored playback continues through identical input");
byte[] accepted=resumed.Save();Bad("FLIPBOOK_SPEED",()=>resumed.SetSpeed(double.NaN));Bad("FLIPBOOK_SPEED",()=>resumed.SetSpeed(-1));Bad("FLIPBOOK_DELTA_TIME",()=>resumed.Advance(double.PositiveInfinity));
resumed.SetSpeed(1e6);byte[] speedState=resumed.Save();Bad("FLIPBOOK_TIME_BOUNDS",()=>resumed.Advance(2000));Check(resumed.Save().SequenceEqual(speedState),"invalid scaled time preserves accepted state");resumed.Restore(accepted);
byte[] damaged=saved.ToArray();damaged[^1]^=1;Bad("FLIPBOOK_SNAPSHOT_HASH",()=>resumed.Restore(damaged));Bad("FLIPBOOK_SNAPSHOT_BOUNDS",()=>resumed.Restore(new byte[2]));
void Corrupt(int at,string code){byte[] bytes=saved.ToArray();bytes[at]^=1;SHA256.HashData(bytes.AsSpan(0,168)).CopyTo(bytes.AsSpan(168));Bad(code,()=>resumed.Restore(bytes));}
Corrupt(0,"FLIPBOOK_SNAPSHOT_VERSION");Corrupt(8,"FLIPBOOK_SNAPSHOT_CLIP");Corrupt(40,"FLIPBOOK_SNAPSHOT_SETTINGS");Corrupt(80,"FLIPBOOK_SNAPSHOT_FORMAT");Corrupt(167,"TWEEN_SNAPSHOT_HASH");
Bad("FLIPBOOK_SNAPSHOT_CLIP",()=>new SpriteFlipbookPlayer(FlipbookSamples.Uniform(atlas)).Restore(saved));Bad("FLIPBOOK_SNAPSHOT_SETTINGS",()=>new SpriteFlipbookPlayer(clip,new(){Reverse=true}).Restore(saved));
Check(resumed.Save().SequenceEqual(accepted),"all failed snapshot candidates keep accepted playback bytes");
var scene=new SpriteScene();var handle=scene.Create("actor",new(atlas.Get("walk0")));resumed.Apply(scene,handle);Check(scene.Get(handle).Description.Sprite==resumed.Frame.Sprite,"applying a sampled frame uses the real SpriteScene asset binding");
scene.Remove(handle);scene.Create("actor",new(atlas.Get("walk0")));string sceneBefore=scene.ToJson();byte[] playerBefore=resumed.Save();Bad("SPRITE_STALE_HANDLE",()=>resumed.Apply(scene,handle));Check(scene.ToJson()==sceneBefore&&resumed.Save().SequenceEqual(playerBefore),"stale target application cannot mutate a recycled sprite or its clock");
Exception? error=null;var thread=new Thread(()=>{try{resumed.Restart();}catch(Exception e){error=e;}});thread.Start();thread.Join();Check(error is GameException{Code:"FLIPBOOK_THREAD"},"playback mutation has one owner thread");
File.WriteAllText(Path.Combine(output,"clip.json"),clip.ToJson());File.WriteAllBytes(Path.Combine(output,"flipbook.bin"),loop.Save());File.WriteAllText(Path.Combine(output,"scene.json"),scene.ToJson());
Console.WriteLine($"Sprite flipbook: {checks} checks passed.");
