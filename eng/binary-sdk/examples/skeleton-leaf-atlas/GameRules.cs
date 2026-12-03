using System.Numerics;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay.Scene;
using Engine.Rendering;

public sealed class GameRules
{
    public sealed class StateData { }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public void Step(in Input input) { }
    public void Hud(HudLines hud) { }
    public void Inspect(JsonFields fields) { }
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();

    private static readonly Vector3 Sun = Vector3.Normalize(new(-3, 6, -2));
    private static readonly PrimitiveAsset Ground = PrimitiveFactory.Plane("ground-mesh", Fix64.FromInt64(8), Fix64.FromInt64(8));
    private static readonly PrimitiveAsset Card = PrimitiveFactory.Plane("leaf-card", Fix64.FromInt64(2), Fix64.FromInt64(2));
    private static readonly ForwardMaterial Soil = new("soil", new(.45f, .31f, .20f, 1), 0, .9f, [255, 255, 255, 255], new string('0', 64), nameof(GameRules));
    private static readonly ForwardMaterial Leaf = Soil with { Id = "atlas-leaf" };

    public void Describe(SceneDraw draw)
    {
        string view = draw.CaptureView;
        float offset = view switch { "move2" => .15f, "move3" => .3f, "move4" => .45f, _ => 0f };
        Vector3 eye = view is "near" or "unshadowed" ? new(2.7f, 3.2f, 3.5f) : new(4.6f + offset, 5.5f, 6.8f);
        var target = new Vector3(.4f, .25f, .2f);
        var lens = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, draw.Aspect, .1f, 35);
        lens.M22 = -lens.M22;
        draw.Camera = ForwardCamera.Create(eye, target, Sun * 8, Vector3.Zero) with
        {
            ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * lens,
            LightIntensity = 0,
            Ambient = 0
        };
        if (view == "unshadowed")
            draw.DirectionalLight("sun", Sun, Vector3.One, intensity: 2);
        else
            draw.DirectionalLight("sun", Sun, Vector3.One,
                ForwardLightShadow.Directional(Sun, Vector3.Zero, 5, mapSize: 1024, filterRadius: 1), intensity: 2);
        draw.HemisphereLight(new(.58f, .68f, .88f), new(.42f, .31f, .23f), .5f);
        draw.Mesh("soil-instance", Ground, Soil, Matrix4x4.Identity, castShadow: false);
        draw.Mesh("leaf-instance", Card, Leaf, Matrix4x4.CreateRotationX(.24f) * Matrix4x4.CreateTranslation(0, 1.15f, 0));
        draw.ShadowsEnabled = false;
    }
}
