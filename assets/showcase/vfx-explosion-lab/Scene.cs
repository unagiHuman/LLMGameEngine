using System;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxExplosion;

/// <summary>Finite fireball, warm debris-like embers, rising broken smoke and a thin ground shockwave.</summary>
public sealed class ExplosionLabScene
{
    private readonly string identity;
    private readonly RenderSceneBuilder scene = new();
    private readonly RenderShaderDefinition opaque, ring;
    private readonly ForwardMaterial[] solids;
    public GpuParticleEffectOptions Options { get; }
    public GpuParticleEffectController Controller { get; }
    public GpuParticleEffectComposition? Particles { get; private set; }
    public RenderShaderDefinition Material { get; private set; }
    public RenderForwardOutputs? View { get; private set; }
    public TemporalSurfaceHistoryComposition? Temporal { get; private set; }
    public BoundedVolumeComposition? Volume { get; private set; }
    public MultiScaleBloomComposition? Bloom { get; private set; }
    public bool BloomEnabled { get; }

    public ExplosionLabScene(string identity, bool bloom = true)
    {
        this.identity = identity; BloomEnabled = bloom;
        Options = CreateOptions(); Controller = new(Options, running: false);
        Controller.Burst("embers", ExplosionVolume.StartSeconds, 301, 24);
        Controller.Burst("smoke", .74f, 302, 14); Controller.Start("smoke", .80f); Controller.Stop("smoke", 1.10f);
        Controller.Seek(0);
        var resources = new ColorPipelineBuilder();
        Material = GpuParticleEffectAuthoring.Material(Options, resources.StorageBuffer("explosion-centers", Options.StateExtent),
            resources.StorageBuffer("explosion-sorted-slots", Options.StateExtent), resources.StorageBuffer("explosion-previous-shape", Options.StateExtent),
            resources.StorageBuffer("explosion-correspondence", Options.StateExtent));
        opaque = ExplosionAppearance.Opaque(); ring = ExplosionAppearance.Ring();
        ForwardMaterial Solid(string id, Vector4 color, float metallic, float roughness) => new(id, color, metallic, roughness,
            [255, 255, 255, 255], identity, "ExplosionLabScene") { ProgramBinding = ExplosionAppearance.Binding(opaque, 0) };
        solids = [Solid("explosion-floor", new(.075f, .085f, .11f, 1), .10f, .70f),
            Solid("explosion-stage", new(.14f, .16f, .19f, 1), .20f, .54f),
            Solid("explosion-block", new(.22f, .25f, .29f, 1), .28f, .38f)];
        scene.AddMesh(GpuParticleEffectAuthoring.CreateMesh("explosion-particles", Options))
            .AddMesh(ForwardGeometry.Ground("explosion-ground")).AddMesh(ForwardGeometry.Cube("explosion-cube"))
            .AddMesh(Shockwave("explosion-ring", 0));
        foreach (var material in solids) scene.AddMaterial(material);
        scene.AddMaterial(new ForwardMaterial("explosion-effect", new(0, 0, 0, 1), 0, 1, [0, 0, 0, 255], identity, "ExplosionLabScene") {
            Blend = ForwardMaterialBlend.Premultiplied, ProgramBinding = Material.MaterialBinding("explosionSurface") })
            .AddMaterial(RingMaterial())
            .AddInstance("particles", "explosion-particles", "explosion-effect", Matrix4x4.Identity, 10, false)
            .AddInstance("shockwave", "explosion-ring", "explosion-ring", Matrix4x4.Identity, 11, false)
            .AddInstance("floor", "explosion-ground", "explosion-floor", Matrix4x4.Identity, 1, false)
            .AddInstance("stage", "explosion-cube", "explosion-stage", Matrix4x4.CreateScale(2.0f, .025f, 1.65f)
                * Matrix4x4.CreateTranslation(0, .025f, 0), 2, false)
            .AddInstance("left-block", "explosion-cube", "explosion-block", Matrix4x4.CreateScale(.25f, .35f, .26f)
                * Matrix4x4.CreateRotationY(.22f) * Matrix4x4.CreateTranslation(-1.6f, .40f, -.65f), 3, false)
            .AddInstance("right-block", "explosion-cube", "explosion-block", Matrix4x4.CreateScale(.28f, .53f, .24f)
                * Matrix4x4.CreateRotationY(-.35f) * Matrix4x4.CreateTranslation(1.55f, .58f, -.82f), 4, false)
            .AddCamera("view", Camera(0, 1920, 1080));
    }

