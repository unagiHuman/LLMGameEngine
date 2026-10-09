using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.RenderLine;

/// <summary>Three arbitrary point lists demonstrate dynamic width/gradient, round joins and a transformed closed line.</summary>
public sealed class LineLabScene
{
    private readonly string identity;
    private readonly RenderSceneBuilder scene = new();
    private readonly RenderLineDefinition wave, bolt, ring;
    private readonly RenderShaderDefinition waveMaterial, boltMaterial, ringMaterial, solidMaterial;
    public bool BloomEnabled { get; }
    public RenderForwardOutputs? View { get; private set; }
    public MultiScaleBloomComposition? Bloom { get; private set; }

    public LineLabScene(string identity, bool bloom = true)
    {
        this.identity = identity; BloomEnabled = bloom;
        wave = new(Wave(0), new RenderLineOptions {
            Width = .075f, Cap = RenderLineCap.Round, CapSegments = 12,
            Corner = RenderLineCorner.Miter, MiterLimit = 2,
            TextureMode = RenderLineTextureMode.Tile, TileLength = .2f,
            WidthCurve = [new(0, .24f), new(.3f, 1), new(.7f, 1), new(1, .24f)],
            ColorGradient = [new(0, new(.04f, .60f, 1, 1)), new(.5f, new(.72f, .92f, 1, 1)), new(1, new(.38f, .08f, 1, 1))],
            EmissionScale = 5, EdgeFeather = .15f });
        bolt = new(Bolt(0), new RenderLineOptions {
            Width = .035f, Cap = RenderLineCap.Round, CapSegments = 12,
            Corner = RenderLineCorner.Round, CornerSegments = 10,
            ColorGradient = [new(0, new(.55f, .04f, 1, 1)), new(.5f, new(1, .2f, .65f, 1)), new(1, new(.55f, .04f, 1, 1))],
            EmissionScale = 4, EdgeFeather = .15f });
        ring = new(Ring(), new RenderLineOptions {
            Width = .021f, Loop = true, Alignment = RenderLineAlignment.FixedNormal, Normal = Vector3.UnitY,
            TextureMode = RenderLineTextureMode.Tile, TileLength = .15f, Corner = RenderLineCorner.Miter, MiterLimit = 2,
            ColorGradient = [new(0, new(1, .22f, .015f, 1)), new(.5f, new(1, .63f, .055f, 1)), new(1, new(1, .22f, .015f, 1))],
            EmissionScale = 3, EdgeFeather = .12f });
        waveMaterial = wave.Material("waveLine"); boltMaterial = bolt.Material("boltLine"); ringMaterial = ring.Material("ringLine");
        solidMaterial = LineAppearance.Opaque();
        var camera = Camera(0, 1920, 1080);
        scene.AddMesh(wave.CreateMesh("line-wave", camera)).AddMesh(bolt.CreateMesh("line-bolt", camera))
            .AddMesh(ring.WithTransform(RingTransform(0)).CreateMesh("line-ring"))
            .AddMesh(ForwardGeometry.Ground("line-floor")).AddMesh(ForwardGeometry.Cube("line-cube"))
            .AddMesh(ForwardGeometry.Sphere("line-sphere"));
        scene.AddMaterial(Effect("line-wave", wave, waveMaterial, "waveLine"))
            .AddMaterial(Effect("line-bolt", bolt, boltMaterial, "boltLine"))
            .AddMaterial(Effect("line-ring", ring, ringMaterial, "ringLine"));
        var floor = new ForwardMaterial("line-floor", new(.075f, .09f, .12f, 1), .12f, .65f,
            [255, 255, 255, 255], identity, "LineLabScene.Floor") { ProgramBinding = LineAppearance.Binding(solidMaterial) };
        var pedestal = floor with { Id = "line-base", BaseColorLinear = new(.10f, .13f, .19f, 1), Metallic = .5f, Roughness = .32f };
        var core = floor with { Id = "line-core", BaseColorLinear = new(.11f, .19f, .24f, 1), Metallic = .6f, Roughness = .25f };
        scene.AddMaterial(floor).AddMaterial(pedestal).AddMaterial(core)
            .AddInstance("line-wave", "line-wave", "line-wave", Matrix4x4.Identity, 8, false)
            .AddInstance("line-bolt", "line-bolt", "line-bolt", Matrix4x4.Identity, 9, false)
            .AddInstance("line-ring", "line-ring", "line-ring", Matrix4x4.Identity, 10, false)
            .AddInstance("line-floor", "line-floor", "line-floor", Matrix4x4.Identity, 1, false)
            .AddInstance("line-base", "line-cube", "line-base", Matrix4x4.CreateScale(.9f, .18f, .9f) * Matrix4x4.CreateTranslation(0, .09f, 0), 2, false)
            .AddInstance("line-core", "line-sphere", "line-core", Matrix4x4.CreateScale(.17f) * Matrix4x4.CreateTranslation(0, .9f, 0), 3, false)
            .AddCamera("view", camera);
    }

