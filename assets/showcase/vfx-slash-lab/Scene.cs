using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxSlash;

/// <summary>Three finite sword sweeps with connected GPU ribbons, sparks and synchronized stage lighting.</summary>
public sealed class SlashLabScene
{
    private readonly string identity;
    private readonly RenderSceneBuilder scene = new();
    private readonly RenderShaderDefinition opaque;
    private readonly ForwardMaterial[] solids;
    private readonly ForwardMaterial effect;
    public SlashRibbonDefinition Ribbon { get; }
    public RenderShaderDefinition Material { get; }
    public RenderStorageBuffer? Vertices { get; private set; }
    public RenderForwardOutputs? View { get; private set; }
    public MultiScaleBloomComposition? Bloom { get; private set; }
    public bool BloomEnabled { get; }

    public SlashLabScene(string identity, bool bloom = true)
    {
        this.identity = identity; BloomEnabled = bloom;
        Ribbon = new(); Material = SlashRibbonDefinition.Material(); opaque = SlashAppearance.Opaque();
        ForwardMaterial Solid(string id, Vector4 color, float metallic, float roughness)
            => new(id, color, metallic, roughness, [255, 255, 255, 255], identity, "SlashLabScene")
            { ProgramBinding = SlashAppearance.Binding(opaque, 0) };
        solids = [Solid("slash-floor", new(.055f, .07f, .10f, 1), .12f, .64f),
            Solid("slash-stage", new(.10f, .13f, .18f, 1), .45f, .34f),
            Solid("slash-target", new(.22f, .25f, .30f, 1), .16f, .5f),
            Solid("slash-blade", new(.48f, .58f, .72f, 1), .85f, .20f),
            Solid("slash-grip", new(.055f, .065f, .085f, 1), .25f, .42f)];
        effect = new("slash-effect", new(0, 0, 0, 1), 0, 1, [0, 0, 0, 255], identity, "SlashLabScene")
        { Blend = ForwardMaterialBlend.Additive, ProgramBinding = Material.MaterialBinding("slashSurface") };
        scene.AddMesh(Ribbon.CreateMesh("slash-ribbon")).AddMesh(ForwardGeometry.Ground("slash-ground"))
            .AddMesh(ForwardGeometry.Cube("slash-cube")).AddMesh(Blade("slash-sword")).AddMaterial(effect);
        foreach (var material in solids) scene.AddMaterial(material);
        scene.AddInstance("slash-ribbon", "slash-ribbon", effect.Id, Matrix4x4.Identity, 10, false)
            .AddInstance("floor", "slash-ground", "slash-floor", Matrix4x4.Identity, 1, false)
            .AddInstance("stage", "slash-cube", "slash-stage", Matrix4x4.CreateScale(1.65f, .06f, 1.05f) * Matrix4x4.CreateTranslation(0, .06f, 0), 2, false)
            .AddInstance("target-base", "slash-cube", "slash-stage", Matrix4x4.CreateScale(.38f, .08f, .30f) * Matrix4x4.CreateTranslation(0, .2f, -.25f), 3, false)
            .AddInstance("target", "slash-cube", "slash-target", Matrix4x4.CreateScale(.16f, .64f, .16f) * Matrix4x4.CreateTranslation(0, .92f, -.28f), 4, false)
            .AddInstance("target-cross", "slash-cube", "slash-target", Matrix4x4.CreateScale(.52f, .08f, .11f) * Matrix4x4.CreateTranslation(0, 1.38f, -.28f), 5, false)
            .AddInstance("sword", "slash-sword", "slash-blade", Matrix4x4.Identity, 6, false)
            .AddInstance("sword-guard", "slash-cube", "slash-blade", Matrix4x4.Identity, 7, false)
            .AddInstance("sword-grip", "slash-cube", "slash-grip", Matrix4x4.Identity, 8, false)
            .AddCamera("view", Camera(0, 1920, 1080));
    }

    public RenderShaderDefinition Input(float time) => Ribbon.WithTime(time);
    public RenderSceneFrame Frame(float elapsed, int width = 1920, int height = 1080, ForwardCamera? cameraOverride = null)
        => FrameAt(elapsed, elapsed, width, height, cameraOverride);

