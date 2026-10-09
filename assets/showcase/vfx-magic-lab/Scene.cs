using System;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxMagic;

/// <summary>One finite authored shot: ballistic core, stationary birth-path afterglow and a timed impact burst.</summary>
public sealed class MagicLabScene
{
    public const float ShotStart = .45f, ShotDuration = 1.6f, ImpactTime = 2.05f, FinishedTime = 2.85f;
    public static readonly Vector3 Start = new(-1.1f, .65f, .1f);
    public static readonly Vector3 Control = new(0, 1.7f, -.3f);
    public static readonly Vector3 End = new(1.1f, .8f, 0);
    public static readonly GpuParticleBirthPathOptions Path = new() { StartTime = ShotStart, EndTime = ImpactTime,
        StartOffset = Start, ControlOffset = Control, EndOffset = End };
    private readonly string identity;
    private readonly RenderSceneBuilder scene;
    private readonly RenderShaderDefinition opaque;
    private readonly ForwardMaterial[] solids;
    public GpuParticleEffectOptions Options { get; }
    public GpuParticleEffectController Controller { get; }
    public GpuParticleEffectComposition? Particles { get; private set; }
    public RenderShaderDefinition Material { get; private set; }
    public RenderForwardOutputs? View { get; private set; }
    public TemporalSurfaceHistoryComposition? Temporal { get; private set; }
    public MultiScaleBloomComposition? Bloom { get; private set; }

    public MagicLabScene(string identity, bool scheduleShot = true, bool bloom = true)
    {
        this.identity = identity; BloomEnabled = bloom;
        Options = CreateOptions(); Controller = new(Options, running: false);
        if (scheduleShot)
        {
            Controller.Burst("core", ShotStart, 101, 1);
            Controller.Start("trail", ShotStart);
            Controller.Stop("trail", ImpactTime);
            Controller.Burst("impact", ImpactTime, 201, 24);
            Controller.Seek(0);
        }
        var intent = new ColorPipelineBuilder();
        Material = GpuParticleEffectAuthoring.Material(Options,
            intent.StorageBuffer("magic-centers", Options.StateExtent), intent.StorageBuffer("magic-sorted-slots", Options.StateExtent),
            intent.StorageBuffer("magic-previous-shape", Options.StateExtent), intent.StorageBuffer("magic-correspondence", Options.StateExtent));
        opaque = MagicAppearance.Opaque();
        ForwardMaterial Solid(string id, Vector4 color, float roughness)
            => new(id, color, 0, roughness, [255, 255, 255, 255], identity, "MagicLabScene")
            { ProgramBinding = MagicAppearance.Binding(opaque, 0) };
        solids = [Solid("magic-floor", new(.16f, .19f, .24f, 1), .82f),
            Solid("magic-wall", new(.080f, .105f, .16f, 1), .9f),
            Solid("magic-target", new(.20f, .23f, .28f, 1), .5f),
            Solid("magic-box", new(.13f, .17f, .24f, 1), .75f)];
        scene = new RenderSceneBuilder()
            .AddMesh(GpuParticleEffectAuthoring.CreateMesh("magic-particles", Options))
            .AddMesh(ForwardGeometry.Ground("magic-ground")).AddMesh(ForwardGeometry.Cube("magic-cube"))
            .AddMaterial(new ForwardMaterial("magic-effect", new(0, 0, 0, 1), 0, 1, [0, 0, 0, 255], identity, "MagicLabScene")
            { Blend = ForwardMaterialBlend.Premultiplied, ProgramBinding = Material.MaterialBinding("magicSurface") });
        foreach (var material in solids) scene.AddMaterial(material);
        scene.AddInstance("magic-particles", "magic-particles", "magic-effect", Matrix4x4.Identity, 8, false)
            .AddInstance("magic-floor", "magic-ground", "magic-floor", Matrix4x4.Identity, 1, false)
            .AddInstance("magic-wall", "magic-cube", "magic-wall", Matrix4x4.CreateScale(3, 1.5f, .04f) * Matrix4x4.CreateTranslation(0, 1.5f, -.9f), 2, false)
            .AddInstance("magic-target", "magic-cube", "magic-target", Matrix4x4.CreateScale(.16f, .16f, .035f) * Matrix4x4.CreateTranslation(End.X, End.Y, -.10f), 3, false)
            .AddInstance("magic-stand", "magic-cube", "magic-target", Matrix4x4.CreateScale(.055f, .32f, .055f) * Matrix4x4.CreateTranslation(End.X, .32f, -.12f), 4, false)
            .AddInstance("magic-box", "magic-cube", "magic-box", Matrix4x4.CreateScale(.15f, .23f, .14f) * Matrix4x4.CreateTranslation(-.35f, .23f, .48f), 5, false)
            .AddInstance("magic-source", "magic-cube", "magic-target", Matrix4x4.CreateScale(.08f, .29f, .08f) * Matrix4x4.CreateTranslation(Start.X, .29f, .1f), 6, false)
            .AddCamera("view", ForwardCamera.Game);
    }
    public bool BloomEnabled { get; }

