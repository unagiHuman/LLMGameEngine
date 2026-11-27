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

    private static readonly Vector3 Sun = Vector3.Normalize(new(-4, 7, 3));
    private static readonly PrimitiveAsset Ground = PrimitiveFactory.Plane("ground-mesh", Fix64.FromInt64(10), Fix64.FromInt64(8));
    private static readonly PrimitiveAsset Rock = PrimitiveFactory.Icosahedron("rock-mesh", 1, 1);
    private static readonly PrimitiveAsset Leaf = PrimitiveFactory.Plane("leaf-mesh", Fix64.Parse("1.8"), Fix64.Parse("1.2"));
    private static readonly ForwardMaterial GroundGlsl = Material("ground", new(.36f, .24f, .13f, 1), 0, .9f);
    private static readonly ForwardMaterial RockGlsl = Material("rock", new(.31f, .36f, .41f, 1), .2f, .45f);
    private static readonly ForwardMaterial LeafGlsl = Material("leaf", new(.18f, .42f, .10f, 1), 0, .8f);

    public void Describe(SceneDraw draw)
    {
        var view = draw.CaptureView;
        bool near = view is "near" or "empty" or "unshadowed";
        float offset = view switch { "move1" => 0, "move2" => .15f, "move3" => .3f, "move4" => .45f, _ => 0 };
        Vector3 eye = near ? new(2.8f, 3.3f, 3.3f) : new(5 + offset, 5.2f, 7);
        Vector3 target = near ? new(.8f, .1f, .2f) : new(0, .25f, 0);
        var lens = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, draw.Aspect, .1f, 40);
        lens.M22 = -lens.M22;
        draw.Camera = ForwardCamera.Create(eye, target, Sun * 8, Vector3.Zero) with
        {
            ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * lens,
            LightIntensity = view == "no-lights" ? 1.8f : 0,
            Ambient = view == "no-lights" ? .15f : 0
        };
        if (view != "no-lights")
        {
            if (view == "unshadowed") draw.DirectionalLight("sun", Sun, new(1, .89f, .72f), intensity: 3);
            else
            {
                var center = view == "empty" ? new Vector3(100, 150, -120) : Vector3.Zero;
                var shadow = ForwardLightShadow.Directional(Sun, center, 7, mapSize: 1024, normalBias: .012f, filterRadius: 2);
                draw.DirectionalLight("sun", Sun, new(1, .89f, .72f), shadow, intensity: 3);
            }
            draw.HemisphereLight(new(.41f, .59f, .88f), new(.44f, .30f, .19f), .6f);
            draw.PointLight("bounce", new(-2, 1, -2), new(.28f, .53f, 1), intensity: 5, distance: 6);
            draw.SpotLight("rim", new(3, 3, -3), new(-1, -2, 2), new(1, .51f, .24f), intensity: 12, angle: .65f, penumbra: .4f);
        }
        bool standard = view == "standard";
        draw.Mesh("ground-instance", Ground, standard ? GroundGlsl with { Id = "standard-ground" } : GroundGlsl,
            Matrix4x4.Identity, castShadow: false);
        draw.Mesh("rock-instance", Rock, standard ? RockGlsl with { Id = "standard-rock" } : RockGlsl,
            Matrix4x4.CreateScale(1, .75f, .85f) * Matrix4x4.CreateTranslation(-1.2f, .65f, -.5f));
        draw.Mesh("leaf-instance", Leaf, LeafGlsl, Matrix4x4.CreateRotationX(-.23f) * Matrix4x4.CreateTranslation(.8f, .84f, .2f));
        draw.ShadowsEnabled = false; // The named scene sun owns the only shadow map used for lighting.
    }

    private static ForwardMaterial Material(string id, Vector4 color, float metallic, float roughness)
        => new(id, color, metallic, roughness, [255, 255, 255, 255], new string('0', 64), nameof(GameRules));
}
