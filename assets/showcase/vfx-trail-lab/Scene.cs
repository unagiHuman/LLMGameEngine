using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxTrail;

/// <summary>Two finite connected ribbons weave around a dark pedestal. Geometry stays in one GPU-authored additive mesh.</summary>
public sealed class TrailLabScene
{
    private readonly string identity;
    private readonly RenderSceneBuilder scene;
    private readonly RenderShaderDefinition opaque, crystal;
    private readonly ForwardMaterial[] solids;
    private readonly ForwardMaterial effect;
    public TrailRibbonDefinition Ribbon { get; }
    public RenderShaderDefinition Material { get; }
    public RenderStorageBuffer? Vertices { get; private set; }
    public RenderForwardOutputs? View { get; private set; }
    public MultiScaleBloomComposition? Bloom { get; private set; }
    public bool BloomEnabled { get; }

    public TrailLabScene(string identity, bool bloom = true)
    {
        this.identity = identity; BloomEnabled = bloom;
        Ribbon = new(); Material = TrailRibbonDefinition.Material();
        opaque = TrailAppearance.Opaque(); crystal = TrailAppearance.Opaque(crystal: true);
        ForwardMaterial Solid(string id, Vector4 color, float metallic, float roughness)
            => new(id, color, metallic, roughness, [255, 255, 255, 255], identity, "TrailLabScene")
            { ProgramBinding = TrailAppearance.Binding(opaque, 0) };
        solids = [Solid("trail-floor", new(.075f, .092f, .125f, 1), .1f, .66f),
            Solid("trail-base", new(.050f, .067f, .095f, 1), .45f, .34f),
            Solid("trail-rim", new(.13f, .17f, .22f, 1), .65f, .27f),
            Solid("trail-pillar", new(.052f, .068f, .095f, 1), .3f, .4f)];
        effect = new("trail-effect", new(0, 0, 0, 1), 0, 1, [0, 0, 0, 255], identity, "TrailLabScene")
        { Blend = ForwardMaterialBlend.Additive, ProgramBinding = Material.MaterialBinding("trailSurface") };
        var gem = new ForwardMaterial("trail-crystal", new(.13f, .23f, .29f, 1), .20f, .22f,
            [255, 255, 255, 255], identity, "TrailLabScene")
        { ProgramBinding = TrailAppearance.Binding(crystal, 0, crystal: true) };
        scene = new RenderSceneBuilder().AddMesh(Ribbon.CreateMesh("trail-ribbon"))
            .AddMesh(ForwardGeometry.Ground("trail-ground")).AddMesh(Cylinder("trail-cylinder"))
            .AddMesh(Crystal("trail-gem")).AddMaterial(effect).AddMaterial(gem);
        foreach (var material in solids) scene.AddMaterial(material);
        scene.AddInstance("trail-ribbon", "trail-ribbon", "trail-effect", Matrix4x4.Identity, 8, false)
            .AddInstance("trail-floor", "trail-ground", "trail-floor", Matrix4x4.Identity, 1, false)
            .AddInstance("trail-base", "trail-cylinder", "trail-base", Matrix4x4.CreateScale(.62f, .12f, .62f), 2, false)
            .AddInstance("trail-rim", "trail-cylinder", "trail-rim", Matrix4x4.CreateScale(.65f, .035f, .65f) * Matrix4x4.CreateTranslation(0, .12f, 0), 3, false)
            .AddInstance("trail-plinth", "trail-cylinder", "trail-base", Matrix4x4.CreateScale(.51f, .09f, .51f) * Matrix4x4.CreateTranslation(0, .155f, 0), 4, false)
            .AddInstance("trail-pillar", "trail-cylinder", "trail-pillar", Matrix4x4.CreateScale(.18f, .86f, .18f) * Matrix4x4.CreateTranslation(0, .244f, 0), 5, false)
            .AddInstance("trail-crystal", "trail-gem", "trail-crystal", Matrix4x4.CreateScale(.23f, .27f, .23f) * Matrix4x4.CreateTranslation(0, 1.16f, 0), 6, false)
            .AddCamera("view", ForwardCamera.Game);
    }

