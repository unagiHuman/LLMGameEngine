#if SHADER_DEVELOPMENT_WORKER
using Engine.Rendering;
using Microsoft.CodeAnalysis.CSharp;
using THREE = Engine.Three.THREE;

namespace Engine.Rendering.Live;

internal interface IDevelopmentThreeModule
{
    THREE.WebGLRenderer SharedRenderer { set; }
}

/// <summary>One combined edit, passed in order from the post worker to the material
/// worker and finally to the private rules instance. Never stored on a Cook product.</summary>
public sealed class DevelopmentThreeDeclaration(
    Func<(Type Scene, IReadOnlyDictionary<string, string> Sources)?> privateRules)
{
    private const string Post = "public sealed class PostModule : Engine.Rendering.Live.ThreePostModule<ThreeScene> { public PostModule(string identity) { } }";
    private const string Material = "public sealed class MaterialModule : Engine.Rendering.Live.ThreeMaterialModule<ThreeScene> { public MaterialModule(string identity) { } }";
    internal static bool StandardAdapters(string material, string post) =>
        File.ReadAllText(material).Trim() == Material && File.ReadAllText(post).Trim() == Post;
    private THREE.WebGLRenderer? renderer;
    private RenderBudgetPolicy? budget;
    private Type? scene;
    private IReadOnlyDictionary<string, string>? sources;
    public bool SharedMaterial { get; private set; }
    public bool SharedSetup { get; private set; }
    // The material worker may compile its module while the post worker still prepares.
    // It binds only after the post worker has finished with this declaration.
    private readonly TaskCompletionSource postFinished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal void PostFinished() => postFinished.TrySetResult();
    internal void WaitForPost(CancellationToken cancellation)
    {
        // A post request that never runs leaves the renderer unbound; Bind then declines to share.
        if (!postFinished.Task.Wait(TimeSpan.FromMinutes(5), cancellation))
            throw new TimeoutException("SHADER_DEV_POST_PENDING: the post module did not finish preparing the shared Three declaration.");
    }

    internal bool Bind(IShaderDevelopmentModule module, CSharpCompilation compilation, string file, bool post)
    {
        if (module is not IDevelopmentThreeModule target) return false;
        // A custom module can add declarations, change a constructor or change the
        // meaning of a shared source via global usings. Only share the stock adapters.
        var trees = compilation.SyntaxTrees;
        if (trees.Single(t => t.FilePath == file).GetText().ToString().Trim() != (post ? Post : Material))
            return false;
        if (post)
        {
            // Avoid running static initializers on the rules type for a custom
            // material adapter. Its own compilation is checked again below.
            string material = Path.Combine(Path.GetDirectoryName(file)!, "MaterialModule.cs.txt");
            if (!File.Exists(material) || File.ReadAllText(material).Trim() != Material) return false;
            if (privateRules() is not { } rules || !typeof(THREE.IScene).IsAssignableFrom(rules.Scene)) return false;
            scene = rules.Scene;
            sources = rules.Sources;
        }
        if (scene is null || sources is null || (!post && renderer is null)) return false;
        int count = 0;
        foreach (var tree in trees)
        {
            if (tree.FilePath == file || tree.FilePath == "<implicit-usings>") continue;
            string name = "AuthorShaders/" + Path.GetRelativePath(Path.GetDirectoryName(file)!, tree.FilePath).Replace('\\', '/');
            if (!sources.TryGetValue(name, out string? text) || text != tree.GetText().ToString()) return false;
            count++;
        }
        if (count == 0 || count != sources.Keys.Count(k => k.StartsWith("AuthorShaders/", StringComparison.OrdinalIgnoreCase)))
            return false;
        if (post)
        {
            // The callbacks must belong to the new logic assembly, never to either
            // short-lived shader compiler assembly or the currently running game.
            budget = THREE.CurrentDataBudget;
            var create = typeof(THREE.WebGLRenderer).GetMethod(nameof(THREE.WebGLRenderer.CreateScene), Type.EmptyTypes)!
                .MakeGenericMethod(scene).CreateDelegate<Func<THREE.WebGLRenderer>>();
            renderer = create();
        }
        else SharedMaterial = true;
        target.SharedRenderer = renderer!;
        return true;
    }

    internal void RequireAssetReplay() => renderer = null;

    public IDisposable? BeginSetup()
    {
        if (!SharedMaterial || renderer is null) return null;
        var next = renderer;
        renderer = null;
        return THREE.WebGLRenderer.BeginDevelopmentSetup(scene!, budget, next, () => SharedSetup = true);
    }
}
#endif
