using System.Text;
using System.Xml.Linq;
using Engine.Gameplay;

namespace Engine.Gameplay.SdkGenerator;

internal static class SceneG6Template
{
    private static readonly string[] Projects = ["Engine.Core", "Engine.Contracts", "Engine.Gameplay", "Engine.Assets", "Engine.Gameplay.Scene", "Engine.Platform.Windows", "Engine.Simulation", "Engine.Physics", "Engine.Physics.Session", "Engine.Rendering", "Engine.Rendering.Vulkan"];
    private static readonly string[] Shaders = ["forward.vert.spv", "forward.frag.spv", "shadow.vert.spv", "ui.vert.spv", "ui.frag.spv", "forward.frag.spv.reflection.json", "material-default/package.json", "ui-overlay.vert.spv", "ui-overlay.frag.spv"];

    internal static void GenerateInto(TemplateDescriptor descriptor, byte[] bytes, string template, string root, string name, string output, BinarySdkBinding? binary)
    {
        var (kind, world, arena, serializer) = descriptor.SchemaVersion switch
        {
            26 => ("navigation-npc", "NavigationLabWorld", "", "NpcController"),
            27 => ("combat", "CombatLabWorld", "CombatArena", "CombatSystem"),
            28 => ("spawn-wave", "WaveLabWorld", "WaveArena", "SpawnDirector"),
            29 => ("inventory", "InventoryLabWorld", "InventoryArena", "ItemInventory"),
            30 => ("dialogue", "DialogueLabWorld", "DialogueArena", "DialogueSession"),
            _ => throw new GameException("SDK_SCENE_G6_TEMPLATE_SCHEMA")
        };
        string[] sources = arena.Length == 0 ? [world + ".cs.template", "Png.cs.template", "Program.cs.template"]
            : [world + ".cs.template", arena + ".cs.template", "Png.cs.template", "Program.cs.template"];
        if (descriptor.Id != "scene-" + kind + "-v1" || descriptor.Factory != world + ".Create" || descriptor.Serializer != serializer
            || descriptor.SaveMigration != "engine-g6-" + kind + "-strict" || descriptor.TargetFramework != "net10.0" || descriptor.Runtime != "win-x64"
            || descriptor.SourceFiles is null || !descriptor.SourceFiles.SequenceEqual(sources) || descriptor.ContentFiles is not { Length: 0 }
            || descriptor.PublicProjects is null || !descriptor.PublicProjects.SequenceEqual(Projects)
            || descriptor.ShaderFiles is null || !descriptor.ShaderFiles.SequenceEqual(Shaders)) throw new GameException("SDK_SCENE_G6_TEMPLATE_SCHEMA");
        var references = Projects.Select(p => AssetCache.SafePath(root, "src/" + p + "/" + p + ".csproj")).ToArray();
        if (binary is null && references.Any(p => !File.Exists(p))) throw new GameException("SDK_ENGINE_MISSING");
        foreach (string path in sources.Concat(["README.md", "Samples.SceneWindow.csproj.template"]))
            if (!File.Exists(AssetCache.SafePath(template, path))) throw new GameException("SDK_SCENE_G6_TEMPLATE_INPUT");
        foreach (string source in sources)
            File.WriteAllText(AssetCache.SafePath(output, source[..^9]), File.ReadAllText(AssetCache.SafePath(template, source))
                .Replace("namespace Samples.Scene;", "namespace Generated." + name + ";", StringComparison.Ordinal)
                .Replace("using Samples.Scene;", "using Generated." + name + ";", StringComparison.Ordinal), new UTF8Encoding(false));
        var project = XDocument.Parse(File.ReadAllText(AssetCache.SafePath(template, "Samples.SceneWindow.csproj.template")));
        foreach (var reference in project.Descendants("ProjectReference"))
            reference.SetAttributeValue("Include", AssetCache.SafePath(root, reference.Attribute("Include")!.Value.Replace("../", "src/", StringComparison.Ordinal)));
        if (binary is null) project.Save(Path.Combine(output, name + ".csproj")); else binary.WriteProject(output, name, project);
        File.Copy(AssetCache.SafePath(template, "README.md"), Path.Combine(output, "README.md"), false);
        var files = (binary?.GameFiles(output) ?? Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories)).Order(StringComparer.Ordinal)
            .Select(p => new GeneratedFile(Path.GetRelativePath(output, p).Replace('\\', '/'), GameFormat.Hash(File.ReadAllBytes(p)), new FileInfo(p).Length)).ToArray();
        const string scope = "Windows x64 G6 gameplay with authored primitives, Japanese UI, mouse/keyboard free camera and explicit owner snapshots. Binary games compile only their own sources. Bounded self-tests cover save/resume, rejected candidate retention, native near/far/travel captures and resource recovery. Snapshots cover the example's explicit state owners, not arbitrary full-game checkpoints. Navmesh, dynamic avoidance, weapon/animation coupling, general pooling, crafting, voice and Web remain separate work.";
        GameEvidence.Write(Path.Combine(output, "game-sdk-manifest.json"), new TemplateManifest(descriptor.SchemaVersion, name, descriptor.Id, GameFormat.Hash(bytes), binary is null ? root : "", binary is null ? references : [],
            "Generated." + name + "." + world + ".Create", serializer, descriptor.SaveMigration, Shaders, files, scope, binary?.Describe(output)), SdkJson.Default.TemplateManifest);
    }
}
