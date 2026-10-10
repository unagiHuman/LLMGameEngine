using System.Text;
using System.Xml.Linq;
using Engine.Gameplay;

namespace Engine.Gameplay.SdkGenerator;

internal static class PhysicsMutableControllerDevelopmentTemplate
{
    internal static readonly string[] Sources=["MutableControllerScene.cs.template","MutableControllerGame.cs.template","MutableControllerCommands.cs.template",
        "MutableControllerGameSnapshot.cs.template","MutableControllerInspect.cs.template","PhysicsMutableControllerPresentation.cs.template",
        "PhysicsMutableControllerCapture.cs.template","PhysicsMutableControllerLogic.cs.template","DevelopmentCode.cs.template","DevelopmentProgram.cs.template",
        "ControllerGameChecks.cs.template","ControllerGameContinuation.cs.template","Program.cs.template"];
    private static readonly string[] Projects=["Engine.Contracts","Engine.Core","Engine.Physics","Engine.Physics.Session","Engine.Simulation","Engine.Rendering","Engine.Rendering.Vulkan","Engine.Development"];
    private static readonly string[] Shaders=["forward.vert.spv","forward.frag.spv","shadow.vert.spv","ui.vert.spv","ui.frag.spv","forward.frag.spv.reflection.json"];
    internal static void GenerateInto(TemplateDescriptor descriptor,byte[] bytes,string template,string root,string name,string output,BinarySdkBinding? binary=null)
    {
        if(descriptor.SchemaVersion!=8||descriptor.Id!="physics-mutable-controller-v1"||descriptor.Serializer!="DEVHOST1/MUTCGM01"||descriptor.SaveMigration!="version1-strict-no-layout-migration"||descriptor.Factory!="PhysicsMutableControllerGame"
            ||descriptor.TargetFramework!="net10.0"||descriptor.Runtime!="win-x64"||descriptor.SourceFiles is null||!descriptor.SourceFiles.SequenceEqual(Sources)||descriptor.ContentFiles is not {Length:0}
            ||descriptor.PublicProjects is null||!descriptor.PublicProjects.SequenceEqual(Projects)||descriptor.ShaderFiles is null||!descriptor.ShaderFiles.SequenceEqual(Shaders))throw new GameException("SDK_PHYSICS_MUTABLE_CONTROLLER_SCHEMA");
        var references=Projects.Select(p=>AssetCache.SafePath(root,"src/"+p+"/"+p+".csproj")).ToArray();if(binary is null&&references.Any(p=>!File.Exists(p)))throw new GameException("SDK_ENGINE_MISSING");
        foreach(string source in Sources)
        {
            string text=File.ReadAllText(AssetCache.SafePath(template,source));File.WriteAllText(AssetCache.SafePath(output,source[..^9]),text.Replace("namespace Samples.PhysicsMutableController;","namespace Generated."+name+";",StringComparison.Ordinal),new UTF8Encoding(false));
        }
        string projectText=File.ReadAllText(AssetCache.SafePath(template,"Samples.PhysicsMutableController.csproj.template")).Replace("namespace Samples.PhysicsMutableController%3B","namespace Generated."+name+"%3B",StringComparison.Ordinal);
        var project=XDocument.Parse(projectText);foreach(var reference in project.Descendants("ProjectReference")){string path=reference.Attribute("Include")!.Value.Replace("../","src/",StringComparison.Ordinal);reference.SetAttributeValue("Include",AssetCache.SafePath(root,path));}
        if(binary is null)project.Save(Path.Combine(output,name+".csproj"));else binary.WriteProject(output,name,project);File.WriteAllText(Path.Combine(output,"README.md"),File.ReadAllText(AssetCache.SafePath(template,"README.md")),new UTF8Encoding(false));
        var files=Directory.GetFiles(output).Order(StringComparer.Ordinal).Select(p=>new GeneratedFile(Path.GetFileName(p),GameFormat.Hash(File.ReadAllBytes(p)),new FileInfo(p).Length)).ToArray();
        GameEvidence.Write(Path.Combine(output,"game-sdk-manifest.json"),new TemplateManifest(8,name,descriptor.Id,GameFormat.Hash(bytes),binary is null?root:"",binary is null?references:[],"Generated."+name+".PhysicsMutableControllerGame",descriptor.Serializer,descriptor.SaveMigration,Shaders,files,
            "Windows x64 public MutableControllerSession v15 / single pinned upright kinematic Capsule / mutable static and translation-only terrain / Ground and step target exact Entity owner/hash / complete primary command and recorded Score logic ledger MUTCGM01 / DEVHOST1 / owned canonical Mesh two chunks / FIFO64 and game reserve63 / independent asset-changing Renderer candidates / actual CoreCLR Method or NativeAOT rebuild restart. Dynamic push, rotating platforms, arbitrary layout migration and older Walk/Mutable game codec migration are rejected.",binary?.Describe(output)),SdkJson.Default.TemplateManifest);
    }
}
