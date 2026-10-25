using System.Text;
using System.Xml.Linq;
using Engine.Gameplay;

namespace Engine.Gameplay.SdkGenerator;

internal static class SceneAnimationTemplate
{
    private static readonly string[] Projects = ["Engine.Core","Engine.Contracts","Engine.Gameplay","Engine.Assets","Engine.Gameplay.Scene","Engine.Platform.Windows","Engine.Simulation","Engine.Physics","Engine.Physics.Session","Engine.Rendering","Engine.Rendering.Vulkan"];
    private static readonly string[] Shaders = ["forward.vert.spv","forward.frag.spv","shadow.vert.spv","ui.vert.spv","ui.frag.spv","forward.frag.spv.reflection.json","material-default/package.json","ui-overlay.vert.spv","ui-overlay.frag.spv"];
    internal static void GenerateInto(TemplateDescriptor descriptor, byte[] bytes, string template, string root, string name, string output, BinarySdkBinding? binary)
    {
        string kind = descriptor.SchemaVersion switch { 23 => "skeletal", 24 => "animation-mixer", 25 => "animation-state", _ => throw new GameException("SDK_SCENE_ANIMATION_TEMPLATE_SCHEMA") };
        string serializer = descriptor.SchemaVersion switch { 23 => "GltfAnimationPlayer", 24 => "GltfAnimationMixer", _ => "GltfAnimationStateMachine" };
        string[] sources = kind == "animation-state" ? ["SceneGame.cs.template","Png.cs.template","Program.cs.template","StateLabDefinition.cs.template"] : ["SceneGame.cs.template","Png.cs.template","Program.cs.template"];
        string[] content = kind == "skeletal" ? ["Content/CC-BY-4.0.txt","Content/CesiumMan.glb","Content/LicenseRef-LegalMark-Cesium.txt","Content/README.md","Content/UPSTREAM.md"]
            : ["Content/CC-BY-4.0.txt","Content/CC0-1.0.txt","Content/Fox.glb","Content/README.md","Content/UPSTREAM.md"];
        if (descriptor.Id != "scene-" + kind + "-v1" || descriptor.Factory != "SceneGame.Create" || descriptor.Serializer != serializer || descriptor.SaveMigration != "engine-g5-" + kind + "-strict"
            || descriptor.TargetFramework != "net10.0" || descriptor.Runtime != "win-x64" || descriptor.SourceFiles is null || !descriptor.SourceFiles.SequenceEqual(sources)
            || descriptor.ContentFiles is null || !descriptor.ContentFiles.SequenceEqual(content) || descriptor.PublicProjects is null || !descriptor.PublicProjects.SequenceEqual(Projects)
            || descriptor.ShaderFiles is null || !descriptor.ShaderFiles.SequenceEqual(Shaders)) throw new GameException("SDK_SCENE_ANIMATION_TEMPLATE_SCHEMA");
        var references = Projects.Select(p => AssetCache.SafePath(root, "src/" + p + "/" + p + ".csproj")).ToArray();
        if (binary is null && references.Any(p => !File.Exists(p))) throw new GameException("SDK_ENGINE_MISSING");
        foreach (string path in sources.Concat(content).Concat(["README.md","Samples.SceneWindow.csproj.template"]))
            if (!File.Exists(AssetCache.SafePath(template, path))) throw new GameException("SDK_SCENE_ANIMATION_TEMPLATE_INPUT");
        foreach (string source in sources)
            File.WriteAllText(AssetCache.SafePath(output, source[..^9]), File.ReadAllText(AssetCache.SafePath(template, source))
                .Replace("namespace Samples.Scene;", "namespace Generated." + name + ";", StringComparison.Ordinal)
                .Replace("using Samples.Scene;", "using Generated." + name + ";", StringComparison.Ordinal), new UTF8Encoding(false));
        Directory.CreateDirectory(Path.Combine(output, "Content"));
        foreach (string path in content) File.Copy(AssetCache.SafePath(template, path), AssetCache.SafePath(output, path), false);
        var project = XDocument.Parse(File.ReadAllText(AssetCache.SafePath(template, "Samples.SceneWindow.csproj.template")));
        foreach (var reference in project.Descendants("ProjectReference")) reference.SetAttributeValue("Include", AssetCache.SafePath(root, reference.Attribute("Include")!.Value.Replace("../", "src/", StringComparison.Ordinal)));
        if (binary is null) project.Save(Path.Combine(output, name + ".csproj")); else binary.WriteProject(output, name, project);
        File.Copy(AssetCache.SafePath(template, "README.md"), Path.Combine(output, "README.md"), false);
        var files = (binary?.GameFiles(output) ?? Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories)).Order(StringComparer.Ordinal)
            .Select(p => new GeneratedFile(Path.GetRelativePath(output, p).Replace('\\', '/'), GameFormat.Hash(File.ReadAllBytes(p)), new FileInfo(p).Length)).ToArray();
        const string note = "Windows x64 G5 glTF skin/TRS/CPU skinning, explicit Clip/Mixer/State Machine playback and snapshots. Owned model and license files are copied to Content; no engine source is compiled by binary games. Mouse/keyboard camera, native near/far/travel captures and resource recovery are checked by the bounded self-test. Animation is presentation; full-game checkpoint, GPU skinning, root motion, hierarchical graphs and Web remain separate work.";
        GameEvidence.Write(Path.Combine(output, "game-sdk-manifest.json"), new TemplateManifest(descriptor.SchemaVersion, name, descriptor.Id, GameFormat.Hash(bytes), binary is null ? root : "", binary is null ? references : [],
            "Generated." + name + ".SceneGame.Create", serializer, descriptor.SaveMigration, Shaders, files, note, binary?.Describe(output)), SdkJson.Default.TemplateManifest);
    }
}
