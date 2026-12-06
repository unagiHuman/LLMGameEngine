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

    private static readonly ForwardMesh Box = ForwardGeometry.Cube("stone-box");
    private static readonly Vector3 Sun = Vector3.Normalize(new(1.2f, .85f, -.5f));
    private static readonly bool FixedDither = Environment.GetEnvironmentVariable("M2_FIXED_DITHER") == "1";
    private int renderFrame;

    public void Describe(SceneDraw draw)
    {
        Vector3 eye = new(0.2f, 1.8f, 8f), look = new(0f, 1.7f, -3f);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(.82f, draw.Aspect, .1f, 60f);
        projection.M22 = -projection.M22;
        draw.Camera = ForwardCamera.Create(eye, look, Sun * 10, Vector3.Zero) with
        {
            ViewProjection = Matrix4x4.CreateLookAt(eye, look, Vector3.UnitY) * projection,
            LightIntensity = 0, Ambient = 0
        };
        draw.ShadowsEnabled = false;
        draw.HemisphereLight(new(.26f, .39f, .58f), new(.23f, .18f, .14f), .45f);
        draw.DirectionalLight("sun", Sun, new(1f, .78f, .5f),
            ForwardLightShadow.DirectionalCascades([8f, 17f, 34f], mapSize: 1024, pcfRadius: 0), intensity: 2.4f);
        if (!FixedDither)
        {
            int phaseIndex = (State.Tick + renderFrame) & 4095;
            renderFrame = (renderFrame + 1) & 4095;
            draw.SetShaderValue("shaft-ray", "phase", phaseIndex * .6180339f % 1f);
        }

        draw.Builder.AddMesh(Box).AddOpaqueMaterial("stone", new(.22f, .21f, .19f, 1));
        uint id = 1;
        Slab("floor", new(15, .1f, 22), new(0, -.08f, -2), cast: false);
        Slab("roof", new(7, .25f, 12), new(-.6f, 4.15f, 0));
        Slab("left-wall", new(.24f, 4, 12), new(-4.1f, 2f, 0));
        for (int i = 0; i < 7; i++)
            Slab("slat-" + i, new(.45f, 4, .62f), new(3.1f, 2f, 5.2f - 1.7f * i));
        Slab("foreground", new(.75f, 2.7f, .65f), new(-1.15f, 1.35f, 3.5f));
        Slab("plinth", new(1.25f, .6f, 1.1f), new(.3f, .3f, -2.2f));

        void Slab(string name, Vector3 size, Vector3 position, bool cast = true) => draw.Builder.AddInstance(
            name, Box.Id, "stone", Matrix4x4.CreateScale(size) * Matrix4x4.CreateTranslation(position), id++,
            castShadow: cast, renderOrder: 0, receiveShadow: true);
    }
}