    public static GpuParticleEffectOptions CreateOptions()
    {
        var smoke = new GpuBillboardParticleOptions {
            InterpolatedAppearance = true, TemporalAppearance = true, AtlasColumns = 4, AtlasRows = 1,
            FadeInFraction = .06f, FadeOutFraction = .24f,
            Emitter = new() { Capacity = 64, Seed = 421, Rate = 35, LifetimeSeconds = 2.85f, Radius = .28f, PackStateHistory = true,
                Origin = new(0, .46f, 0), OriginMinimum = new(-.01f, .44f, -.01f), OriginMaximum = new(.01f, .48f, .01f),
                SpawnExtent = new(.38f, .22f, .35f), Velocity = new(.07f, .52f, -.035f), VelocitySpread = new(.30f, .22f, .28f),
                Gravity = new(.014f, .045f, 0) },
            Shape = new() { Aspect = new(1.15f, 1.3f), SizeOverLife = new(new(0, .66f), new(.16f, 1.1f), new(.62f, 1.68f), new(1, 2.05f)),
                RotationSpreadRadians = 2.4f, AngularVelocitySpreadRadians = .26f, SwayAmplitude = new(.025f, .03f, .025f), SwayFrequencyHz = .8f,
                CurlFlow = new() { WindVelocity = new(.055f, 0, .015f), CurlAmplitude = new(.033f, .045f, .036f),
                    SpatialFrequencyPerMetre = 5.5f, FrequencyHz = .35f } } };
        var smokeAppearance = new GpuBillboardAppearanceOptions {
            ColorOverLife = new(new(0, new(.72f, .37f, .11f)), new(.16f, new(.43f, .37f, .31f)),
                new(.58f, new(.32f, .35f, .39f)), new(1, new(.23f, .26f, .31f))),
            OpacityOverLife = new(new(0, 0), new(.14f, .78f), new(.60f, .62f), new(1, 0)),
            RadianceOverLife = new(new(0, 1), new(.18f, .45f), new(.58f, .30f), new(1, .20f)),
            RadianceScale = 1.55f, Opacity = .64f, SoftDistanceMetres = .08f };
        var embers = new GpuBillboardParticleOptions {
            InterpolatedAppearance = true, TemporalAppearance = true, AtlasColumns = 1, AtlasRows = 1,
            FadeInFraction = .012f, FadeOutFraction = .32f,
            Emitter = new() { Capacity = 32, Seed = 193, Rate = 0, LifetimeSeconds = 1.65f, Radius = .018f, PackStateHistory = true,
                Origin = new(0, .23f, 0), OriginMinimum = new(-.01f, .22f, -.01f), OriginMaximum = new(.01f, .24f, .01f),
                SpawnExtent = new(.10f, .055f, .10f), Velocity = new(0, 1.80f, 0), VelocitySpread = new(1.65f, .63f, 1.65f),
                Gravity = new(0, -1.85f, 0) },
            Shape = new() { Aspect = new(.65f, 2.2f), SizeOverLife = new(new(0, 1), new(.12f, .85f), new(.64f, .52f), new(1, .10f)),
                RotationSpreadRadians = 2.8f, AngularVelocitySpreadRadians = 1.4f } };
        var emberAppearance = new GpuBillboardAppearanceOptions {
            ColorOverLife = new(new(0, new(1, .94f, .68f)), new(.14f, new(1, .63f, .13f)),
                new(.65f, new(1, .16f, .005f)), new(1, new(.18f, .005f, 0))),
            OpacityOverLife = new(new(0, 1), new(.15f, 1), new(.70f, .85f), new(1, 0)),
            RadianceOverLife = new(new(0, 1), new(.15f, .85f), new(.65f, .26f), new(1, 0)),
            RadianceScale = 22, Opacity = .95f, SoftDistanceMetres = .018f };
        return new([new("smoke", smoke, smokeAppearance, ExplosionAppearance.SmokeAtlas()),
            new("embers", embers, emberAppearance, ExplosionAppearance.EmberAtlas())], 128);
    }

    public GpuParticleEffectFrame Input(float elapsed) { _ = ExplosionVolume.Amount(elapsed); Controller.Seek(elapsed); return Controller.Frame(); }
    public float VolumeAmount(float elapsed) => ExplosionVolume.Amount(elapsed);
    public RenderSceneFrame Frame(float elapsed, int width = 1920, int height = 1080, ForwardCamera? cameraOverride = null)
        => FrameAt(elapsed, elapsed, width, height, cameraOverride);
    public RenderSceneFrame FrameAt(float effectTime, float cameraTime, int width = 1920, int height = 1080, ForwardCamera? cameraOverride = null)
    {
        if (!float.IsFinite(effectTime) || effectTime is < 0 or > 86400 || !float.IsFinite(cameraTime)
            || cameraTime is < 0 or > 86400 || width <= 0 || height <= 0) throw new RenderContractException("EXPLOSION_FRAME");
        _ = Input(effectTime);
        var edit = scene.TryEdit(scene.Revision, draft => {
            foreach (var material in solids) draft.SetMaterial(material.Id, material with { ProgramBinding = ExplosionAppearance.Binding(opaque, effectTime) });
            draft.SetGeometry("explosion-ring", Shockwave("explosion-ring", effectTime));
            draft.SetCamera("view", cameraOverride ?? Camera(cameraTime, width, height));
        });
        if (!edit.Applied) throw new RenderContractException("EXPLOSION_EDIT");
        const string canonical = "{}"; string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        return scene.BuildFrame(new("vfx-explosion-lab", identity, canonical, hash, identity, (int)(effectTime * 60), 1, 1),
            "view", shadowEnabled: false, instanced: true);
    }

