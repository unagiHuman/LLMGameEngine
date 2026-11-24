using System.Numerics;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay.Scene;
using Engine.Rendering;

public sealed class GameRules
{
    public sealed class StateData { public double ModelSeconds { get; set; } }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public void Step(in Input input)
    {
        if (input.Primary) State.ModelSeconds += 1.0 / 64.0;
        if (input.ResetPressed) State.ModelSeconds = 0;
    }

    public void Describe(SceneDraw draw)
    {
        var studio = draw.Assets.Hdr("studio.hdr");
        draw.Environment = new(studio, Intensity: 1.00f, WorldToEnvironmentYaw: .25f);
        draw.EnvironmentBackground = new(studio.SpecularCube, Blurriness: .22f, Intensity: .34f, WorldToEnvironmentYaw: .25f);
        var eye = draw.CaptureView == "near" ? new Vector3(1.1f, 1.65f, 3.25f) : new Vector3(4.1f, 2.9f, 7.4f);
        var aim = draw.CaptureView == "near" ? new Vector3(-.85f, .78f, 0) : new Vector3(0, .88f, 0);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, draw.Aspect, .1f, 100);
        projection.M22 = -projection.M22;
        draw.Camera = ForwardCamera.Create(eye, aim, new(-2, 5, 4), Vector3.Zero) with
        {
            ViewProjection = Matrix4x4.CreateLookAt(eye, aim, Vector3.UnitY) * projection,
            LightIntensity = 1.9f,
            Ambient = .06f
        };
        draw.Plane("studioFloor", 14, 14, color: new(.22f, .21f, .19f, 1));

        var orb = PrimitiveFactory.Sphere("mappedOrb", Fix64.Parse("0.82"), 48, 32).Mesh;
        var texture = draw.Assets.Image("pattern.png");
        draw.Builder.AddMesh(orb).AddMaterial(new ForwardMaterial("mapped", Vector4.One, .55f, .28f,
            [255, 255, 255, 255], texture.ContentSha256, "GameRules.Describe")
        {
            BaseTexture = texture,
            PbrMaps = new()
            {
                MetallicRoughness = new(draw.Assets.Image("roughness.png", TextureColorSpace.Data)),
                BaseTransform = new(Vector2.Zero, new(3, 2))
            }
        }).AddInstance("mapped", orb.Id, "mapped", Matrix4x4.CreateTranslation(-1.75f, .85f, 0), 10, false);

        var model = draw.Assets.Gltf("model.glb");
        model.Declare(draw.Builder, "model", Matrix4x4.CreateTranslation(0, .02f, 0), 20,
            model.Animations.Count == 0 ? null : 0, State.ModelSeconds);

        draw.Sphere("litBands", new(1.75f, .82f, 0), .8f);
    }

    public void Hud(HudLines hud) { }
    public void Inspect(JsonFields fields) => fields.Add("modelSeconds", State.ModelSeconds);
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();
}
