using System.Text;
using System.Xml.Linq;
using Engine.Gameplay;

namespace Engine.Gameplay.SdkGenerator;

/// <summary>J9a: js-three (a three.js page; C# only starts the engine) and js-ecs (C# EcsWorld, the page draws it).
/// J14b: js-ecs-fast (the C# ECS fast path on several threads, the page draws one InstancedMesh; build/ecs-fast.props).
/// Binary SDK only: the product needs the SDK's js/engine modules, three.js r174 and fixed shaders (build/js.props).</summary>
internal static class JsTemplate
{
    private static readonly string[] Projects = ["Engine.Rendering.WebGL2", "Engine.Js", "Engine.Js.Ecs", "Engine.Js.Game"];
    private static readonly string[] FastProjects = [.. Projects, "Engine.Numerics.Deterministic", "Engine.Simulation.Fast", "Engine.Js.Ecs.Fast", "Engine.Physics.SoftStep", "Engine.Physics.SoftStep.Fast"];
    private static readonly string[] PageContent = ["src/index.html", "src/index.js"];
    // js-three-parts: a page made of parts that several agents make at the same time (js/engine/parts.js, check-parts.ps1).
    private static readonly string[] PartsContent = ["GAME.md", "contracts/enemies.d.ts", "contracts/hud.d.ts", "contracts/player.d.ts",
        "contracts/world.d.ts", "src/index.html", "src/index.js", "src/look.js",
        "src/parts.json", "src/parts/enemies/data.js", "src/parts/enemies/fake.js", "src/parts/enemies/index.js",
        "src/parts/enemies/test.js", "src/parts/hud/fake.js", "src/parts/hud/index.js", "src/parts/hud/test.js",
        "src/parts/player/data.js", "src/parts/player/fake.js", "src/parts/player/index.js", "src/parts/player/test.js",
        "src/parts/world/fake.js", "src/parts/world/index.js", "src/parts/world/test.js"];

    internal static void GenerateInto(TemplateDescriptor d, byte[] bytes, string template, string root, string name, string output, BinarySdkBinding? binary)
    {
        string[] sources = d.Id switch
        {
            "js-three-v1" or "js-three-parts-v1" => ["Program.cs.template"],
            "js-ecs-v1" => ["Program.cs.template", "GameWorld.cs.template"],
            "js-ecs-fast-v1" => ["Program.cs.template", "Swarm.cs.template", "Boxes.cs.template"],
            _ => throw new GameException("SDK_JS_TEMPLATE_SCHEMA"),
        };
        string[] projects = d.Id == "js-ecs-fast-v1" ? FastProjects : Projects, Content = d.Id == "js-three-parts-v1" ? PartsContent : PageContent;
        if (d.SchemaVersion != 37 || d.TargetFramework != "net10.0" || d.Runtime != "win-x64" || d.Factory != "JsGame.Run"
            || d.Serializer != "none" || d.SaveMigration != "none" || d.SourceFiles is null || !d.SourceFiles.SequenceEqual(sources)
            || d.ContentFiles is null || !d.ContentFiles.SequenceEqual(Content) || d.PublicProjects is null || !d.PublicProjects.SequenceEqual(projects)
            || d.ShaderFiles is not { Length: 0 }) throw new GameException("SDK_JS_TEMPLATE_SCHEMA");
        if (binary is null) throw new GameException("SDK_JS_TEMPLATE_BINARY_ONLY", "JS templates are generated from the binary SDK (new-game.ps1): the product takes the SDK's js/engine modules, three.js and shaders.");
        foreach (string file in sources.Concat(Content).Concat(["README.md", "JsGame.csproj.template"]))
            if (!File.Exists(AssetCache.SafePath(template, file))) throw new GameException("SDK_JS_TEMPLATE_INPUT");
        string title = d.Id switch { "js-three-v1" => "JsThreeGame", "js-three-parts-v1" => "JsPartsGame", "js-ecs-fast-v1" => "JsEcsFastGame", _ => "JsEcsGame" };
        foreach (string source in sources)
            File.WriteAllText(AssetCache.SafePath(output, source[..^9]), File.ReadAllText(AssetCache.SafePath(template, source))
                .Replace("Samples.JsEcs", "Generated." + name, StringComparison.Ordinal)
                .Replace("\"" + title + "\"", "\"" + name + "\"", StringComparison.Ordinal), new UTF8Encoding(false));
        foreach (string content in Content)
        {
            string target = AssetCache.SafePath(output, content); Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, File.ReadAllText(AssetCache.SafePath(template, content))
                .Replace("<title>" + title + "</title>", "<title>" + System.Net.WebUtility.HtmlEncode(name) + "</title>", StringComparison.Ordinal), new UTF8Encoding(false));
        }
        var project = XDocument.Parse(File.ReadAllText(AssetCache.SafePath(template, "JsGame.csproj.template")));
        binary.WriteProject(output, name, project);
        File.Copy(AssetCache.SafePath(template, "README.md"), Path.Combine(output, "README.md"), false);
        var files = binary.GameFiles(output).Order(StringComparer.Ordinal)
            .Select(p => new GeneratedFile(Path.GetRelativePath(output, p).Replace('\\', '/'), GameFormat.Hash(File.ReadAllBytes(p)), new FileInfo(p).Length)).ToArray();
        string scope = d.Id == "js-ecs-fast-v1"
            ? "A three.js page (src/index.html + module script, three.js unmodified) on the engine's WebGL2 backend in a window that follows its client size; the C# ECS fast path (FastWorld, float32 with the same bits on any thread count, several threads) drawn by the page as one InstancedMesh (docs/ecs-fast.md). Development reload of src, capture, self-test and stats (tick time, allocation). Browser surface limits: docs/js-backend.md."
            : "A three.js page (src/index.html + module script, three.js unmodified) on the engine's WebGL2 backend in a window that follows its client size; js-ecs adds an authoritative C# EcsWorld drawn by the page. Development reload of src, capture, self-test and stats. Browser surface limits: docs/js-backend.md.";
        GameEvidence.Write(Path.Combine(output, "game-sdk-manifest.json"), new TemplateManifest(d.SchemaVersion, name, d.Id, GameFormat.Hash(bytes), "", [],
            "Engine.Js.Game.JsGame.Run", d.Serializer, d.SaveMigration, [], files, scope, binary.Describe(output)), SdkJson.Default.TemplateManifest);
    }
}
