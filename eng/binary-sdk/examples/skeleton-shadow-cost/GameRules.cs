using System.Numerics;
using Engine.Gameplay.Scene;
using Engine.Rendering;

public sealed class GameRules : IRetainedSceneRules
{
    public sealed class StateData { public int Tick { get; set; } }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();
    public void Step(in Input input) => State.Tick++;
    public void Hud(HudLines hud) { }
    public void Inspect(JsonFields fields) { }

    private static readonly Vector3 Sun = Vector3.Normalize(new(-3, 7, -4));
    private static readonly RetainedInstanceSet[] Grass = MakeGrass();
    private static readonly bool Cull = Environment.GetEnvironmentVariable("SHADOW_COST_CULL") != "off";
    private static readonly bool Texture = Environment.GetEnvironmentVariable("SHADOW_COST_READER") == "texture";
    private static readonly float Reads = float.TryParse(Environment.GetEnvironmentVariable("SHADOW_COST_READS"), out var count)
        ? Math.Clamp(count, 0, 8) : 4;

    public void Describe(SceneDraw draw)
    {
        SetupScene(draw);
        UpdateScene(draw);
    }

    public void SetupScene(SceneDraw draw)
    {
        var ground = ForwardGeometry.Cube("ground");
        var blade = ForwardGeometry.Cube("blade");
        draw.Builder.AddMesh(ground).AddMesh(blade)
            .AddOpaqueMaterial("soil", new(.37f, .27f, .16f, 1))
            .AddMaterial(new ForwardMaterial("wind", new(.13f, .37f, .10f, 1), 0, .8f,
                [255, 255, 255, 255], new string('0', 64), nameof(GameRules)) { CullWithVertexDisplacement = Cull })
            .AddInstance("soil", "ground", "soil", Matrix4x4.CreateScale(38, .05f, 38), 1, castShadow: false, renderOrder: 0,
                receiveShadow: Environment.GetEnvironmentVariable("SHADOW_COST_RECEIVE") != "off");
        foreach (var patch in Grass) draw.Builder.AddRetainedInstances(patch);
        draw.DirectionalLight("sun", Sun, new(1, .9f, .76f),
            ForwardLightShadow.DirectionalCascades([12f, 38f, 80f], mapSize: 1024, pcfRadius: 0), intensity: 2.4f);
        if (Environment.GetEnvironmentVariable("SHADOW_COST_LOCAL_LIGHTS") == "1")
        {
            draw.PointLight("lantern", new(1, 2, 2), new(1, .7f, .35f), intensity: 4, distance: 9,
                shadow: new ForwardLightShadow(MapSize: 256));
            draw.SpotLight("spot", new(-2, 4, 1), new(1, -2, -1), new(.7f, .8f, 1), intensity: 5, distance: 12,
                shadow: new ForwardLightShadow(MapSize: 256));
        }
        draw.HemisphereLight(new(.52f, .62f, .8f), new(.24f, .26f, .16f), .55f);
        draw.ShadowsEnabled = false;
    }

    public void UpdateScene(SceneDraw draw)
    {
        float time = State.Tick / 64f;
        var eye = new Vector3(4 + .35f * MathF.Sin(time), 2.5f, 5.2f);
        draw.Camera = Camera(eye, new(0, .35f, 0), draw.Aspect);
        if (Environment.GetEnvironmentVariable("SHADOW_COST_EXTRA_VIEW") == "1")
            draw.Views = new RenderViews([new RenderView2D("opposite-bank", Camera(new(-10, 5, -9), Vector3.Zero, 1.5f),
                RenderViewExtent.Fixed(480, 320))]);
        draw.SetMaterialShaderValue("wind", "uWindTime", time);
        draw.SetPostShaderValue("uReads", Reads);
        draw.SetPostShaderValue("uTexture", Texture ? 1f : 0f);
    }

    private static ForwardCamera Camera(Vector3 eye, Vector3 target, float aspect)
    {
        var lens = Matrix4x4.CreatePerspectiveFieldOfView(.9f, aspect, .1f, 100);
        lens.M22 = -lens.M22;
        return ForwardCamera.Create(eye, target, Sun * 10, Vector3.Zero) with
        {
            ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * lens,
            LightIntensity = 0,
            Ambient = 0
        };
    }

    private static RetainedInstanceSet[] MakeGrass()
    {
        var result = new List<RetainedInstanceSet>();
        for (int patchZ = -5; patchZ <= 5; patchZ++)
        for (int patchX = -5; patchX <= 5; patchX++)
        {
            var rows = new Matrix4x4[16];
            for (int i = 0; i < rows.Length; i++)
            {
                int column = i % 4, row = i / 4;
                rows[i] = Matrix4x4.CreateScale(.12f, .78f + i * .018f, .09f) *
                    Matrix4x4.CreateRotationY(i * 1.7f) *
                    Matrix4x4.CreateTranslation(patchX * 3.2f + column * .68f, .5f, patchZ * 3.2f + row * .68f);
            }
            result.Add(new("grass-" + result.Count, "blade", "wind", rows, 2 + (uint)(16 * result.Count)));
        }
        return result.ToArray();
    }
}
