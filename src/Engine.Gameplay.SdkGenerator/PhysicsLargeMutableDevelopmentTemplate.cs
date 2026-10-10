using System.Text;
using System.Xml.Linq;
using Engine.Gameplay;

namespace Engine.Gameplay.SdkGenerator;

internal static class PhysicsLargeMutableDevelopmentTemplate
{
    internal const string Id = "physics-large-mutable-development-v1";
    internal const string Serializer = "DEVHOST1/LMUTGM01/RIGSES37";
    internal const string Migration = "current-only-version1-strict-no-profile-or-layout-migration";
    internal static readonly string[] Sources = ["PhysicsLargeMutableGame.cs.template", "LargeMutableScene.cs.template", "LargeMutableGameSnapshot.cs.template",
        "LargeMutableDisplay.cs.template", "PhysicsLargeMutablePresentation.cs.template", "PhysicsLargeMutableCapture.cs.template",
        "PhysicsMutableLogic.cs.template", "DevelopmentCode.cs.template", "DevelopmentProgram.cs.template", "Program.cs.template"];
    private static readonly string[] Projects = ["Engine.Contracts", "Engine.Core", "Engine.Physics", "Engine.Physics.Session", "Engine.Simulation",
        "Engine.Rendering", "Engine.Rendering.Vulkan", "Engine.Development"];
    private static readonly string[] Shaders = ["forward.vert.spv", "forward.frag.spv", "shadow.vert.spv", "ui.vert.spv", "ui.frag.spv", "forward.frag.spv.reflection.json"];

    internal static void GenerateInto(TemplateDescriptor descriptor, byte[] bytes, string template, string root, string name, string output)
    {
        if (descriptor.SchemaVersion != 10 || descriptor.Id != Id || descriptor.Serializer != Serializer || descriptor.SaveMigration != Migration
            || descriptor.Factory != "PhysicsLargeMutableGame" || descriptor.TargetFramework != "net10.0" || descriptor.Runtime != "win-x64"
            || descriptor.SourceFiles is null || !descriptor.SourceFiles.SequenceEqual(Sources) || descriptor.ContentFiles is not { Length: 0 }
            || descriptor.PublicProjects is null || !descriptor.PublicProjects.SequenceEqual(Projects)
            || descriptor.ShaderFiles is null || !descriptor.ShaderFiles.SequenceEqual(Shaders)) throw new GameException("SDK_PHYSICS_LARGE_MUTABLE_SCHEMA");
        var references = Projects.Select(p => AssetCache.SafePath(root, "src/" + p + "/" + p + ".csproj")).ToArray();
        if (references.Any(p => !File.Exists(p)) || !File.Exists(AssetCache.SafePath(root, "src/Engine.Reload.CoreClr/Engine.Reload.CoreClr.csproj")))
            throw new GameException("SDK_ENGINE_MISSING");
        foreach (string source in Sources)
        {
            string text = File.ReadAllText(AssetCache.SafePath(template, source));
            File.WriteAllText(AssetCache.SafePath(output, source[..^9]), text.Replace("namespace Samples.PhysicsMutable;", "namespace Generated." + name + ";", StringComparison.Ordinal), new UTF8Encoding(false));
        }
        string projectText = File.ReadAllText(AssetCache.SafePath(template, "PhysicsLargeMutable.csproj.template"))
            .Replace("namespace Samples.PhysicsMutable%3B", "namespace Generated." + name + "%3B", StringComparison.Ordinal);
        var project = XDocument.Parse(projectText);
        foreach (var reference in project.Descendants("ProjectReference"))
        {
            string path = reference.Attribute("Include")!.Value.Replace("../", "src/", StringComparison.Ordinal);
            reference.SetAttributeValue("Include", AssetCache.SafePath(root, path));
        }
        project.Save(Path.Combine(output, name + ".csproj"));
        File.WriteAllText(Path.Combine(output, "README.md"), File.ReadAllText(AssetCache.SafePath(template, "README.md"))
            .Replace("Generated.__GAME__", "Generated." + name, StringComparison.Ordinal), new UTF8Encoding(false));
        var files = Directory.GetFiles(output).Order(StringComparer.Ordinal).Select(p => new GeneratedFile(Path.GetFileName(p), GameFormat.Hash(File.ReadAllBytes(p)), new FileInfo(p).Length)).ToArray();
        GameEvidence.Write(Path.Combine(output, "game-sdk-manifest.json"), new TemplateManifest(10, name, Id, GameFormat.Hash(bytes), root, references,
            "Generated." + name + ".PhysicsLargeMutableGame", Serializer, Migration, Shaders, files,
            "Windows x64 explicit Large1000/4000 with Burst or NaturalSleep recipe. Independent current-only LMUTGM01 Game, RIGSES37 World/ECS Session and bounded DEVHOST1 history. Full-lifetime commands, reusable slots, synchronous spawn batches or explicit durable split256/Tick, exact accepted Fork and staged derived projection. Caller-owned workers1..32 default4, test logging default. Startup recipe/seed/profile inherit authenticated snapshots; explicit mismatches are rejected. No old SDK7 widening, implicit profile migration, large Controller integration, GPU Present or real-time64 certification."), SdkJson.Default.TemplateManifest);
    }
}
