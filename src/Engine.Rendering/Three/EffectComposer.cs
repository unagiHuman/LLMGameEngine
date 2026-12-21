using Engine.Rendering;
using THREE = Engine.Three.THREE;

namespace Engine.Three.Addons;

/// <summary>A Cook-time Forward color chain. Register its possible passes in ThreeScene.Create().</summary>
public sealed partial class EffectComposer
{
    private readonly THREE.WebGLRenderer renderer;
    private readonly List<Pass> active = [];
    private readonly List<Pass> registered = [];
    private readonly IReadOnlyList<Pass> passView;
    private double width;
    private double height;
    private double pixelRatio;
    private THREE.PostTargetExtent? targetExtent;

    public EffectComposer(THREE.WebGLRenderer renderer, THREE.WebGLRenderTarget? renderTarget = null)
    {
        this.renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
        Target = renderTarget;
        renderer.RegisterComposer(this);
        pixelRatio = renderer.getPixelRatio();
        passView = active.AsReadOnly();
    }

    public IReadOnlyList<Pass> passes => passView;
    public bool renderToScreen { get; set; } = true;
    internal THREE.WebGLRenderTarget? Target { get; }
    internal THREE.PostTargetExtent? TargetExtent => targetExtent;

    public void addPass(Pass pass) => insertPass(pass, active.Count);

    public void insertPass(Pass pass, int index)
    {
        ArgumentNullException.ThrowIfNull(pass);
        if ((uint)index > (uint)active.Count || active.Contains(pass))
            throw new RenderContractException("THREE_COMPOSER_ORDER", "Insert a pass once at an index in [0, passes.Count].");
        renderer.CheckComposerPass(this, pass, registered.Contains(pass));
        if (pass.Owner is not null && pass.Owner != this)
            throw new RenderContractException("THREE_COMPOSER_OWNER", "A pass belongs to one EffectComposer.");
        pass.Owner = this;
        if (!registered.Contains(pass))
        {
            if (pass is IScreenEffect) EffectCount++;
            int slot = index == active.Count ? registered.Count : registered.IndexOf(active[index]);
            registered.Insert(slot, pass);
        }
        active.Insert(index, pass);
    }

    public void removePass(Pass pass) => active.Remove(pass);

    public void setSize(double width, double height)
    {
        ValidateSize(width, height, pixelRatio);
        Target?.setSize(width * pixelRatio, height * pixelRatio);
        (this.width, this.height) = (width, height);
    }

    public void setPixelRatio(double pixelRatio)
    {
        if (!double.IsFinite(pixelRatio) || pixelRatio <= 0)
            throw new RenderContractException("THREE_COMPOSER_SIZE", "EffectComposer pixelRatio must be positive and finite.");
        if (width != 0) ValidateSize(width, height, pixelRatio);
        if (width != 0) Target?.setSize(width * pixelRatio, height * pixelRatio);
        this.pixelRatio = pixelRatio;
    }

    public void render(double? deltaTime = null)
    {
        if (deltaTime is double seconds && (!double.IsFinite(seconds) || seconds < 0))
            throw new RenderContractException("THREE_COMPOSER_TIME", "EffectComposer render deltaTime must be finite and nonnegative.");
        renderer.RecordComposer(this);
    }

    internal IReadOnlyList<Pass> Registered => registered;
    internal Pass At(int index) => registered[index];
    internal static string PassId(int index) => FormattableString.Invariant($"three-composer-{index}");