    public static GpuParticleEffectOptions CreateOptions()
    {
        var core = new GpuBillboardParticleOptions {
            InterpolatedAppearance = true, TemporalAppearance = true, AtlasColumns = 1, AtlasRows = 1,
            FadeInFraction = .015f, FadeOutFraction = .025f,
            Emitter = new() { Capacity = 16, Seed = 17, Rate = 0, LifetimeSeconds = ShotDuration, Radius = .095f, PackStateHistory = true,
                Origin = Start, OriginMinimum = Start, OriginMaximum = Start,
                Velocity = 2 * (Control - Start) / ShotDuration, VelocitySpread = Vector3.Zero,
                Gravity = 2 * (End - 2 * Control + Start) / (ShotDuration * ShotDuration) },
            Shape = new() { Aspect = Vector2.One, SizeOverLife = new(new(0, 1), new(.15f, 1.3f), new(.8f, 1.05f), new(1, .8f)),
                AngularVelocityRadians = 2.2f } };
        var trail = new GpuBillboardParticleOptions {
            InterpolatedAppearance = true, TemporalAppearance = true, AtlasColumns = 1, AtlasRows = 1,
            FadeInFraction = .015f, FadeOutFraction = .4f,
            Emitter = new() { Capacity = 64, Seed = 83, Rate = 60, LifetimeSeconds = .65f, Radius = .085f, PackStateHistory = true,
                Origin = Vector3.Zero, OriginMinimum = Vector3.Zero, OriginMaximum = Vector3.Zero,
                SpawnExtent = new(.005f, .005f, .005f), Velocity = Vector3.Zero, VelocitySpread = Vector3.Zero, Gravity = Vector3.Zero,
                BirthPath = Path },
            Shape = new() { Aspect = new(.8f, 1.05f), SizeOverLife = new(new(0, .7f), new(.12f, .95f), new(.6f, .72f), new(1, .05f)),
                RotationSpreadRadians = MathF.Tau, AngularVelocitySpreadRadians = 1.5f } };
        var impact = new GpuBillboardParticleOptions {
            InterpolatedAppearance = true, TemporalAppearance = true, AtlasColumns = 1, AtlasRows = 1,
            FadeInFraction = .015f, FadeOutFraction = .35f,
            Emitter = new() { Capacity = 32, Seed = 231, Rate = 0, LifetimeSeconds = .8f, Radius = .050f, PackStateHistory = true,
                Origin = End, OriginMinimum = End, OriginMaximum = End, SpawnExtent = new(.015f),
                Velocity = new(0, .07f, 0), VelocitySpread = new(.8f, .65f, .8f), Gravity = new(0, -.30f, 0) },
            Shape = new() { Aspect = new(.45f, 1.65f), SizeOverLife = new(new(0, .6f), new(.1f, 1.2f), new(.65f, .65f), new(1, .05f)),
                RotationSpreadRadians = MathF.Tau, AngularVelocitySpreadRadians = .6f } };
        var coreAppearance = new GpuBillboardAppearanceOptions {
            ColorOverLife = new(new(0, new(.7f, .88f, 1)), new(.2f, new(.85f, .94f, 1)), new(.8f, new(.45f, .7f, 1)), new(1, new(.4f, .6f, 1))),
            OpacityOverLife = new(new(0, 1), new(.1f, 1), new(.9f, 1), new(1, .8f)),
            RadianceOverLife = new(new(0, .8f), new(.12f, 1), new(.9f, .9f), new(1, .65f)),
            Opacity = .95f, RadianceScale = 16, SoftDistanceMetres = .02f };
        var trailAppearance = new GpuBillboardAppearanceOptions {
            ColorOverLife = new(new(0, new(.25f, .52f, 1)), new(.16f, new(.24f, .25f, 1)), new(.6f, new(.50f, .09f, .8f)), new(1, new(.15f, .025f, .3f))),
            OpacityOverLife = new(new(0, .8f), new(.15f, .65f), new(.6f, .40f), new(1, 0)),
            RadianceOverLife = new(new(0, 1), new(.16f, .85f), new(.6f, .4f), new(1, 0)),
            Opacity = .60f, RadianceScale = 10, SoftDistanceMetres = .025f };
        var impactAppearance = new GpuBillboardAppearanceOptions {
            ColorOverLife = new(new(0, new(.75f, .94f, 1)), new(.16f, new(.22f, .65f, 1)), new(.6f, new(.4f, .17f, 1)), new(1, new(.13f, .03f, .4f))),
            OpacityOverLife = new(new(0, 1), new(.12f, .95f), new(.6f, .55f), new(1, 0)),
            RadianceOverLife = new(new(0, 1), new(.12f, 1), new(.6f, .5f), new(1, 0)),
            Opacity = .9f, RadianceScale = 16, SoftDistanceMetres = .02f };
        return new([new("core", core, coreAppearance, MagicAppearance.Core()),
            new("trail", trail, trailAppearance, MagicAppearance.Afterglow()), new("impact", impact, impactAppearance, MagicAppearance.Spark())], 128);
    }
    public GpuParticleEffectFrame Input(float time) { Controller.Seek(time); return Controller.Frame(); }
    /// <summary>Single authored emitter/light position; particle birth and vertex evaluation stay on the GPU.</summary>
    public static Vector3 ShotPosition(float time) => Path.Evaluate(time);
    public RenderSceneFrame Frame(float elapsed, int width = 1920, int height = 1080, ForwardCamera? cameraOverride = null)
        => FrameAt(elapsed, elapsed, width, height, cameraOverride);
    public RenderSceneFrame FrameAt(float particleTime, float cameraTime, int width = 1920, int height = 1080, ForwardCamera? cameraOverride = null)
    {
        if (!float.IsFinite(particleTime) || particleTime is < 0 or > 86400 || !float.IsFinite(cameraTime) || cameraTime is < 0 or > 86400 || width <= 0 || height <= 0)
            throw new RenderContractException("MAGIC_FRAME");
        Input(particleTime);
        foreach (var material in solids) scene.SetMaterial(material.Id, material with { ProgramBinding = MagicAppearance.Binding(opaque, particleTime) });
        float phase = Math.Clamp((cameraTime - .25f) / 2.95f, 0, 1), yaw = (-10 + 25 * phase) * MathF.PI / 180;
        var target = new Vector3(0, .9f, -.02f);
        var eye = new Vector3(target.X + MathF.Sin(yaw) * 3.8f, 1.60f, target.Z + MathF.Cos(yaw) * 3.8f);
        var camera = ForwardCamera.Create(eye, target, new(-3, 6, 4), Vector3.Zero);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)width / height, .1f, 30); projection.M22 = -projection.M22;
        scene.SetCamera("view", cameraOverride ?? (camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection, Ambient = .025f, Exposure = .9f }));
        const string state = "{}"; string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state)));
        return scene.BuildFrame(new("vfx-magic-lab", identity, state, hash, identity, (int)(particleTime * 60), 1, 1), "view", shadowEnabled: false, instanced: true);
    }
    public RenderColor Compose(RenderAuthoringComposer c)
    {
        c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
        Particles = GpuParticleEffectAuthoring.Build(c, "magic", "magic-particles", Options, Controller.Frame());
        Material = GpuParticleEffectAuthoring.Material(Particles); c.Material("magicSurface", Material); c.Material("magicLit", opaque);
        View = c.Forward("scene", "world", "view");
        Temporal = TransparentTemporalHistoryAuthoring.BuildFromImage(c, View, View.Color, "magic-view", new() {
            HistoryWeight = .18f, AppearanceScope = RenderHistoryAppearanceScope.TransparentLayer });
        RenderColor color = Temporal.Color;
        if (BloomEnabled) { Bloom = MultiScaleBloomAuthoring.Build(c, "magic-bloom", color, new() {
            Threshold = .65f, Intensity = .95f, NarrowRadiusPixels = 6, WideRadiusPixels = 32, WideFraction = .65f,
            DownsampleLevel = 3, MaximumPrefilterLevel = 1 }); color = Bloom.Color; }
        return color;
    }
}
