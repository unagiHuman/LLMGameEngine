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

    private static readonly TerrainHeightfield Height = new(3, 3, -4000, -4000, 4000,
        [0, 500, 1200, 550, 1600, 200, 200, 300, 900]);
    private static readonly ForwardMesh Ground = TerrainMeshBuilder.Patch(Height, "heightPatch", 0, 0, 2);
    private static readonly WorldTerrainHeight ShaderHeight = WorldTerrainHeight.Create(3, 3,
        [0, .5f, 1.2f, .55f, 1.6f, .2f, .2f, .3f, .9f], new() { Origin = new(-4), Size = new(8) });

    public void Describe(SceneDraw draw)
    {
        SetCamera(draw, new(3, 2.3f, 4.6f), new(8, 6, 10), new(0, .7f, 0), Vector3.Normalize(new(-4, 7, 3)));
        draw.Mesh("heightGround", Ground, Material("terrainReceiver", new(.5f, .45f, .2f, 1)) with {
            ProgramBinding = new("terrainReceiver", textures: new Dictionary<string, Texture2DAsset> { ["worldTerrainHeight"] = ShaderHeight.Texture })
        }, Matrix4x4.Identity, false);
    }
}