    internal bool[] Select((int innerWidth, int innerHeight) viewport, bool running)
    {
        if (!renderToScreen)
            throw new RenderContractException("THREE_COMPOSER_SCREEN", "The Windows host requires EffectComposer.renderToScreen = true.");
        if (running && Target is null && width != 0 && (Math.Floor(width * pixelRatio) != viewport.innerWidth ||
            Math.Floor(height * pixelRatio) != viewport.innerHeight))
            throw new RenderContractException("THREE_COMPOSER_SIZE",
                $"EffectComposer width and height times pixelRatio must match the host viewport ({viewport.innerWidth}×{viewport.innerHeight}).");
        if (running && Target is null && width == 0 && pixelRatio != 1)
            throw new RenderContractException("THREE_COMPOSER_SIZE", "Set the logical size when EffectComposer pixelRatio differs from 1.");

        if (SamplingPass is null && (active.Count == 0 || active[0] is not (RenderPass { enabled: true } or SSRPass { enabled: true })))
            throw new RenderContractException("THREE_COMPOSER_ORDER", "Start EffectComposer with an enabled RenderPass or SSRPass.");
        var selected = SelectionBuffer();
        if (EffectCount != 0) FollowEffectSizes(viewport);
        int previous = -1;
        Pass? last = null;
        foreach (var pass in active)
        {
            int index = registered.IndexOf(pass);
            if (index <= previous)
                throw new RenderContractException("THREE_COMPOSER_ORDER", "Keep registered passes in their Create() order.");
            previous = index;
            if (!pass.enabled) continue;
            selected[index] = true;
            last = pass;
        }
        foreach (var pass in registered) pass.renderToScreen = ReferenceEquals(pass, last);
        if (Target is { } target)
        {
            for (int index = 0; index < registered.Count; index++)
                if (registered[index] is ShaderPass && !selected[index])
                    throw new RenderContractException("THREE_COMPOSER_TARGET_CHAIN", "Keep all ShaderPass stages enabled with an explicit render target.");
            targetExtent?.Check(THREE.TargetLayout.Capture(target), viewport);
        }
        return PublishSelection(selected);
    }

    internal void FreezeTarget((int innerWidth, int innerHeight) viewport)
    {
        if (Target is not { } target) return;
        target.texture.CheckSampler("EffectComposer renderTarget");
        if (target.format != THREE.RGBAFormat || target.texture.generateMipmaps)
            throw new RenderContractException("THREE_COMPOSER_TARGET", "Use an RGBA color target without mipmaps.");
        // depthTexture holds the RenderPass scene depth (0..1, nonlinear, as in WebGL). ShaderPass stages may sample it.
        if (target.depthTexture is { compareFunction: not null })
            throw new RenderContractException("THREE_COMPOSER_TARGET", "Use a DepthTexture without compareFunction on the EffectComposer target.");
        int firstShader = registered.FindIndex(pass => pass is ShaderPass or IScreenEffect);
        if (firstShader < 0)
            throw new RenderContractException("THREE_COMPOSER_TARGET_CHAIN", "An explicit render target requires a ShaderPass, GTAOPass or SSRPass.");
        // UnrealBloomPass filters the full-resolution scene color with its own pyramid; the ShaderPass stages then run at the target size.
        if (registered.SkipWhile(pass => pass is not ShaderPass).Any(pass => pass is UnrealBloomPass))
            throw new RenderContractException("THREE_COMPOSER_TARGET_CHAIN",
                "With an explicit render target, add UnrealBloomPass before the first ShaderPass. Bloom after a target-sized ShaderPass has no Cook path.");
        targetExtent = THREE.PostTargetExtent.Capture(THREE.TargetLayout.Capture(target), viewport);
    }

    internal void ValidateRegistration()
    {
        if (SamplingPass is { } sampling) { ValidateSamples(sampling); return; }
        if (registered.Count == 0 || registered[0] is not (RenderPass or SSRPass) ||
            registered.Skip(1).Any(pass => pass is RenderPass or SSAARenderPass) ||
            registered.SkipLast(1).Any(pass => pass is OutputPass))
            throw new RenderContractException("THREE_COMPOSER_ORDER", "Register RenderPass or SSRPass first and at most one OutputPass last.");
    }

    private static void ValidateSize(double width, double height, double ratio)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0 ||
            width * ratio is < 1 or > 16384 || height * ratio is < 1 or > 16384)
            throw new RenderContractException("THREE_COMPOSER_SIZE", "EffectComposer requires physical dimensions in [1, 16384].");
    }
}

public abstract class Pass
{
    internal EffectComposer? Owner { get; set; }
    public bool enabled { get; set; } = true;
    public bool renderToScreen { get; set; }
}

public sealed class RenderPass(THREE.Scene scene, THREE.PerspectiveCamera camera) : Pass
{
    public THREE.Scene scene { get; } = scene ?? throw new ArgumentNullException(nameof(scene));
    public THREE.PerspectiveCamera camera { get; } = camera ?? throw new ArgumentNullException(nameof(camera));
}

