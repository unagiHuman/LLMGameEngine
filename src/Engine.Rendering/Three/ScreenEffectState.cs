using Engine.Rendering;
using THREE = Engine.Three.THREE;

namespace Engine.Three.Addons;

internal interface IScreenEffect
{
    THREE.Scene scene { get; }
    THREE.PerspectiveCamera camera { get; }
    ScreenEffectState State { get; }
    void Submit(bool selected, Action<string?, string, THREE.ThreeUniformValue> set);
}

internal sealed class ScreenEffectState
{
    // Older packages have the same pass IDs but require buffer reads.
    internal const string Reflection = "threeReflectionRgba8";
    internal const string Visibility = "threeVisibilityHalf";
    internal const string SsrBlend = "threeReflectionOver";
    internal const string AoBlend = "threeVisibilityMultiply";
    internal const string Bounce = "threeBounceOver";

    internal string Id = "", Trace = "", Filter = "", Blur = "", History = "";
    internal int Width, Height;
    internal bool Frozen;
    internal readonly THREE.WebGLRenderTarget Target = new(1, 1, new()
    {
        type = THREE.HalfFloatType, minFilter = THREE.NearestFilter, magFilter = THREE.NearestFilter,
        depthTexture = new THREE.DepthTexture(1, 1)
    });
    internal readonly THREE.MeshNormalMaterial Normal = new();
    private (int, int) viewport;

    internal void Resize(double width, double height)
    {
        if (!(width >= 1 && width <= int.MaxValue && height >= 1 && height <= int.MaxValue))
            throw new RenderContractException("THREE_COMPOSER_SIZE", "Use positive finite screen pass dimensions.");
        (Width, Height) = ((int)width, (int)height);
        Target.setSize(Width, Height);
    }

    internal void Prepare(string id, (int, int) size)
    {
        Id = id;
        Trace = id + "-trace";
        Filter = id + "-filter";
        Blur = id + "-blur";
        History = id + "-bounce";
        Frozen = true;
        Follow(size);
    }

    internal void Follow((int, int) size)
    {
        if (viewport == size) return;
        viewport = size;
        Resize(size.Item1, size.Item2);
    }

    internal static THREE.ThreeUniformValue Vector(double x, double y, double z = 0, double w = 0) =>
        new(ShaderValueType.Float4, new((float)x, (float)y, (float)z, (float)w));

    internal void Background(THREE.Scene scene, THREE.ThreeUniformValue fallback, Action<string?, string, THREE.ThreeUniformValue> set)
    {
        set(Id, "normalClear", scene.background is THREE.Color color
            ? new THREE.ThreeUniformValue(ShaderValueType.Float4, new(color.value, 1)) : fallback);
    }

    internal void Camera(THREE.PerspectiveCamera camera, string stage, Action<string?, string, THREE.ThreeUniformValue> set)
    {
        var p = camera.projectionMatrix.value;
        set(stage, "clipInfo", Vector(camera.near, camera.far, Width, Height));
        if (stage != Id) set(stage, "lens", Vector(p.M11, p.M22, p.M31, p.M32));
    }
}

public sealed partial class EffectComposer
{
    // Published selections are immutable draw-plan keys. Only allocate a new key on a change.
    private bool[]? lastSelection, scratch;

    internal (int, int) EffectSize((int, int) viewport) => Target is { } target ? (target.width, target.height) : viewport;

    private void FollowEffectSizes((int, int) size)
    {
        size = EffectSize(size);
        foreach (var pass in registered)
            if (pass is IScreenEffect effect) effect.State.Follow(size);
    }

    private bool[] SelectionBuffer()
    {
        if (scratch is null || scratch.Length != registered.Count) scratch = new bool[registered.Count];
        else Array.Clear(scratch);
        return scratch;
    }

    private bool[] PublishSelection(bool[] selected)
    {
        if (lastSelection is null || !selected.AsSpan().SequenceEqual(lastSelection)) lastSelection = (bool[])selected.Clone();
        return lastSelection;
    }

    internal int EffectCount { get; private set; }

    internal void PrepareEffects((int, int) viewport)
    {
        if (EffectCount == 0) return;
        var first = registered[0];
        var scene = first is RenderPass draw ? draw.scene : ((IScreenEffect)first).scene;
        var camera = first is RenderPass render ? render.camera : ((IScreenEffect)first).camera;
        for (int i = 0; i < registered.Count; i++)
        {
            if (registered[i] is not IScreenEffect effect) continue;
            if (effect.scene != scene || effect.camera != camera)
                throw new RenderContractException("THREE_COMPOSER_CAMERA", "Use the same scene and camera for RenderPass, GTAOPass and SSRPass.");
            effect.State.Prepare(PassId(i), EffectSize(viewport));
            if (effect is SSRPass ssr && ssr.renderer != renderer)
                throw new RenderContractException("THREE_COMPOSER_OWNER", "Use the EffectComposer renderer for SSRPass.");
        }
    }
}
