using System.Text;
using System.Xml.Linq;
using Engine.Gameplay;

namespace Engine.Gameplay.SdkGenerator;

internal static class GameSkeletonTemplate
{
    private static readonly string[] Projects = ["Engine.Core", "Engine.Contracts", "Engine.Gameplay", "Engine.Assets", "Engine.Gameplay.Scene", "Engine.Platform.Windows", "Engine.Simulation", "Engine.Physics", "Engine.Physics.Session", "Engine.Rendering", "Engine.Rendering.Vulkan"];
    private static readonly string[] Sources = ["GameRules.cs.template", "GameShell.cs.template", "SceneDraw.cs.template", "Program.cs.template"];
    private static readonly string[] Shaders = ["forward.vert.spv", "forward.frag.spv", "shadow.vert.spv", "ui.vert.spv", "ui.frag.spv",
        "forward.frag.spv.reflection.json", "forward-fxaa.comp.spv", "forward-fxaa.comp.spv.reflection.json",
        "material-default/package.json", "ui-overlay.vert.spv", "ui-overlay.frag.spv"];
    private static readonly string[] ThreeFiles = [".editorconfig", "skeleton-render-profile.txt",
        "AuthorShaders/ThreeScene.cs", "AuthorShaders/MaterialModule.cs.txt", "AuthorShaders/PostModule.cs.txt"];

    internal static void GenerateInto(TemplateDescriptor descriptor, byte[] bytes, string template, string root, string name, string output, BinarySdkBinding? binary)
    {
        bool three = descriptor.Variant == "game-three";
        if (descriptor.SchemaVersion != 36 || descriptor.Id != "game-skeleton-v1" || descriptor.Factory != "GameShell.Create" || descriptor.Serializer != "SkeletonJson"
            || descriptor.SaveMigration != "game-skeleton-strict-v1" || descriptor.TargetFramework != "net10.0" || descriptor.Runtime != "win-x64"
            || descriptor.SourceFiles is null || !descriptor.SourceFiles.SequenceEqual(Sources)
            || descriptor.ContentFiles is null || !descriptor.ContentFiles.SequenceEqual(three ? ThreeFiles : [])
            || descriptor.PublicProjects is null || !descriptor.PublicProjects.SequenceEqual(Projects)
            || descriptor.ShaderFiles is null || !descriptor.ShaderFiles.SequenceEqual(Shaders)) throw new GameException("SDK_GAME_SKELETON_TEMPLATE_SCHEMA");
        string host = three ? Path.Combine(Path.GetDirectoryName(template)!, "game-skeleton") : template;
        var references = Projects.Select(p => AssetCache.SafePath(root, "src/" + p + "/" + p + ".csproj")).ToArray();
        if (binary is null && references.Any(p => !File.Exists(p))) throw new GameException("SDK_ENGINE_MISSING");
        string SourcePath(string file) => AssetCache.SafePath(file is "GameRules.cs.template" or "README.md" ? template : host, file);
        foreach (string path in Sources.Concat(["README.md", "Samples.SceneWindow.csproj.template"]))
            if (!File.Exists(SourcePath(path))) throw new GameException("SDK_GAME_SKELETON_TEMPLATE_INPUT");
        foreach (string source in Sources)
            File.WriteAllText(AssetCache.SafePath(output, source[..^9]), File.ReadAllText(SourcePath(source))
                .Replace("namespace Samples.Scene;", "namespace Generated." + name + ";", StringComparison.Ordinal)
                .Replace("using Samples.Scene;", "using Generated." + name + ";", StringComparison.Ordinal), new UTF8Encoding(false));
        var project = XDocument.Parse(File.ReadAllText(SourcePath("Samples.SceneWindow.csproj.template")));
        foreach (var reference in project.Descendants("ProjectReference"))
            reference.SetAttributeValue("Include", AssetCache.SafePath(root, reference.Attribute("Include")!.Value.Replace("../", "src/", StringComparison.Ordinal)));
        if (binary is null) project.Save(Path.Combine(output, name + ".csproj")); else binary.WriteProject(output, name, project);
        File.Copy(SourcePath("README.md"), Path.Combine(output, "README.md"), false);
        if (three)
        {
            foreach (string relative in ThreeFiles)
            {
                string destination = AssetCache.SafePath(output, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(AssetCache.SafePath(template, relative), destination, false);
            }
            string adapter = binary is null ? AssetCache.SafePath(root, "eng/binary-sdk/examples/three-host/ThreeSceneRules.cs")
                : AssetCache.SafePath(template, "ThreeSceneRules.cs");
            File.Copy(adapter, Path.Combine(output, "ThreeSceneRules.cs"), false);
        }
        if (binary is not null)
        {
            File.WriteAllText(Path.Combine(output, "skeleton-shadow-depth.txt"), "CoverageProjectedMip\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(output, "skeleton-color-shadow-receiver.txt"), "SelectedCascade\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(output, "skeleton-depth-prepass.txt"), "Main\n", new UTF8Encoding(false));
        }
        var files = (binary?.GameFiles(output) ?? Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories)).Order(StringComparer.Ordinal)
            .Select(p => new GeneratedFile(Path.GetRelativePath(output, p).Replace('\\', '/'), GameFormat.Hash(File.ReadAllBytes(p)), new FileInfo(p).Length)).ToArray();
        string scope = three ? "Three.js-style Windows Forward authoring. Edit AuthorShaders/ThreeScene.cs. The standard skeleton supplies game state, development sessions, capture and inspection."
            : "Generic rules-free 64Hz game skeleton with owned state/input/physics checkpoint, HUD Fit advice, offscreen capture and Windows smoke/script host. GameRules is the authoring entry point.";
        GameEvidence.Write(Path.Combine(output, "game-sdk-manifest.json"), new TemplateManifest(descriptor.SchemaVersion, name, descriptor.Id, GameFormat.Hash(bytes), binary is null ? root : "", binary is null ? references : [],
            "GameShell.Create", descriptor.Serializer, descriptor.SaveMigration, Shaders, files, scope, binary?.Describe(output))
            { TemplateVariant = descriptor.Variant }, SdkJson.Default.TemplateManifest);
    }
}
