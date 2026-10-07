using System.Text;
using System.Xml.Linq;
using Engine.Gameplay;

namespace Engine.Gameplay.SdkGenerator;

internal static class PhysicsWalkDevelopmentTemplate
{
    internal static readonly string[] Sources=[..PhysicsWalkTemplate.Sources,"DevelopmentEcsGame.cs.template","DevelopmentCode.cs.template","DevelopmentProgram.cs.template","DevelopmentChecks.cs.template","PhysicsWalkLogic.cs.template"];
    private static readonly string[] Projects=["Engine.Contracts","Engine.Core","Engine.Physics","Engine.Physics.Session","Engine.Simulation","Engine.Rendering","Engine.Rendering.Vulkan","Engine.Development"];
    internal static void GenerateInto(TemplateDescriptor d,byte[] bytes,string template,string root,string name,string output,BinarySdkBinding? binary=null)
    {
        if(d.Id!="physics-walk-v2"||d.TargetFramework!="net10.0"||d.Runtime!="win-x64"||d.Factory!="PhysicsWalkEcsGame"||d.Serializer!="DEVHOST1/PWECDEV1"||d.SaveMigration!="version1-strict-no-layout-migration"||!d.SourceFiles.SequenceEqual(Sources)||d.ContentFiles is not {Length:0}||!d.PublicProjects.SequenceEqual(Projects)||d.ShaderFiles.Length!=6)throw new GameException("SDK_PHYSICS_DEVELOPMENT_SCHEMA");
        foreach(string file in Sources)
        {string text=File.ReadAllText(AssetCache.SafePath(template,file));File.WriteAllText(AssetCache.SafePath(output,file[..^9]),text.Replace("namespace Samples.PhysicsWalk;","namespace Generated."+name+";",StringComparison.Ordinal),new UTF8Encoding(false));}
        string projectText=File.ReadAllText(AssetCache.SafePath(template,"PhysicsWalk.csproj.template")).Replace("namespace Samples.PhysicsWalk%3B","namespace Generated."+name+"%3B",StringComparison.Ordinal);
        var project=XDocument.Parse(projectText);project.Root!.AddFirst(new XElement("PropertyGroup",new XElement("EnableGameDevelopment","true")));
        foreach(var reference in project.Descendants("ProjectReference"))
        {string path=reference.Attribute("Include")!.Value.Replace("../","src/",StringComparison.Ordinal);reference.SetAttributeValue("Include",AssetCache.SafePath(root,path));}
        if(binary is null)project.Save(Path.Combine(output,name+".csproj"));else binary.WriteProject(output,name,project);
        var files=Directory.GetFiles(output).Order(StringComparer.Ordinal).Select(p=>new GeneratedFile(Path.GetFileName(p),GameFormat.Hash(File.ReadAllBytes(p)),new FileInfo(p).Length)).ToArray();
        var refs=Projects.Select(p=>AssetCache.SafePath(root,"src/"+p+"/"+p+".csproj")).ToArray();
        GameEvidence.Write(Path.Combine(output,"game-sdk-manifest.json"),new TemplateManifest(4,name,d.Id,GameFormat.Hash(bytes),binary is null?root:"",binary is null?refs:[],"Generated."+name+".PhysicsWalkEcsGame",d.Serializer,d.SaveMigration,d.ShaderFiles,files,"Windows x64 general primitive schema ECS / pinned six Physics roots / binary full checkpoint / generic Console / CoreCLR actual Method and NativeAOT actual rebuild-restart; arbitrary layout migration not supplied",binary?.Describe(output)),SdkJson.Default.TemplateManifest);
    }
}
