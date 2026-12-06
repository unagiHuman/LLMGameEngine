using System.Numerics;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay.Scene;
using Engine.Rendering;

public sealed class GameRules : ISkeletonProductOptions
{
    public sealed class StateData { }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public IReadOnlyList<string> ViewNames => ["near", "far", "changed"];
    public void Step(in Input input) { }
    public void Hud(HudLines hud) { }
    public void Inspect(JsonFields fields) { }
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();

    private static readonly Vector3 Sun = Vector3.Normalize(new Vector3(-3, 5, 2));
    private static readonly PrimitiveAsset Ground = PrimitiveFactory.Plane("ground-mesh", Fix64.FromInt64(32), Fix64.FromInt64(32));
    private static readonly PrimitiveAsset Rock = PrimitiveFactory.Icosahedron("rock-mesh", 1, 2);
    private static readonly ForwardMaterial Gravel = new("gravel", Vector4.One, 0, .88f,
        [255, 255, 255, 255], new string('0', 64), nameof(GameRules));
    private static readonly ForwardMaterial Stone = Gravel with { Id = "stone" };

    public void Describe(SceneDraw draw)
    {
        bool far = draw.CaptureView == "far";
        Vector3 eye = far ? new(7, 6, 9) : new(2.4f, 1.35f, 2.7f);
        var target = new Vector3(0, .18f, 0);
        var lens = Matrix4x4.CreatePerspectiveFieldOfView(.83f, draw.Aspect, .1f, 50f);
        lens.M22 = -lens.M22;
        draw.Camera = ForwardCamera.Create(eye, target, Sun * 8, Vector3.Zero) with
        {
            ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * lens,
            LightIntensity = 0,
            Ambient = 0
        };
        draw.DirectionalLight("sun", Sun, new(1, .92f, .83f),
            ForwardLightShadow.Directional(Sun, Vector3.Zero, 8f, mapSize: 1024, filterRadius: 1), intensity: 2.4f);
        draw.HemisphereLight(new(.65f, .76f, .95f), new(.39f, .31f, .26f), .7f);
        draw.Mesh("gravel-bed", Ground, Gravel, Matrix4x4.Identity, castShadow: false);
        draw.InstancedMesh("rocks", Rock.Mesh, Stone,
        [
            Matrix4x4.CreateScale(.92f, .68f, .65f) * Matrix4x4.CreateRotationY(.7f) * Matrix4x4.CreateTranslation(-.28f, .45f, -.18f),
            Matrix4x4.CreateScale(.42f, .29f, .37f) * Matrix4x4.CreateTranslation(.87f, .15f, .59f)
        ]);
        draw.ShadowsEnabled = false; // The named sun supplies the shadow.

        // Camera motion does not change the bake. This preset deliberately changes one input.
        draw.SetShaderValue("bake-height", "seed", draw.CaptureView == "changed" ? 7f : 2f);
    }
}