    public RenderColor Compose(RenderAuthoringComposer c)
    {
        c.Resources.UseResourceProfile(RenderResourceProfile.Extended); c.Resources.StorageBudget(128 * 1024 * 1024);
        Particles = GpuParticleEffectAuthoring.Build(c, "explosion", "explosion-particles", Options, Controller.Frame());
        Material = GpuParticleEffectAuthoring.Material(Particles);
        c.Material("explosionSurface", Material); c.Material("explosionLit", opaque); c.Material("explosionRing", ring);
        View = c.Forward("scene", "world", "view");
        Temporal = TransparentTemporalHistoryAuthoring.BuildFromImage(c, View, View.Color, "explosion-view", new() {
            HistoryWeight = .15f, AppearanceScope = RenderHistoryAppearanceScope.TransparentLayer });
        Volume = BoundedVolumeAuthoring.Build(c, "explosion-volume", Temporal.Color, View.Depth,
            ExplosionVolume.Options(Controller.Frame().Time), ExplosionVolume.Medium);
        var color = Volume.Color;
        if (BloomEnabled) {
            Bloom = MultiScaleBloomAuthoring.Build(c, "explosion-bloom", color, new() {
                Threshold = .90f, Intensity = .66f, NarrowRadiusPixels = 5, WideRadiusPixels = 30,
                WideFraction = .42f, DownsampleLevel = 3, MaximumPrefilterLevel = 1 });
            color = Bloom.Color;
        }
        return color;
    }

    public static float ShockwaveGain(float time)
    {
        _ = ExplosionVolume.Amount(time); float age = time - ExplosionVolume.StartSeconds;
        return age >= 0 && age < .64f ? MathF.Pow(1 - age / .64f, 1.7f) : 0;
    }
    private ForwardMaterial RingMaterial() => new("explosion-ring", new(0, 0, 0, 1), 0, 1, [0, 0, 0, 255], identity, "ExplosionLabScene.Shockwave") {
        Blend = ForwardMaterialBlend.Additive, ProgramBinding = ExplosionAppearance.RingBinding(ring) };
    public static ForwardMesh Shockwave(string id, float time)
    {
        _ = ExplosionVolume.Amount(time); float age = Math.Clamp(time - ExplosionVolume.StartSeconds, 0, .64f);
        float radius = .14f + 2.1f * MathF.Pow(age / .64f, .72f);
        var points = Enumerable.Range(0, 64).Select(i => {
            float a = i * MathF.Tau / 64; float ripple = 1 + .025f * MathF.Sin(a * 5 + age * 3);
            return new Vector3(MathF.Cos(a) * radius * ripple, .056f, MathF.Sin(a) * radius * ripple); });
        var mesh = new RenderLineDefinition(points, new() { Loop = true, Width = .045f * (1 - age / .64f),
            Alignment = RenderLineAlignment.FixedNormal, Normal = Vector3.UnitY, TextureMode = RenderLineTextureMode.Stretch }).CreateMesh(id);
        // Constant material appearance keeps the smoke History valid; fading is caller geometry data.
        float gain = ShockwaveGain(time);
        var vertices = mesh.Vertices.Select(v => v with { Uv = new(gain, v.Uv.Y) }).ToArray();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes(vertices.AsSpan())); hash.AppendData(MemoryMarshal.AsBytes(mesh.Indices.AsSpan()));
        return mesh with { Vertices = vertices, AssetSha256 = Convert.ToHexStringLower(hash.GetHashAndReset()) };
    }
    private static ForwardCamera Camera(float time, int width, int height)
    {
        float yaw = (-12 + Math.Clamp(time / 6, 0, 1) * 24) * MathF.PI / 180;
        var target = new Vector3(.08f, 1.25f, 0); var eye = new Vector3(MathF.Sin(yaw) * 5.4f, 2.12f, MathF.Cos(yaw) * 5.4f);
        var camera = ForwardCamera.Create(eye, target, new(-3, 5, 4), Vector3.Zero);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)width / height, .1f, 30); projection.M22 = -projection.M22;
        return camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection, Ambient = .08f, Exposure = .78f };
    }
}