    public RenderSceneFrame FrameAt(float effectTime, float cameraTime, int width = 1920, int height = 1080, ForwardCamera? cameraOverride = null)
    {
        if (!float.IsFinite(effectTime) || effectTime is < 0 or > 86400 || !float.IsFinite(cameraTime)
            || cameraTime is < 0 or > 86400 || width <= 0 || height <= 0) throw new RenderContractException("SLASH_FRAME");
        int index = effectTime < 1.5f ? 0 : effectTime < 3.4f ? 1 : 2;
        var pose = SlashRibbonDefinition.EvaluatePose(effectTime, index);
        var axis = Vector3.Normalize(pose.Tip - pose.Root);
        var normal = Vector3.Normalize(pose.Normal);
        var side = Vector3.Normalize(Vector3.Cross(axis, normal));
        normal = Vector3.Normalize(Vector3.Cross(side, axis));
        float visible = SlashRibbonDefinition.IsActive(effectTime, index) ? 1 : .0001f;
        float length = Vector3.Distance(pose.Root, pose.Tip);
        var frame = new Matrix4x4(side.X, side.Y, side.Z, 0, axis.X, axis.Y, axis.Z, 0,
            normal.X, normal.Y, normal.Z, 0, pose.Root.X, pose.Root.Y, pose.Root.Z, 1);
        var result = scene.TryEdit(scene.Revision, draft => {
            foreach (var material in solids) draft.SetMaterial(material.Id, material with { ProgramBinding = SlashAppearance.Binding(opaque, effectTime) });
            draft.SetMaterial(effect.Id, effect with { ProgramBinding = Material.MaterialBinding("slashSurface").WithUniforms(
                new Dictionary<string, float[]> { [SlashRibbonDefinition.TimeUniform] = [effectTime] }) });
            draft.SetTransform("sword", Matrix4x4.CreateScale(visible, length * visible, visible) * frame);
            draft.SetTransform("sword-guard", Matrix4x4.CreateScale(.16f * visible, .023f * visible, .024f * visible) * frame);
            draft.SetTransform("sword-grip", Matrix4x4.CreateScale(.025f * visible, .11f * visible, .028f * visible)
                * Matrix4x4.CreateTranslation(0, -.13f * visible, 0) * frame);
            draft.SetCamera("view", cameraOverride ?? Camera(cameraTime, width, height));
        });
        if (!result.Applied) throw new RenderContractException("SLASH_EDIT");
        const string canonical = "{}";
        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        return scene.BuildFrame(new("vfx-slash-lab", identity, canonical, hash, identity, (int)(effectTime * 60), 1, 1),
            "view", shadowEnabled: false, instanced: true);
    }

    public RenderColor Compose(RenderAuthoringComposer c)
    {
        c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
        Vertices = Ribbon.Compose(c, "slash", "slash-ribbon");
        c.Material("slashSurface", Material); c.Material("slashLit", opaque);
        View = c.Forward("scene", "world", "view"); var color = View.Color;
        if (BloomEnabled) {
            Bloom = MultiScaleBloomAuthoring.Build(c, "slash-bloom", color, new() {
                Threshold = .85f, Intensity = .62f, NarrowRadiusPixels = 3, WideRadiusPixels = 22,
                WideFraction = .35f, DownsampleLevel = 3, MaximumPrefilterLevel = 1 });
            color = Bloom.Color;
        }
        return color;
    }

    private static ForwardCamera Camera(float time, int width, int height)
    {
        float yaw = (-7 + Math.Clamp(time / 6, 0, 1) * 14) * MathF.PI / 180;
        var target = new Vector3(0, 1.22f, 0); var eye = new Vector3(MathF.Sin(yaw) * 5.9f, 2.18f, MathF.Cos(yaw) * 5.9f);
        var camera = ForwardCamera.Create(eye, target, new(-3, 5, 4), Vector3.Zero);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)width / height, .1f, 30); projection.M22 = -projection.M22;
        return camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection, Ambient = .1f, Exposure = .83f };
    }

    private static ForwardMesh Blade(string id)
    {
        var vertices = new List<ForwardVertex>(); var indices = new List<uint>();
        Vector3[] ring = [new(-.052f, 0, 0), new(0, 0, .014f), new(.052f, 0, 0), new(0, 0, -.014f)];
        for (int side = 0; side < 4; side++) {
            Vector3 a = ring[side], b = ring[(side + 1) % 4], c = new(0, 1, 0);
            Vector3 topA = a * .60f + new Vector3(0, .79f, 0), topB = b * .60f + new Vector3(0, .79f, 0);
            Vector3 normal = Vector3.Normalize(Vector3.Cross(b - a, topA - a));
            uint offset = (uint)vertices.Count;
            vertices.Add(new(a, normal, new(0, 0))); vertices.Add(new(b, normal, new(1, 0)));
            vertices.Add(new(topB, normal, new(1, .79f))); vertices.Add(new(topA, normal, new(0, .79f)));
            indices.AddRange([offset, offset + 1, offset + 2, offset, offset + 2, offset + 3]);
            normal = Vector3.Normalize(Vector3.Cross(topB - topA, c - topA)); offset = (uint)vertices.Count;
            vertices.Add(new(topA, normal, new(0, .79f))); vertices.Add(new(topB, normal, new(1, .79f))); vertices.Add(new(c, normal, new(.5f, 1)));
            indices.AddRange([offset, offset + 1, offset + 2]);
        }
        var v = vertices.ToArray(); var ix = indices.ToArray();
        byte[] vb = MemoryMarshal.AsBytes(v.AsSpan()).ToArray(), ib = MemoryMarshal.AsBytes(ix.AsSpan()).ToArray();
        byte[] bytes = new byte[vb.Length + ib.Length]; vb.CopyTo(bytes, 0); ib.CopyTo(bytes, vb.Length);
        return new(id, v, ix, Convert.ToHexStringLower(SHA256.HashData(bytes)), "SlashLabScene.Blade");
    }
}
