using System;
using System.Collections.Generic;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxImpact;

public sealed class ImpactLabScene
{
    private readonly string identity;
    private readonly RenderSceneBuilder scene = new();
    private readonly RenderShaderDefinition opaque;
    private readonly ForwardMaterial[] solids;
    private readonly ForwardMaterial effect;
    public ImpactGeometry Geometry { get; }
    public RenderShaderDefinition Material { get; }
    public RenderStorageBuffer? Vertices { get; private set; }
    public RenderForwardOutputs? View { get; private set; }
    public MultiScaleBloomComposition? Bloom { get; private set; }
    public bool BloomEnabled { get; }
    public ImpactLabScene(string identity, bool bloom = true)
    {
        this.identity = identity; BloomEnabled = bloom; Geometry = new(); Material = ImpactGeometry.Material(); opaque = ImpactAppearance.Opaque();
        ForwardMaterial Solid(string id, Vector4 color, float metal, float rough)
            => new(id, color, metal, rough, [255, 255, 255, 255], identity, "ImpactLabScene") { ProgramBinding = ImpactAppearance.Binding(opaque, 0) };
        solids = [Solid("impact-floor", new(.055f, .075f, .11f, 1), .12f, .72f), Solid("impact-frame", new(.09f, .12f, .18f, 1), .55f, .32f),
            Solid("impact-plate", new(.28f, .34f, .42f, 1), .68f, .29f), Solid("impact-bolt", new(.45f, .48f, .52f, 1), .8f, .24f)];
        effect = new("impact-effect", new(0, 0, 0, 1), 0, 1, [0, 0, 0, 255], identity, "ImpactLabScene") {
            Blend = ForwardMaterialBlend.Additive, ProgramBinding = Material.MaterialBinding("impactSurface") };
        scene.AddMesh(Geometry.CreateMesh("impact-mesh")).AddMesh(ForwardGeometry.Ground("impact-ground")).AddMesh(ForwardGeometry.Cube("impact-cube")).AddMaterial(effect);
        foreach (var solid in solids) scene.AddMaterial(solid);
        scene.AddInstance("impact-effect", "impact-mesh", effect.Id, Matrix4x4.Identity, 20, false)
            .AddInstance("floor", "impact-ground", "impact-floor", Matrix4x4.Identity, 1, false)
            .AddInstance("base", "impact-cube", "impact-frame", Matrix4x4.CreateScale(.75f, .08f, .35f) * Matrix4x4.CreateTranslation(0, .08f, -.15f), 2, false)
            .AddInstance("stand-left", "impact-cube", "impact-frame", Matrix4x4.CreateScale(.045f, .65f, .045f) * Matrix4x4.CreateTranslation(-.63f, .76f, -.13f), 3, false)
            .AddInstance("stand-right", "impact-cube", "impact-frame", Matrix4x4.CreateScale(.045f, .65f, .045f) * Matrix4x4.CreateTranslation(.63f, .76f, -.13f), 4, false)
            .AddInstance("plate", "impact-cube", "impact-plate", Matrix4x4.CreateScale(.64f, .53f, .035f) * Matrix4x4.CreateTranslation(0, 1.06f, 0), 5, false);
        uint objectId = 6;
        foreach (float x in new[] { -.56f, .56f }) foreach (float y in new[] { .61f, 1.51f })
            scene.AddInstance("bolt-" + objectId, "impact-cube", "impact-bolt", Matrix4x4.CreateScale(.025f, .025f, .018f) * Matrix4x4.CreateTranslation(x, y, .048f), objectId++, false);
        scene.AddCamera("view", Camera(0, 1920, 1080));
    }
    public RenderShaderDefinition Input(float time) => Geometry.WithTime(time);
    public RenderSceneFrame Frame(float elapsed, int width = 1920, int height = 1080) => FrameAt(elapsed, elapsed, width, height);
    public RenderSceneFrame FrameAt(float effectTime, float cameraTime, int width = 1920, int height = 1080)
    {
        if (!float.IsFinite(effectTime) || effectTime is < 0 or > 86400 || !float.IsFinite(cameraTime) || cameraTime is < 0 or > 86400 || width <= 0 || height <= 0) throw new RenderContractException("IMPACT_FRAME");
        var edited = scene.TryEdit(scene.Revision, draft => {
            foreach (var material in solids) draft.SetMaterial(material.Id, material with { ProgramBinding = ImpactAppearance.Binding(opaque, effectTime) });
            draft.SetMaterial(effect.Id, effect with { ProgramBinding = Material.MaterialBinding("impactSurface").WithUniforms(new Dictionary<string, float[]> { [ImpactGeometry.TimeUniform] = [effectTime] }) });
            draft.SetCamera("view", Camera(cameraTime, width, height));
        });
        if (!edited.Applied) throw new RenderContractException("IMPACT_EDIT");
        const string state = "{}"; string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state)));
        return scene.BuildFrame(new("vfx-impact-lab", identity, state, hash, identity, (int)(effectTime * 60), 1, 1), "view", shadowEnabled: false, instanced: true);
    }
    public RenderColor Compose(RenderAuthoringComposer c)
    {
        c.Resources.UseResourceProfile(RenderResourceProfile.Extended); Vertices = Geometry.Compose(c, "impact", "impact-mesh");
        c.Material("impactSurface", Material); c.Material("impactLit", opaque); View = c.Forward("scene", "world", "view"); var color = View.Color;
        if (BloomEnabled) {
            Bloom = MultiScaleBloomAuthoring.Build(c, "impact-bloom", color, new() { Threshold = .9f, Intensity = .70f, NarrowRadiusPixels = 3,
                WideRadiusPixels = 22, WideFraction = .36f, DownsampleLevel = 3, MaximumPrefilterLevel = 1 }); color = Bloom.Color;
        }
        return color;
    }
    private static ForwardCamera Camera(float time, int width, int height)
    {
        float yaw = (-7 + Math.Clamp(time / 6, 0, 1) * 14) * MathF.PI / 180;
        var target = new Vector3(0, 1.13f, .1f); var eye = new Vector3(MathF.Sin(yaw) * 4.8f, 1.78f, .1f + MathF.Cos(yaw) * 4.8f);
        var camera = ForwardCamera.Create(eye, target, new(-3, 5, 4), Vector3.Zero);
        var p = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)width / height, .1f, 30); p.M22 = -p.M22;
        return camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * p, Ambient = .10f, Exposure = .9f };
    }
}
