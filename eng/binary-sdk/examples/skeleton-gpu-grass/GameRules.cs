using System.Numerics;
using Engine.Gameplay.Scene;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

public sealed class GameRules
{
    public sealed class StateData { public int Tick { get; set; } }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public void Step(in Input input) => State.Tick++;
    public void Hud(HudLines hud) { }
    public void Inspect(JsonFields fields) => fields.Add("sceneTick", State.Tick);
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();

    private static ForwardMaterial Material(string id, Vector4 color) =>
        new(id, color, 0, .85f, [255, 255, 255, 255], new string('0', 64), nameof(GameRules));

    private static void SetCamera(SceneDraw draw, Vector3 near, Vector3 far, Vector3 target, Vector3 sun,
        Vector3? sunlight = null)
    {
        Vector3 eye = draw.CaptureView == "near" ? near : far;
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, draw.Aspect, .08f, 7000f);
        projection.M22 = -projection.M22;
        draw.Camera = ForwardCamera.Create(eye, target, sun * 8, Vector3.Zero) with {
            ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection,
            LightColor = sunlight ?? new(1f, .91f, .78f), LightIntensity = 2.3f, Ambient = .19f
        };
    }

    private static readonly TerrainHeightfield Height = new(17, 17, -16000, -16000, 2000,
        Enumerable.Range(0, 289).Select(i => (int)(430 * MathF.Sin(i % 17 * .5f) * MathF.Cos(i / 17 * .38f))).ToArray());
    private static readonly ForwardMesh Terrain = TerrainMeshBuilder.Patch(Height, "meadow", 0, 0, 16);
    private static readonly ForwardMesh[] Blades = [
        VegetationMeshBuilder.GrassBlades("bladesA", [0, 1]),
        VegetationMeshBuilder.GrassBlades("bladesB", [2])
    ];
    private static readonly ForwardMaterial[] Grasses = [
        Material("grassA", new(.075f, .26f, .035f, 1)) with { ProgramBinding = new("meadowGrass") },
        Material("grassB", new(.13f, .35f, .057f, 1)) with { ProgramBinding = new("meadowGrass") }
    ];
    private static readonly RenderGrassPopulation Population = new(Height, 48, 32, 850, 0, 0, 380, 320,
        new int[Height.Depth], 620, [new("bladesA", "grassA"), new("bladesB", "grassA"),
            new("bladesA", "grassB"), new("bladesB", "grassB")]);

    public void Describe(SceneDraw draw)
    {
        var target = draw.CaptureView == "near" ? Vector3.Zero : new Vector3(0, 4.5f, 0);
        SetCamera(draw, new(2.4f, 1.4f, 3.8f), new(12, 6, 17), target, Vector3.Normalize(new(-4, 7, 3)));
        draw.Mesh("ground", Terrain, Material("meadowEarth", new(.16f, .13f, .066f, 1)), Matrix4x4.Identity, false);
        draw.GpuGrass(Population, Blades, Grasses);
    }
}
