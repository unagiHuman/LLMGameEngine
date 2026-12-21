using Engine.Rendering;
using THREE = Engine.Three.THREE;

namespace Engine.Three.Addons;

public sealed class GTAOPassParameters
{
    public THREE.Texture? depthTexture { get; init; }
    public THREE.Texture? normalTexture { get; init; }
}

public sealed class GTAOParameters
{
    public double? radius { get; init; }
    public double? distanceExponent { get; init; }
    public double? thickness { get; init; }
    public double? scale { get; init; }
    public int? samples { get; init; }
    public double? distanceFallOff { get; init; }
    public bool? screenSpaceRadius { get; init; }
}

public sealed class PoissonDenoiseParameters
{
    public double? lumaPhi { get; init; }
    public double? depthPhi { get; init; }
    public double? normalPhi { get; init; }
    public double? radius { get; init; }
    public double? radiusExponent { get; init; }
    public double? rings { get; init; }
    public int? samples { get; init; }
}

public sealed class GTAOPass : Pass, IScreenEffect
{
    public static class OUTPUT
    {
        public const int Off = -1, Default = 0, Diffuse = 1, Depth = 2, Normal = 3, AO = 4, Denoise = 5;
    }

    public GTAOPass(THREE.Scene scene, THREE.PerspectiveCamera camera, double width = 512, double height = 512,
        GTAOPassParameters? parameters = null, GTAOParameters? aoParameters = null, PoissonDenoiseParameters? pdParameters = null)
    {
        this.scene = scene ?? throw new ArgumentNullException(nameof(scene));
        this.camera = camera ?? throw new ArgumentNullException(nameof(camera));
        if (parameters?.depthTexture is not null || parameters?.normalTexture is not null)
            throw new RenderContractException("THREE_GTAO_GBUFFER", "Omit depthTexture and normalTexture to use the RenderPass scene and camera.");
        setSize(width, height);
        if (aoParameters is not null) updateGtaoMaterial(aoParameters);
        if (pdParameters is not null) updatePdMaterial(pdParameters);
    }

    public THREE.Scene scene { get; }
    public THREE.PerspectiveCamera camera { get; }
    public double width => state.Width;
    public double height => state.Height;
    public int output { get; set; }
    public double blendIntensity { get; set; } = 1;
    public void setSize(double width, double height) => state.Resize(width, height);
    private readonly ScreenEffectState state = new();
    ScreenEffectState IScreenEffect.State => state;

    private double radius = .25, exponent = 1, thickness = 1, scale = 1, falloff = 1;
    private bool screenSpace;
    internal int Samples { get; private set; } = 16;
    private double luma = 10, depth = 2, normal = 3, filterRadius = 8;
    public int pdSamples { get; private set; } = 16;
    public double pdRings { get; private set; } = 2;
    public double pdRadiusExponent { get; private set; } = 2;
    // The initial r174 disk uses exponent 1. Regenerating its vectors uses pdRadiusExponent.
    internal double DiskExponent { get; private set; } = 1;

    public void updateGtaoMaterial(GTAOParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        if (parameters.samples is int count && count != Samples)
        {
            CheckSamples(count, "updateGtaoMaterial");
            Samples = count;
        }
        radius = parameters.radius ?? radius;
        exponent = parameters.distanceExponent ?? exponent;
        thickness = parameters.thickness ?? thickness;
        scale = parameters.scale ?? scale;
        falloff = parameters.distanceFallOff ?? falloff;
        screenSpace = parameters.screenSpaceRadius ?? screenSpace;
    }

    public void updatePdMaterial(PoissonDenoiseParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        int count = parameters.samples ?? pdSamples;
        double rings = parameters.rings ?? pdRings, power = parameters.radiusExponent ?? pdRadiusExponent;
        if (count != pdSamples || rings != pdRings || power != pdRadiusExponent)
        {
            if (count != pdSamples) CheckSamples(count, "updatePdMaterial");
            pdSamples = count;
            pdRings = rings;
            DiskExponent = pdRadiusExponent = power;
        }
        filterRadius = parameters.radius ?? filterRadius;
        luma = parameters.lumaPhi ?? luma;
        depth = parameters.depthPhi ?? depth;
        normal = parameters.normalPhi ?? normal;
    }

    private void CheckSamples(int count, string method)
    {
        if (count < 1 || state.Frozen)
            throw new RenderContractException("THREE_GTAO_SAMPLES", $"Set positive {method} samples in ThreeScene.Create() before Cook. Register another GTAOPass and switch enabled for another sample count.");
    }

    void IScreenEffect.Submit(bool selected, Action<string?, string, THREE.ThreeUniformValue> set)
    {
        state.Camera(camera, state.Trace, set);
        state.Camera(camera, state.Filter, set);
        state.Camera(camera, state.Id, set);
        state.Background(scene, ScreenEffectState.Vector(.184475, .184475, 1, 1), set);
        set(state.Trace, "aoShape", ScreenEffectState.Vector(radius, exponent, thickness, scale));
        set(state.Trace, "aoSampling", ScreenEffectState.Vector(falloff, screenSpace ? 1 : 0, selected ? 1 : 0));
        set(state.Filter, "pdPhi", ScreenEffectState.Vector(luma, depth, normal, filterRadius));
        set(state.Filter, "pdDisk", ScreenEffectState.Vector(pdRings, DiskExponent, selected ? 1 : 0));
        set(state.Id, "aoOutput", ScreenEffectState.Vector(selected ? output : OUTPUT.Diffuse, blendIntensity));
    }
}
