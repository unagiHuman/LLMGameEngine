using System.Text;
using System.Xml.Linq;
using Engine.Gameplay;

namespace Engine.Gameplay.SdkGenerator;

internal static class BrowserHostTemplate
{
    private static readonly string[] Projects = ["Engine.Core", "Engine.Gameplay", "Engine.Gameplay.Browser.Runtime"];
    private static readonly string[] Sources = ["HostLab.cs.template", "BrowserExports.cs.template", "Verification.cs.template", "Program.cs.template"];
    private static readonly string[] Content = ["web/index.html", "web/main.mjs", "web/gpu-lab.mjs"];
    internal static void GenerateInto(TemplateDescriptor d, byte[] bytes, string template, string root, string name, string output, BinarySdkBinding? binary)
    {
        if (d.SchemaVersion != 32 || d.Id != "browser-host-v1" || d.TargetFramework != "net10.0" || d.Runtime != "win-x64;browser-wasm"
            || d.Factory != "Verification.Run" || d.Serializer != "HostLab" || d.SaveMigration != "engine-g7-browser-host-strict"
            || d.SourceFiles is null || !d.SourceFiles.SequenceEqual(Sources) || d.ContentFiles is null || !d.ContentFiles.SequenceEqual(Content)
            || d.PublicProjects is null || !d.PublicProjects.SequenceEqual(Projects) || d.ShaderFiles is not { Length: 0 }) throw new GameException("SDK_BROWSER_HOST_TEMPLATE_SCHEMA");
        foreach (string file in Sources.Concat(Content).Concat(["README.md", "BrowserHost.csproj.template"]))
            if (!File.Exists(AssetCache.SafePath(template, file))) throw new GameException("SDK_BROWSER_HOST_TEMPLATE_INPUT");
        var references = Projects.Select(p => AssetCache.SafePath(root, "src/" + p + "/" + p + ".csproj")).ToArray();
        if (binary is null && references.Any(p => !File.Exists(p))) throw new GameException("SDK_ENGINE_MISSING");
        foreach (string source in Sources)
            File.WriteAllText(AssetCache.SafePath(output, source[..^9]), File.ReadAllText(AssetCache.SafePath(template, source))
                .Replace("namespace Samples.BrowserHost;", "namespace Generated." + name + ";", StringComparison.Ordinal), new UTF8Encoding(false));
        foreach (string content in Content)
        {
            string target = AssetCache.SafePath(output, content); Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, File.ReadAllText(AssetCache.SafePath(template, content)).Replace("BrowserHostStarter.js", name + ".js", StringComparison.Ordinal), new UTF8Encoding(false));
        }
        var project = XDocument.Parse(File.ReadAllText(AssetCache.SafePath(template, "BrowserHost.csproj.template")));
        foreach (var reference in project.Descendants("ProjectReference")) reference.SetAttributeValue("Include", references.Single(r => Path.GetFileNameWithoutExtension(r) == (string?)reference.Attribute("Include")));
        if (binary is null) project.Save(Path.Combine(output, name + ".csproj")); else binary.WriteProject(output, name, project);
        File.Copy(AssetCache.SafePath(template, "README.md"), Path.Combine(output, "README.md"), false);
        var files = (binary?.GameFiles(output) ?? Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories)).Order(StringComparer.Ordinal)
            .Select(p => new GeneratedFile(Path.GetRelativePath(output, p).Replace('\\', '/'), GameFormat.Hash(File.ReadAllBytes(p)), new FileInfo(p).Length)).ToArray();
        const string scope = "Common GameHost / browser input and shared PCM mixer client, compiled from four owned sources against three engine DLLs for CoreCLR, Windows NativeAOT and NativeAOT-LLVM WASM. Client-owned WebGPU example, bounded real-browser tests and explicit checkpoint. Full Scene migration, Web SDK hot reload, audio streaming/spatial sound and frame performance certification remain separate work.";
        GameEvidence.Write(Path.Combine(output, "game-sdk-manifest.json"), new TemplateManifest(d.SchemaVersion, name, d.Id, GameFormat.Hash(bytes), binary is null ? root : "", binary is null ? references : [],
            "Generated." + name + ".Verification.Run", d.Serializer, d.SaveMigration, [], files, scope, binary?.Describe(output)), SdkJson.Default.TemplateManifest);
    }
}
