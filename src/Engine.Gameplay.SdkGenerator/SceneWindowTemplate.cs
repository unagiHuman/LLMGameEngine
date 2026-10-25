using System.Text;
using System.Xml.Linq;
using Engine.Gameplay;

namespace Engine.Gameplay.SdkGenerator;

internal static class SceneWindowTemplate
{
    internal static readonly string[] Sources=["SceneGame.cs.template","Png.cs.template","Program.cs.template"];
    private static readonly string[] Projects=["Engine.Core","Engine.Contracts","Engine.Gameplay","Engine.Assets","Engine.Gameplay.Scene","Engine.Platform.Windows","Engine.Simulation","Engine.Physics","Engine.Physics.Session","Engine.Rendering","Engine.Rendering.Vulkan"];
    private static readonly string[] Shaders=["forward.vert.spv","forward.frag.spv","shadow.vert.spv","ui.vert.spv","ui.frag.spv","forward.frag.spv.reflection.json","material-default/package.json"];
    internal static void GenerateInto(TemplateDescriptor descriptor,byte[] bytes,string template,string root,string name,string output,BinarySdkBinding? binary)
    {
        bool audio=descriptor.SchemaVersion==13&&descriptor.Id=="scene-audio-v1";
        bool events=descriptor.SchemaVersion==14&&descriptor.Id=="scene-events-v1";
        bool kit=descriptor.SchemaVersion==15&&descriptor.Id=="scene-kit-v1";
        bool flow=descriptor.SchemaVersion==16&&descriptor.Id=="scene-flow-v1";
        string? g4=descriptor.SchemaVersion switch{17=>"camera",18=>"tween",19=>"sprite",20=>"flipbook",21=>"physics2d",22=>"tilemap",_=>null};
        bool g4Valid=g4 is not null&&descriptor.Id=="scene-"+g4+"-v1";
        bool imageUi=g4Valid||audio||events||kit||flow||descriptor.SchemaVersion==12&&descriptor.Id=="scene-ui-v1";
        string[] sources=g4 is "sprite"?[..Sources,"SpriteSamples.cs.template"]:g4 is "flipbook"?[..Sources,"FlipbookSamples.cs.template"]:g4 is "physics2d"?[..Sources,"Physics2DSamples.cs.template"]:g4 is "tilemap"?[..Sources,"TilemapSamples.cs.template"]:audio?[..Sources,"AudioAssets.cs.template"]:events?[..Sources,"EventRules.cs.template"]:kit?[..Sources,"KitScenario.cs.template"]:Sources;
        string[] shaderFiles=imageUi?[..Shaders,"ui-overlay.vert.spv","ui-overlay.frag.spv"]:Shaders;
        string factory=flow?"SceneGame.Definitions":"SceneGame.Create",serializer=flow?"GameplaySceneFlow":"MutableRigidSession",migration=flow?"engine-flow-checkpoint-strict":"engine-session-lineage-strict";
        if(g4 is not null){serializer=g4 switch{"camera"=>"CameraRigController","tween"=>"TweenPlayer","sprite"=>"SpriteScene","flipbook"=>"SpriteFlipbookPlayer","physics2d"=>"Physics2DScene",_=>"TilemapMap"};migration="engine-g4-"+g4+"-strict";}
        if(!(imageUi||descriptor.SchemaVersion==11&&descriptor.Id=="scene-window-v1")||descriptor.Factory!=factory||descriptor.Serializer!=serializer||descriptor.SaveMigration!=migration
            ||descriptor.TargetFramework!="net10.0"||descriptor.Runtime!="win-x64"||descriptor.SourceFiles is null||!descriptor.SourceFiles.SequenceEqual(sources)||descriptor.ContentFiles is not{Length:0}
            ||descriptor.PublicProjects is null||!descriptor.PublicProjects.SequenceEqual(Projects)||descriptor.ShaderFiles is null||!descriptor.ShaderFiles.SequenceEqual(shaderFiles))throw new GameException("SDK_SCENE_WINDOW_TEMPLATE_SCHEMA");
        var references=Projects.Select(p=>AssetCache.SafePath(root,"src/"+p+"/"+p+".csproj")).ToArray();
        if(binary is null&&references.Any(p=>!File.Exists(p)))throw new GameException("SDK_ENGINE_MISSING");
        foreach(string source in sources)
            File.WriteAllText(AssetCache.SafePath(output,source[..^9]),File.ReadAllText(AssetCache.SafePath(template,source)).Replace("namespace Samples.Scene;","namespace Generated."+name+";",StringComparison.Ordinal).Replace("using Samples.Scene;","using Generated."+name+";",StringComparison.Ordinal),new UTF8Encoding(false));
        var project=XDocument.Parse(File.ReadAllText(AssetCache.SafePath(template,"Samples.SceneWindow.csproj.template")));
        foreach(var reference in project.Descendants("ProjectReference"))reference.SetAttributeValue("Include",AssetCache.SafePath(root,reference.Attribute("Include")!.Value.Replace("../","src/",StringComparison.Ordinal)));
        if(binary is null)project.Save(Path.Combine(output,name+".csproj"));else binary.WriteProject(output,name,project);
        File.WriteAllText(Path.Combine(output,"README.md"),File.ReadAllText(AssetCache.SafePath(template,"README.md")),new UTF8Encoding(false));
        var files=Directory.GetFiles(output).Order(StringComparer.Ordinal).Select(p=>new GeneratedFile(Path.GetFileName(p),GameFormat.Hash(File.ReadAllBytes(p)),new FileInfo(p).Length)).ToArray();
        string note=g4Valid?"Windows x64 G4 "+g4+": independent game sources using the shared scene-window DLL family, interactive mouse/keyboard camera, explicit save/restore and bounded real-window self-test with native near/far/travel captures. State owners remain explicit; this is not a full-game checkpoint. Web, general dynamic 2D physics, animation events and autotiling remain separate work. Zero ordinary CPU image-transfer GPU presentation with explicit diagnostics."
            :flow?"Windows x64 owned Scene Flow: Title/Play/Pause/GameOver/Retry, isolated scene factories, failed candidate retention, explicit physics+Logic checkpoint, and host input cancellation. Camera/UI/audio state and cross-owner simulation-step atomicity are outside the checkpoint. Web and async loading remain separate work. Zero ordinary CPU image-transfer GPU presentation with explicit diagnostics."
            :kit?"Windows x64 composable Gameplay Kit: HP/damage/heal, Score, Timer, cross-entity Pickup reward, Door and Goal in the existing atomic Logic/ECS. Shared events connect physical triggers/contact, UI, actions and pointer samples. Event history replays Logic; physics and Logic saves remain separate owners. Full-game checkpoint and Web remain separate work. Zero ordinary CPU image-transfer GPU presentation with explicit diagnostics."
            :events?"Windows x64 shared typed events, generation-aware physics trigger/contact adapters, composable conditions, and saved once/cooldown Logic triggers. Real physics, UI, action and pointer events drive an independent game. Event history replays Logic; physics and Logic saves remain separate owners. Full-game checkpoint and Web remain separate work. Zero ordinary CPU image-transfer GPU presentation with explicit diagnostics."
            :audio?"Windows x64 WAV asset cook/cache, immutable Q1.31 clips, bounded stereo mixer with looping BGM, simultaneous effects and bus gain, continuous waveOut output independent of GPU ticks. Japanese UI, Logic Score and CPU-mesh world selection. Audio is presentation state; full-game checkpoint, Web, streaming, fade and spatial audio remain separate work. Actual device output and physical speaker audibility are distinct. Zero ordinary CPU image-transfer GPU presentation with explicit diagnostics."
            :imageUi?"Windows x64 Japanese text cook/cache, portable TEXTA001 through AssetCache, retained UI Button/Focus/Anchor with pointer ownership, Logic Score and CPU-mesh world selection. UI transient state and complete game checkpoint/replay, Web, physical touch/gamepad and modal focus scopes remain separate work. Zero ordinary CPU image-transfer GPU presentation with explicit diagnostics."
            :"Windows x64 Primitive/SceneGraph/ECS/rigid APIs, owned CPU-mesh picking and generation-checked click/drag. Action/pointer recording drives the same camera, physics and atomic Logic update on replay. Session and Logic snapshots are separate owners, not a full-game checkpoint. Zero ordinary CPU image-transfer GPU presentation with explicit diagnostics. Web, real-device certification and other camera modes remain separate work.";
        GameEvidence.Write(Path.Combine(output,"game-sdk-manifest.json"),new TemplateManifest(descriptor.SchemaVersion,name,descriptor.Id,GameFormat.Hash(bytes),binary is null?root:"",binary is null?references:[],"Generated."+name+"."+factory,
            descriptor.Serializer,descriptor.SaveMigration,shaderFiles,files,note,binary?.Describe(output)),SdkJson.Default.TemplateManifest);
    }
}