    public RenderShaderDefinition Input(float time) => Ribbon.WithTime(time);
    public RenderSceneFrame Frame(float elapsed, int width = 1920, int height = 1080, ForwardCamera? cameraOverride = null)
        => FrameAt(elapsed, elapsed, width, height, cameraOverride);
    /// <summary>Effect and Camera clocks can be held separately for visual inspection.</summary>
    public RenderSceneFrame FrameAt(float effectTime, float cameraTime, int width = 1920, int height = 1080,
        ForwardCamera? cameraOverride = null)
    {
        if (!float.IsFinite(effectTime) || effectTime is < 0 or > 86400
            || !float.IsFinite(cameraTime) || cameraTime is < 0 or > 86400 || width <= 0 || height <= 0)
            throw new RenderContractException("TRAIL_FRAME");
        foreach (var material in solids)
            scene.SetMaterial(material.Id, material with { ProgramBinding = TrailAppearance.Binding(opaque, effectTime) });
        scene.SetMaterial("trail-crystal", new ForwardMaterial("trail-crystal", new(.13f, .23f, .29f, 1), .20f, .22f,
            [255, 255, 255, 255], identity, "TrailLabScene")
        { ProgramBinding = TrailAppearance.Binding(crystal, effectTime, crystal: true) });
        scene.SetMaterial(effect.Id, effect with { ProgramBinding = Material.MaterialBinding("trailSurface").WithUniforms(
            new Dictionary<string, float[]> { [TrailRibbonDefinition.TimeUniform] = [effectTime] }) });
        float phase = Math.Clamp((cameraTime - .2f) / 5.6f, 0, 1), yaw = (-8 + phase * 10) * MathF.PI / 180;
        var target = new Vector3(0, 1.05f, 0);
        var eye = new Vector3(MathF.Sin(yaw) * 3.6f, 1.82f, MathF.Cos(yaw) * 3.6f);
        var camera = ForwardCamera.Create(eye, target, new(-2, 5, 3), Vector3.Zero);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)width / height, .1f, 30);
        projection.M22 = -projection.M22;
        scene.SetCamera("view", cameraOverride ?? (camera with {
            ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection,
            Ambient = .12f, Exposure = .92f }));
        const string state = "{}";
        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state)));
        return scene.BuildFrame(new("vfx-trail-lab", identity, state, hash, identity, (int)(effectTime * 60), 1, 1),
            "view", shadowEnabled: false, instanced: true);
    }

    public RenderColor Compose(RenderAuthoringComposer c)
    {
        c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
        Vertices = Ribbon.Compose(c, "trail", "trail-ribbon");
        c.Material("trailSurface", Material); c.Material("trailLit", opaque); c.Material("trailCrystalLit", crystal);
        View = c.Forward("scene", "world", "view");
        RenderColor color = View.Color;
        if (BloomEnabled)
        {
            Bloom = MultiScaleBloomAuthoring.Build(c, "trail-bloom", color, new() {
                Threshold = .7f, Intensity = .75f, NarrowRadiusPixels = 5, WideRadiusPixels = 28,
                WideFraction = .5f, DownsampleLevel = 3, MaximumPrefilterLevel = 1 });
            color = Bloom.Color;
        }
        return color;
    }

    private static ForwardMesh Mesh(string id, ForwardVertex[] vertices, uint[] indices)
    {
        byte[] data = MemoryMarshal.AsBytes(vertices.AsSpan()).ToArray(), topology = MemoryMarshal.AsBytes(indices.AsSpan()).ToArray();
        byte[] all = new byte[data.Length + topology.Length]; data.CopyTo(all, 0); topology.CopyTo(all, data.Length);
        return new(id, vertices, indices, Convert.ToHexStringLower(SHA256.HashData(all)), "TrailLabScene.StaticStage");
    }
    // A unit cylinder with separate face vertices keeps the circular stage's top and metal side normals crisp.
    private static ForwardMesh Cylinder(string id)
    {
        const int sides = 32;
        var vertices = new List<ForwardVertex>(); var indices = new List<uint>();
        for (int i = 0; i < sides; i++)
        {
            float a = MathF.Tau * i / sides, b = MathF.Tau * (i + 1) / sides;
            var first = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
            var next = new Vector3(MathF.Cos(b), 0, MathF.Sin(b));
            uint offset = (uint)vertices.Count;
            vertices.Add(new(first, first, new((float)i / sides, 0)));
            vertices.Add(new(next, next, new((float)(i + 1) / sides, 0)));
            vertices.Add(new(next + Vector3.UnitY, next, new((float)(i + 1) / sides, 1)));
            vertices.Add(new(first + Vector3.UnitY, first, new((float)i / sides, 1)));
            indices.AddRange([offset, offset + 1, offset + 2, offset, offset + 2, offset + 3]);
            offset = (uint)vertices.Count;
            vertices.Add(new(Vector3.UnitY, Vector3.UnitY, new(.5f)));
            vertices.Add(new(first + Vector3.UnitY, Vector3.UnitY, new(first.X * .5f + .5f, first.Z * .5f + .5f)));
            vertices.Add(new(next + Vector3.UnitY, Vector3.UnitY, new(next.X * .5f + .5f, next.Z * .5f + .5f)));
            indices.AddRange([offset, offset + 1, offset + 2]);
        }
        return Mesh(id, vertices.ToArray(), indices.ToArray());
    }
    private static ForwardMesh Crystal(string id)
    {
        var vertices = new List<ForwardVertex>(); var indices = new List<uint>();
        for (int side = 0; side < 4; side++)
        {
            float a = MathF.PI * .5f * side, b = MathF.PI * .5f * (side + 1);
            var first = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
            var next = new Vector3(MathF.Cos(b), 0, MathF.Sin(b));
            foreach (var apex in new[] { Vector3.UnitY, -Vector3.UnitY })
            {
                var normal = Vector3.Normalize(Vector3.Cross(next - first, apex - first));
                var center = (first + next + apex) / 3;
                if (Vector3.Dot(normal, center) < 0) normal = -normal;
                uint offset = (uint)vertices.Count;
                vertices.Add(new(first, normal, new(0, 0))); vertices.Add(new(next, normal, new(1, 0)));
                vertices.Add(new(apex, normal, new(.5f, 1))); indices.AddRange([offset, offset + 1, offset + 2]);
            }
        }
        return Mesh(id, vertices.ToArray(), indices.ToArray());
    }
}
