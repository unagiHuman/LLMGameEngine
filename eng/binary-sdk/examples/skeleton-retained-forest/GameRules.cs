using System;
using System.Numerics;
using Engine.Gameplay.Scene;
using Engine.Rendering;

public sealed class GameRules : IRetainedSceneRules
{
    private const uint ForestLayer = 2;
    private static readonly Vector3 Sun = Vector3.Normalize(new(-5, 7, 3));

    public sealed class StateData { }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();
    public void Step(in Input input) { }
    public void Hud(HudLines hud) { }
    public void Inspect(JsonFields fields) { }

    public void Describe(SceneDraw draw)
    {
        SetupScene(draw);
        UpdateScene(draw);
    }

    public void SetupScene(SceneDraw draw)
    {
        var crown = ForwardGeometry.Sphere();
        var tree = ForwardGeometry.MergeMeshes("tree",
        [
            (ForwardGeometry.Cube(), Matrix4x4.CreateScale(.12f, .55f, .12f) * Matrix4x4.CreateTranslation(0, .55f, 0)),
            (crown, Matrix4x4.CreateScale(.72f, .64f, .65f) * Matrix4x4.CreateTranslation(0, 1.17f, 0)),
            (crown, Matrix4x4.CreateScale(.55f, .65f, .53f) * Matrix4x4.CreateTranslation(.04f, 1.67f, 0)),
            (crown, Matrix4x4.CreateScale(.37f, .51f, .39f) * Matrix4x4.CreateTranslation(.07f, 2.02f, .05f))
        ]);
        var card = ForwardGeometry.Quad(z: 0);
        var upright = Matrix4x4.CreateScale(1.5f, 2.5f, 1) * Matrix4x4.CreateTranslation(0, 1.25f, 0);
        var proxy = ForwardGeometry.MergeMeshes("crossed-cards",
            [(card, upright), (card, upright * Matrix4x4.CreateRotationY(MathF.PI / 2))]);

        var proxyMaterial = new ForwardMaterial("treeDepth", Vector4.One, 0, 1,
            [255, 255, 255, 255], new string('0', 64), nameof(GameRules))
        {
            RasterState = new() { ShadowSide = ForwardShadowSide.Double },
            CullWithVertexDisplacement = true
        };
        draw.Builder.AddMesh(ForwardGeometry.Ground("ground"))
            .AddOpaqueMaterial("meadow", new(.33f, .30f, .16f, 1))
            .AddInstance("ground", "ground", "meadow", Matrix4x4.CreateScale(16, 1, 16), 1, castShadow: false)
            .AddMesh(tree).AddMesh(proxy).AddOpaqueMaterial("treeColor", Vector4.One).AddMaterial(proxyMaterial);

        var rows = new Matrix4x4[33 * 33];
        var random = new Random(24);
        for (int i = 0; i < rows.Length; i++)
        {
            float scale = .75f + .55f * random.NextSingle();
            rows[i] = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationY(6.28f * random.NextSingle()) *
                Matrix4x4.CreateTranslation((i % 33 - 16) * 1.65f + .6f * random.NextSingle(), 0,
                    (i / 33 - 16) * 1.65f + .6f * random.NextSingle());
        }
        draw.Builder.AddRetainedInstances(new("forest", tree.Id, "treeColor", rows, 2)
        {
            Layers = ForestLayer,
            ShadowCaster = Environment.GetEnvironmentVariable("FOREST_SHADOW_PROXY") == "off"
                ? null : new("treeDepth", proxy.Id)
        });

        var light = RenderLight.Directional("sun", Sun, Vector3.One, 2, castShadow: true);
        var projection = ForwardLightShadow.Directional(Sun, Vector3.Zero, 41, mapSize: 1024).DirectionalProjection!.Value;
        var cascade = new RenderShadowCascade("forest-map", projection, 1024, .1f, 120f) { Layers = ForestLayer };
        var maps = new RenderDirectionalShadow("sun-maps", "forest", light, Camera(draw.Aspect), [cascade]);
        draw.DirectionalLight("sun", Sun, new(1, .88f, .68f), ForwardLightShadow.ProjectedDirectionalCascades(maps), 2f);
        draw.HemisphereLight(new(.56f, .68f, .87f), new(.21f, .25f, .13f), .74f);
        draw.ShadowsEnabled = false; // The sun owns the cascade, so the legacy camera map is empty.
        draw.Views = RenderViews.ForMainLayers(1 | ForestLayer);
    }

    public void UpdateScene(SceneDraw draw) => draw.Camera = Camera(draw.Aspect);

    private static ForwardCamera Camera(float aspect)
    {
        var eye = new Vector3(29, 19, 40);
        var target = new Vector3(0, 0, 2);
        var lens = Matrix4x4.CreatePerspectiveFieldOfView(.87f, aspect, .1f, 120f);
        lens.M22 = -lens.M22;
        return ForwardCamera.Create(eye, target, Sun * 40, Vector3.Zero) with
        {
            ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * lens,
            Ambient = 0,
            LightIntensity = 0
        };
    }
}
