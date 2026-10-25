using System.Text;
using System.Xml.Linq;
using Engine.Gameplay;

namespace Engine.Gameplay.SdkGenerator;

internal static class SceneGameTemplate
{
    internal static readonly string[] Sources=["SceneGame.cs.template","SceneCapture.cs.template","Png.cs.template","Program.cs.template"];
    private static readonly string[] Projects=["Engine.Core","Engine.Contracts","Engine.Gameplay","Engine.Assets","Engine.Gameplay.Scene","Engine.Simulation","Engine.Physics","Engine.Physics.Session","Engine.Rendering","Engine.Rendering.Vulkan"];
    private static readonly string[] Shaders=["forward.vert.spv","forward.frag.spv","shadow.vert.spv","ui.vert.spv","ui.frag.spv","forward.frag.spv.reflection.json","material-default/package.json"];
    internal static void GenerateInto(TemplateDescriptor descriptor,byte[] bytes,string template,string root,string name,string output,BinarySdkBinding? binary)
    {
        if(descriptor.SchemaVersion!=10||descriptor.Id!="scene-game-v1"||descriptor.Factory!="SceneGame.Create"||descriptor.Serializer!="MutableRigidSession"||descriptor.SaveMigration!="engine-session-lineage-strict"
            ||descriptor.TargetFramework!="net10.0"||descriptor.Runtime!="win-x64"||descriptor.SourceFiles is null||!descriptor.SourceFiles.SequenceEqual(Sources)||descriptor.ContentFiles is not{Length:0}
            ||descriptor.PublicProjects is null||!descriptor.PublicProjects.SequenceEqual(Projects)||descriptor.ShaderFiles is null||!descriptor.ShaderFiles.SequenceEqual(Shaders))throw new GameException("SDK_SCENE_TEMPLATE_SCHEMA");
        var references=Projects.Select(p=>AssetCache.SafePath(root,"src/"+p+"/"+p+".csproj")).ToArray();
        if(binary is null&&references.Any(p=>!File.Exists(p)))throw new GameException("SDK_ENGINE_MISSING");
        foreach(string source in Sources)
            File.WriteAllText(AssetCache.SafePath(output,source[..^9]),File.ReadAllText(AssetCache.SafePath(template,source)).Replace("namespace Samples.Scene;","namespace Generated."+name+";",StringComparison.Ordinal),new UTF8Encoding(false));
        var project=XDocument.Parse(File.ReadAllText(AssetCache.SafePath(template,"Samples.Scene.csproj.template")));
        foreach(var reference in project.Descendants("ProjectReference"))reference.SetAttributeValue("Include",AssetCache.SafePath(root,reference.Attribute("Include")!.Value.Replace("../","src/",StringComparison.Ordinal)));
        if(binary is null)project.Save(Path.Combine(output,name+".csproj"));else binary.WriteProject(output,name,project);
        File.WriteAllText(Path.Combine(output,"README.md"),File.ReadAllText(AssetCache.SafePath(template,"README.md")),new UTF8Encoding(false));
        var files=Directory.GetFiles(output).Order(StringComparer.Ordinal).Select(p=>new GeneratedFile(Path.GetFileName(p),GameFormat.Hash(File.ReadAllBytes(p)),new FileInfo(p).Length)).ToArray();
        GameEvidence.Write(Path.Combine(output,"game-sdk-manifest.json"),new TemplateManifest(10,name,descriptor.Id,GameFormat.Hash(bytes),binary is null?root:"",binary is null?references:[],"Generated."+name+".SceneGame.Create",
            descriptor.Serializer,descriptor.SaveMigration,Shaders,files,"Windows x64 general Primitive/SceneGraph/ECS/rigid binding and static glTF example. Public engine APIs; engine-owned Session save/restore. CPU checks and explicit GPU captures. Interactive and Web hosts are separate integration work.",binary?.Describe(output)),SdkJson.Default.TemplateManifest);
    }
}
