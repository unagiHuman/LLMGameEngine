using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.Lightning;

public sealed class LightningLabScene
{
    private readonly string identity;
    private readonly RenderSceneBuilder scene = new();
    private readonly RenderShaderDefinition core, halo, impact, spark, opaque;
    public bool BloomEnabled { get; }
    public RenderForwardOutputs? View { get; private set; }
    public MultiScaleBloomComposition? Bloom { get; private set; }
    public LightningLabScene(string identity, bool bloom = true)
    {
        this.identity = identity; BloomEnabled = bloom;
        core = LightningAppearance.Emissive("lightningCoreSurface", new(18, 22, 30));
        halo = LightningAppearance.Emissive("lightningHaloSurface", new(1.2f, 2.1f, 8), true);
        impact = LightningAppearance.Emissive("lightningImpactSurface", new(2.3f, 4.5f, 10), true);
        spark = LightningAppearance.Emissive("lightningSparkSurface", new(9, 5.7f, 2.4f));
        opaque = LightningAppearance.Opaque();
        var state = LightningGeometry.Evaluate(0); var camera = Camera(0, 1920, 1080);
        scene.AddMesh(LightningGeometry.Channel("lightning-core", state, camera, false))
            .AddMesh(LightningGeometry.Channel("lightning-halo", state, camera, true))
            .AddMesh(LightningGeometry.Impact("lightning-impact", state, camera))
            .AddMesh(LightningGeometry.Sparks("lightning-sparks", state, camera))
            .AddMesh(ForwardGeometry.Ground("lightning-floor"))
            .AddMesh(ForwardGeometry.Cube("lightning-cube"));
        scene.AddMaterial(Effect("lightning-core", core, "lightningCore", 0))
            .AddMaterial(Effect("lightning-halo", halo, "lightningHalo", 0))
            .AddMaterial(Effect("lightning-impact", impact, "lightningImpact", 0))
            .AddMaterial(Effect("lightning-sparks", spark, "lightningSpark", 0));
        var floor = new ForwardMaterial("lightning-floor", new(.075f, .085f, .115f, 1), .15f, .55f,
            [255, 255, 255, 255], identity, "LightningLabScene.Stage") {
            ProgramBinding = opaque.MaterialBinding("lightningLit").WithLighting(LightningAppearance.Lighting(0)) };
        scene.AddMaterial(floor);
        uint effectId = 10;
        foreach (string id in new[] { "core", "halo", "impact", "sparks" })
            scene.AddInstance("lightning-" + id, "lightning-" + id, "lightning-" + id, Matrix4x4.Identity, effectId++, false);
        scene.AddInstance("floor", "lightning-floor", "lightning-floor", Matrix4x4.Identity, 1, false)
            .AddInstance("strike-base", "lightning-cube", "lightning-floor", Matrix4x4.CreateScale(.65f, .08f, .65f) * Matrix4x4.CreateTranslation(0, .08f, 0), 2, false);
        for (int i = 0; i < 6; i++) {
            float a = .35f + i * MathF.Tau / 6;
            float height = .35f + (i % 3) * .27f;
            scene.AddInstance("stone-" + i, "lightning-cube", "lightning-floor",
                Matrix4x4.CreateScale(.16f, height / 2, .16f) * Matrix4x4.CreateRotationY(a) * Matrix4x4.CreateTranslation(MathF.Cos(a) * 1.4f, height / 2, MathF.Sin(a) * 1.4f), (uint)(3 + i), false);
        }
        scene.AddCamera("view", camera);
    }
    private ForwardMaterial Effect(string id, RenderShaderDefinition material, string program, float gain)
        => new(id, new(0, 0, 0, 1), 0, 1, [0, 0, 0, 255], identity, "LightningLabScene.Line") {
            Blend = ForwardMaterialBlend.Additive, ProgramBinding = LightningAppearance.Binding(material, program, gain) };
    public RenderSceneFrame Frame(float elapsed, int width = 1920, int height = 1080) => FrameAt(elapsed, elapsed, width, height);
    public RenderSceneFrame FrameAt(float effectTime, float cameraTime, int width = 1920, int height = 1080)
    {
        var state = LightningGeometry.Evaluate(effectTime);
        if (!float.IsFinite(cameraTime) || cameraTime is < 0 or > 86400 || width <= 0 || height <= 0) throw new RenderContractException("LIGHTNING_CAMERA");
        var camera = Camera(cameraTime, width, height);
        var coreMesh = LightningGeometry.Channel("lightning-core", state, camera, false);
        var haloMesh = LightningGeometry.Channel("lightning-halo", state, camera, true);
        var impactMesh = LightningGeometry.Impact("lightning-impact", state, camera);
        var sparkMesh = LightningGeometry.Sparks("lightning-sparks", state, camera);
        var edited = scene.TryEdit(scene.Revision, edit => {
            edit.SetGeometry("lightning-core", coreMesh).SetGeometry("lightning-halo", haloMesh)
                .SetGeometry("lightning-impact", impactMesh).SetGeometry("lightning-sparks", sparkMesh);
            edit.SetMaterial("lightning-core", Effect("lightning-core", core, "lightningCore", state.ChannelGain))
                .SetMaterial("lightning-halo", Effect("lightning-halo", halo, "lightningHalo", state.HaloGain))
                .SetMaterial("lightning-impact", Effect("lightning-impact", impact, "lightningImpact", state.ImpactGain))
                .SetMaterial("lightning-sparks", Effect("lightning-sparks", spark, "lightningSpark", state.SparkGain));
            edit.SetMaterial("lightning-floor", new ForwardMaterial("lightning-floor", new(.075f, .085f, .115f, 1), .15f, .55f,
                [255, 255, 255, 255], identity, "LightningLabScene.Stage") {
                ProgramBinding = opaque.MaterialBinding("lightningLit").WithLighting(LightningAppearance.Lighting(effectTime)) });
            edit.SetCamera("view", camera);
        });
        if (!edited.Applied) throw new RenderContractException("LIGHTNING_EDIT");
        const string canonical = "{}"; string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        return scene.BuildFrame(new("lightning-lab", identity, canonical, hash, identity, (int)(effectTime * 60), 1, 1), "view", shadowEnabled: false, instanced: true);
    }
    public RenderColor Compose(RenderAuthoringComposer composer)
    {
        composer.Resources.UseResourceProfile(RenderResourceProfile.Extended);
        composer.Material("lightningCore", core); composer.Material("lightningHalo", halo);
        composer.Material("lightningImpact", impact); composer.Material("lightningSpark", spark); composer.Material("lightningLit", opaque);
        View = composer.Forward("scene", "world", "view"); var color = View.Color;
        if (BloomEnabled) {
            Bloom = MultiScaleBloomAuthoring.Build(composer, "lightning-bloom", color, new() {
                Threshold = .8f, Intensity = .65f, NarrowRadiusPixels = 4, WideRadiusPixels = 26,
                WideFraction = .42f, DownsampleLevel = 3, MaximumPrefilterLevel = 1 });
            color = Bloom.Color;
        }
        return color;
    }
    private static ForwardCamera Camera(float time, int width, int height)
    {
        float yaw = (-8 + Math.Clamp(time / 6, 0, 1) * 16) * MathF.PI / 180;
        var target = new Vector3(0, 1.75f, 0); var eye = new Vector3(MathF.Sin(yaw) * 6, 2.55f, MathF.Cos(yaw) * 6);
        var camera = ForwardCamera.Create(eye, target, new(-2, 5, 3), Vector3.Zero);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)width / height, .1f, 30); projection.M22 = -projection.M22;
        return camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection, Ambient = .06f, Exposure = .8f };
    }
}
