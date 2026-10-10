using System.Text;
using System.Xml.Linq;
using Engine.Gameplay;

namespace Engine.Gameplay.SdkGenerator;

internal static class PhysicsMutableDevelopmentTemplate
{
    internal static readonly string[] LegacySources = [
        "MutableGame.cs.template", "MutableScene.cs.template", "PhysicsMutablePresentation.cs.template",
        "PhysicsMutableLogic.cs.template", "DevelopmentCode.cs.template", "DevelopmentProgram.cs.template",
        "DevelopmentChecks.cs.template", "Program.cs.template"
    ];
    internal static readonly string[] Sources = [
        "MutableGame.cs.template", "MutableScene.cs.template", "MutableAuthoringGame.cs.template",
        "MutableAuthoringInspect.cs.template", "MutableAuthoringPresets.cs.template",
        "PhysicsMutablePresentation.cs.template", "PhysicsMutableAuthoringPresentation.cs.template",
        "PhysicsMutableCapture.cs.template", "PhysicsMutableLogic.cs.template", "DevelopmentCode.cs.template",
        "DevelopmentProgram.cs.template", "DevelopmentChecks.cs.template", "AuthoringGameChecks.cs.template", "Program.cs.template"
    ];
    private static readonly string[] Projects = [
        "Engine.Contracts", "Engine.Core", "Engine.Physics", "Engine.Physics.Session", "Engine.Simulation",
        "Engine.Rendering", "Engine.Rendering.Vulkan", "Engine.Development"
    ];
    private static readonly string[] Shaders = [
        "forward.vert.spv", "forward.frag.spv", "shadow.vert.spv", "ui.vert.spv", "ui.frag.spv",
        "forward.frag.spv.reflection.json"
    ];

    internal static void GenerateInto(TemplateDescriptor descriptor, byte[] bytes, string template, string root, string name, string output,BinarySdkBinding? binary=null)
    {
        bool supported = (descriptor.SchemaVersion, descriptor.Id, descriptor.Serializer, descriptor.SaveMigration) is
            (5, "physics-mutable-v1", "DEVHOST1/MUTGAME1/RIGSES12", "version1-strict-no-layout-migration") or
            (6, "physics-mutable-v2", "DEVHOST1/MUTGAME2/RIGSES13", "version2-strict-legacy-v1-no-layout-migration") or
            (7, "physics-mutable-v3", "DEVHOST1/MUTGAME3/RIGSES14", "version3-strict-legacy-v1-v2-no-layout-migration");
        string[] sourceFiles = descriptor.SchemaVersion == 7 ? Sources : LegacySources;
        if (!supported || descriptor.TargetFramework != "net10.0" || descriptor.Runtime != "win-x64" ||
            descriptor.Factory != "PhysicsMutableGame" || descriptor.SourceFiles is null || !descriptor.SourceFiles.SequenceEqual(sourceFiles) ||
            descriptor.ContentFiles is not { Length: 0 } || descriptor.PublicProjects is null || !descriptor.PublicProjects.SequenceEqual(Projects) ||
            descriptor.ShaderFiles is null || !descriptor.ShaderFiles.SequenceEqual(Shaders)) throw new GameException("SDK_PHYSICS_MUTABLE_SCHEMA");
        string[] references = Projects.Select(project => AssetCache.SafePath(root, "src/" + project + "/" + project + ".csproj")).ToArray();
        if (binary is null&&references.Any(path => !File.Exists(path))) throw new GameException("SDK_ENGINE_MISSING");
        foreach (string source in sourceFiles)
        {
            string text = File.ReadAllText(AssetCache.SafePath(template, source));
            File.WriteAllText(AssetCache.SafePath(output, source[..^9]),
                text.Replace("namespace Samples.PhysicsMutable;", "namespace Generated." + name + ";", StringComparison.Ordinal), new UTF8Encoding(false));
        }
        string projectText = File.ReadAllText(AssetCache.SafePath(template, "Samples.PhysicsMutable.csproj.template"))
            .Replace("namespace Samples.PhysicsMutable%3B", "namespace Generated." + name + "%3B", StringComparison.Ordinal);
        var project = XDocument.Parse(projectText);
        foreach (var reference in project.Descendants("ProjectReference"))
        {
            string path = reference.Attribute("Include")!.Value.Replace("../", "src/", StringComparison.Ordinal);
            reference.SetAttributeValue("Include", AssetCache.SafePath(root, path));
        }
        if(binary is null)project.Save(Path.Combine(output, name + ".csproj"));else binary.WriteProject(output,name,project);
        if(descriptor.SchemaVersion==7)
            File.WriteAllText(Path.Combine(output,"README.md"),File.ReadAllText(AssetCache.SafePath(template,"README.md"))
                .Replace("Generated.__GAME__", "Generated."+name, StringComparison.Ordinal),new UTF8Encoding(false));
        var files = Directory.GetFiles(output).Order(StringComparer.Ordinal).Select(path =>
            new GeneratedFile(Path.GetFileName(path), GameFormat.Hash(File.ReadAllBytes(path)), new FileInfo(path).Length)).ToArray();
        GameEvidence.Write(Path.Combine(output, "game-sdk-manifest.json"),
            new TemplateManifest(descriptor.SchemaVersion, name, descriptor.Id, GameFormat.Hash(bytes), binary is null?root:"", binary is null?references:[],
                "Generated." + name + ".PhysicsMutableGame", descriptor.Serializer, descriptor.SaveMigration, descriptor.ShaderFiles, files,
                descriptor.SchemaVersion switch
                {
                    7 => "Windows x64 explicit PhysicsMutableProfile.Authoring development factory / public MutableRigidSession v14 / Body64 primitive raw definition CAS / Plane16 and static Mesh16 owned canonical Cook lifecycle / mutable BallSocket-Hinge joint lifetimes / full ECS handles / FIFO64 and game pending63 / complete MUTGAME3 and DEVHOST1; parameterless and bool constructors retain v2/v1 meanings; strict MUTGAME1/2 legacy loads retain their v12/13 profiles / staged asset-changing capture / Console and actual CoreCLR Method or NativeAOT rebuild-restart; schema layout migration, moving Mesh and rotating terrain remain unsupported",
                    6 => "Windows x64 public MutableRigidSession v13 / Body64 and mutable BallSocket-Hinge joint lifetimes / slot-generation / Session FIFO64 and game pending63 / complete MUTGAME2 and DEVHOST1; strict MUTGAME1 legacy loads retain v12 and reject Joint editing / Console and actual CoreCLR Method or NativeAOT rebuild-restart; Plane/Mesh topology and schema layout migration remain fixed",
                    _ => "Windows x64 public MutableRigidSession / Body64 / primitive lifecycle / slot-generation / Session FIFO64 and game pending63 / complete MUTGAME1 and DEVHOST1 / Console and actual CoreCLR Method or NativeAOT rebuild-restart; Plane/Mesh/Joint topology and schema layout migration remain fixed"
                },binary?.Describe(output)),
            SdkJson.Default.TemplateManifest);
    }
}
