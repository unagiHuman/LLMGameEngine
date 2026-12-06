using System.Numerics;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay.Scene;
using Engine.Rendering;

public sealed class GameRules
{
    public sealed class StateData { public int Tick { get; set; } }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public void Step(in Input input) => State.Tick++;
    public void Hud(HudLines hud) { }
    public void Inspect(JsonFields fields) { }
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();

    private static readonly PrimitiveAsset Ground = PrimitiveFactory.Plane("ink-ground", Fix64.Parse("12"), Fix64.Parse("12"));
    private static readonly PrimitiveAsset Sphere = PrimitiveFactory.Sphere("ink-sphere", Fix64.Parse("0.85"));
    private static readonly PrimitiveAsset Box = PrimitiveFactory.Box("ink-box", Fix64.Parse("1.35"), Fix64.Parse("1.35"), Fix64.Parse("1.35"));
    private static readonly ForwardMaterial Floor = Material("floor", new(.35f, .42f, .51f, 1), .9f);
    private static readonly ForwardMaterial Ink = Material("inkMrt", Vector4.One, .65f);

    private static ForwardMaterial Material(string id, Vector4 color, float roughness) =>
        new(id, color, 0, roughness, [255, 255, 255, 255], new string('0', 64), "GlslRasterMrt");

    public void Describe(SceneDraw draw)
    {
        Vector3 eye = new(3.2f, 2.6f, 5.5f), target = new(0, .8f, 0);
        var sun = Vector3.Normalize(new Vector3(-3, 5, 4));
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(.68f, draw.Aspect, .1f, 40f);
        projection.M22 = -projection.M22;
        draw.Camera = ForwardCamera.Create(eye, target, sun * 8, target) with
        {
            ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection,
            LightIntensity = 2.7f,
            Ambient = .32f
        };
        draw.Mesh("floor", Ground, Floor, Matrix4x4.Identity, castShadow: false);
        draw.Builder.AddMesh(Sphere.Mesh).AddMesh(Box.Mesh).AddMaterial(Ink);
        draw.Builder.AddInstance("sphere", Sphere.Id, Ink.Id, Matrix4x4.CreateTranslation(-1f, .85f, .15f), 0xe801);
        draw.Builder.AddInstance("box", Box.Id, Ink.Id,
            Matrix4x4.CreateRotationY(.49f) * Matrix4x4.CreateTranslation(.88f, .675f, -.12f), 0xe802);
    }
}
