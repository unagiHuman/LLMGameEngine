using System.Numerics;
using Engine.Gameplay.Scene;
using Engine.Rendering;

public sealed class GameRules
{
    public sealed class StateData { public int Tick { get; set; } }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();
    public void Step(in Input input) => State.Tick++;
    public void Hud(HudLines hud) { }
    public void Inspect(JsonFields fields) { }

    private const float NearClip = .1f;
    private static readonly ForwardMesh Box = ForwardGeometry.Cube("stone-box");
    private static readonly Vector3 Sun = Vector3.Normalize(new(1.2f, .72f, -.42f));
    private static readonly bool FixedDither = Environment.GetEnvironmentVariable("M2_FIXED_DITHER") == "1";
    private int renderFrame;

    public void Describe(SceneDraw draw)
    {
        Vector3 eye = new(-1.65f, 1.8f, 8f), look = new(1.1f, 1.85f, -5.5f);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(.82f, draw.Aspect, NearClip, 60f);
        projection.M22 = -projection.M22;
        draw.Camera = ForwardCamera.Create(eye, look, Sun * 10, Vector3.Zero) with
        {
            ViewProjection = Matrix4x4.CreateLookAt(eye, look, Vector3.UnitY) * projection,
            LightIntensity = 0, Ambient = 0
        };
        draw.ShadowsEnabled = false;
        draw.HemisphereLight(new(.25f, .37f, .57f), new(.20f, .16f, .14f), .55f);
        draw.DirectionalLight("sun", Sun, new(1f, .82f, .60f),
            ForwardLightShadow.DirectionalCascades([8f, 17f, 34f], mapSize: FixedDither ? 1024 : 2048,
                nearDepth: NearClip, pcfRadius: FixedDither ? 0 : 1), intensity: 1.55f);
        if (!FixedDither)
        {
            int phaseIndex = (State.Tick + renderFrame) & 4095;
            renderFrame = (renderFrame + 1) & 4095;
            draw.SetShaderValue("shaft-ray", "phase", phaseIndex * .6180339f % 1f);
        }

        draw.Builder.AddMesh(Box).AddOpaqueMaterial("stone", new(.22f, .21f, .19f, 1));
        uint id = 1;
        Slab("floor", new(15, .1f, 24), new(0, -.08f, 0), cast: false);
        Slab("roof", new(7.7f, .25f, 18), new(-.4f, 4.15f, 0));
        Slab("left-wall", new(.24f, 4.1f, 18), new(-4.1f, 2.05f, 0));
        Slab("back-wall", new(7.6f, 4.1f, .3f), new(-.4f, 2.05f, -8.85f));
        Slab("front-wall", new(7.6f, 4.1f, .3f), new(-.4f, 2.05f, 8.85f));

        // The sill, lintel and piers leave seven high openings in the sunward wall.
        Slab("sill", new(.4f, 1.15f, 18), new(3.25f, .575f, 0));
        Slab("lintel", new(.4f, .85f, 18), new(3.25f, 3.675f, 0));
        for (int i = 0; i < 8; i++)
            Slab("pier-" + i, new(.52f, 4.1f, 1.48f), new(3.25f, 2.05f, -8.4f + 2.4f * i));

        Slab("foreground", new(.62f, 4.05f, .66f), new(-2.6f, 2.025f, 3.9f));
        Slab("plinth", new(1.45f, .63f, 1.0f), new(.05f, .315f, -.7f));

        void Slab(string name, Vector3 size, Vector3 position, bool cast = true) => draw.Builder.AddInstance(
            name, Box.Id, "stone", Matrix4x4.CreateScale(size * .5f) * Matrix4x4.CreateTranslation(position), id++,
            castShadow: cast, renderOrder: 0, receiveShadow: true);
    }
}