public sealed class OutputPass : Pass;

public sealed class ShaderPassParameters
{
    public THREE.Uniforms uniforms { get; init; } = new();
    public string? vertexShader { get; init; }
    public string? fragmentShader { get; init; }
}

public sealed class ShaderPass : Pass
{
    public ShaderPass(ShaderPassParameters shader, string textureID = "tDiffuse")
        : this(CreateMaterial(shader, textureID), textureID) { }

    public ShaderPass(THREE.ShaderMaterial shader, string textureID = "tDiffuse")
    {
        material = shader ?? throw new ArgumentNullException(nameof(shader));
        if (!ShaderTypes.Identifier(textureID))
            throw new RenderContractException("THREE_COMPOSER_SAMPLER", "ShaderPass textureID must be a GLSL identifier.");
        this.textureID = textureID;
    }

    public string textureID { get; }
    public THREE.ShaderMaterial material { get; }
    public THREE.Uniforms uniforms => material.uniforms;

    private static THREE.ShaderMaterial CreateMaterial(ShaderPassParameters shader, string textureID)
    {
        ArgumentNullException.ThrowIfNull(shader);
        var uniforms = new THREE.Uniforms();
        foreach (var (name, uniform) in shader.uniforms)
        {
            // Each ShaderPass owns the uniform entries of the object form. Texture references stay borrowed.
            object? value = uniform.value;
            uniforms.Add(name, new(name == textureID ? null : value switch
            {
                THREE.Vector2 vector => new THREE.Vector2(vector.x, vector.y),
                THREE.Vector3 vector => new THREE.Vector3(vector.x, vector.y, vector.z),
                THREE.Color color => color.clone(),
                THREE.Matrix4 matrix => matrix.clone(),
                _ => value
            }));
        }
        return new(new()
        {
            uniforms = uniforms, vertexShader = shader.vertexShader, fragmentShader = shader.fragmentShader
        });
    }
}

public sealed class UnrealBloomPass : Pass
{
    private double bloomStrength;
    private double bloomRadius;
    private double bloomThreshold;

    public UnrealBloomPass(THREE.Vector2? resolution = null, double strength = 1, double radius = 0, double threshold = 0)
    {
        this.resolution = resolution is null ? new(256, 256) : new(resolution.x, resolution.y);
        if (!double.IsFinite(this.resolution.x) || !double.IsFinite(this.resolution.y) ||
            this.resolution.x <= 0 || this.resolution.y <= 0)
            throw new RenderContractException("THREE_BLOOM_RESOLUTION", "UnrealBloomPass resolution must be positive and finite.");
        this.strength = strength;
        this.radius = radius;
        this.threshold = threshold;
    }

    public THREE.Vector2 resolution { get; }
    public double strength { get => bloomStrength; set => bloomStrength = Bounded(value, 16, nameof(strength)); }
    public double radius { get => bloomRadius; set => bloomRadius = Bounded(value, 1, nameof(radius)); }
    public double threshold { get => bloomThreshold; set => bloomThreshold = Bounded(value, 65504, nameof(threshold)); }

    // The addon's visible strength preserves the gain of the legacy alpha-based composite.
    internal float AdditiveIntensity => (float)(3 * strength);

    private static double Bounded(double value, double max, string name)
        => double.IsFinite(value) && value >= 0 && value <= max ? value :
            throw new RenderContractException("THREE_BLOOM_VALUE", $"UnrealBloomPass {name} must be finite in [0, {max}].");
}

public sealed class SMAAPass : Pass;
public sealed class BokehPass(THREE.Scene scene, THREE.PerspectiveCamera camera, BokehPassParameters? parameters = null) : Pass
{
    public THREE.Scene scene { get; } = scene;
    public THREE.PerspectiveCamera camera { get; } = camera;
    public BokehPassParameters parameters { get; } = parameters ?? new();
}

public sealed class BokehPassParameters
{
    public double focus { get; init; } = 1;
    public double aperture { get; init; } = .025;
    public double maxblur { get; init; } = .01;
}