    private ForwardMaterial Effect(string id, RenderLineDefinition line, RenderShaderDefinition material, string entry)
        => new(id, new(0, 0, 0, 1), 0, 1, [0, 0, 0, 255], identity, "LineLabScene.Line") {
            Blend = ForwardMaterialBlend.Additive, ProgramBinding = line.MaterialBinding(material, entry) };

    public RenderSceneFrame Frame(float elapsed, int width = 1920, int height = 1080)
    {
        if (!float.IsFinite(elapsed) || elapsed is < 0 or > 86400 || width <= 0 || height <= 0)
            throw new RenderContractException("LINE_LAB_FRAME");
        var camera = Camera(elapsed, width, height);
        var updatedWave = wave.WithPositions(Wave(elapsed));
        var updatedBolt = bolt.WithPositions(Bolt(elapsed));
        var updatedRing = ring.WithTransform(RingTransform(elapsed));
        // Generate all candidates before changing the Scene. TryEdit commits their owned snapshots atomically.
        var waveMesh = updatedWave.CreateMesh("line-wave", camera);
        var boltMesh = updatedBolt.CreateMesh("line-bolt", camera);
        var ringMesh = updatedRing.CreateMesh("line-ring");
        var edited = scene.TryEdit(scene.Revision, edit => {
            edit.SetGeometry("line-wave", waveMesh).SetGeometry("line-bolt", boltMesh).SetGeometry("line-ring", ringMesh);
            edit.SetMaterial("line-wave", Effect("line-wave", updatedWave, waveMaterial, "waveLine"));
            edit.SetMaterial("line-bolt", Effect("line-bolt", updatedBolt, boltMaterial, "boltLine"));
            edit.SetMaterial("line-ring", Effect("line-ring", updatedRing, ringMaterial, "ringLine"));
            edit.SetCamera("view", camera);
        });
        if (!edited.Applied) throw new RenderContractException("LINE_LAB_EDIT");
        const string state = "{}";
        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state)));
        return scene.BuildFrame(new("line-renderer-lab", identity, state, hash, identity, (int)(elapsed * 60), 1, 1),
            "view", shadowEnabled: false, instanced: true);
    }

    public RenderColor Compose(RenderAuthoringComposer composer)
    {
        composer.Resources.UseResourceProfile(RenderResourceProfile.Extended);
        composer.Material("waveLine", waveMaterial); composer.Material("boltLine", boltMaterial);
        composer.Material("ringLine", ringMaterial); composer.Material("lineLit", solidMaterial);
        View = composer.Forward("scene", "world", "view");
        var color = View.Color;
        if (BloomEnabled) {
            Bloom = MultiScaleBloomAuthoring.Build(composer, "line-bloom", color, new() {
                Threshold = .7f, Intensity = .62f, NarrowRadiusPixels = 4, WideRadiusPixels = 22,
                WideFraction = .4f, DownsampleLevel = 3, MaximumPrefilterLevel = 1 });
            color = Bloom.Color;
        }
        return color;
    }

    private static ForwardCamera Camera(float time, int width, int height)
    {
        float yaw = (-10 + Math.Clamp(time / 6, 0, 1) * 20) * MathF.PI / 180;
        var target = new Vector3(0, .96f, 0); var eye = new Vector3(MathF.Sin(yaw) * 3.9f, 2.1f, MathF.Cos(yaw) * 3.9f);
        var camera = ForwardCamera.Create(eye, target, new(-2, 5, 3), Vector3.Zero);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)width / height, .1f, 30); projection.M22 = -projection.M22;
        return camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection, Ambient = .12f, Exposure = .9f };
    }
    private static Vector3[] Wave(float time) => Enumerable.Range(0, 33).Select(i => {
        float u = i / 32f;
        return new Vector3(-1.2f + 2.4f * u, .85f + .22f * MathF.Sin(u * MathF.Tau * 1.15f - time * 1.6f),
            .18f + .16f * MathF.Sin(u * MathF.Tau + time * .7f));
    }).ToArray();
    private static Vector3[] Bolt(float time)
    {
        Vector3[] points = [new(-1.18f, 1.53f, 0), new(-.77f, 1.76f, -.06f), new(-.46f, 1.37f, .08f),
            new(0, 1.68f, -.12f), new(.46f, 1.37f, .08f), new(.77f, 1.76f, -.06f), new(1.18f, 1.53f, 0)];
        for (int i = 1; i < points.Length - 1; i++) points[i].Y += .045f * MathF.Sin(time * 2.7f + i * 1.8f);
        return points;
    }
    private static Vector3[] Ring() => Enumerable.Range(0, 64).Select(i => {
        float angle = MathF.Tau * i / 64; return new Vector3(.91f * MathF.Cos(angle), 0, .91f * MathF.Sin(angle));
    }).ToArray();
    private static Matrix4x4 RingTransform(float time) => Matrix4x4.CreateRotationY(time * .28f) * Matrix4x4.CreateTranslation(0, .32f, 0);
}
