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
    public void Inspect(JsonFields fields) => fields.Add("streamTick", State.Tick);
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();

    private static readonly Vector3 Sun = Vector3.Normalize(new Vector3(-4, 7, 3));
    private static readonly RetainedForwardMesh Bank = new(ForwardGeometry.Cube("bank-mesh"));
    private static readonly RetainedForwardMesh Ground = new(Plane("bed", 12, 9, -.59f, 0));
    private static readonly RetainedForwardMesh Upstream = new(Plane("upper-mesh", 5, 2.8f, .3f, -2.5f));
    private static readonly RetainedForwardMesh Downstream = new(Plane("lower-mesh", 5, 2.8f, 0, 2.5f));
    private static readonly PrimitiveAsset Rock = PrimitiveFactory.Icosahedron("rock-mesh", 1, 1);
    private static readonly PrimitiveAsset Leaf = PrimitiveFactory.Plane("leaf-mesh", Fix64.Parse("1.8"), Fix64.Parse("1.2"));
    private static readonly ForwardMaterial GroundMaterial = Material("ground", new(.36f, .24f, .13f, 1), .9f);
    private static readonly ForwardMaterial RockMaterial = Material("rock", new(.31f, .36f, .41f, 1), .45f);
    private static readonly ForwardMaterial LeafMaterial = Material("leaf", new(.18f, .42f, .10f, 1), .8f);
    private static readonly ForwardMaterial FarLeafMaterial = LeafMaterial with { Id = "leafFar" };
    private static readonly ForwardMaterial SprayMaterial = Material("spray", Vector4.One, .75f);
    private static readonly ForwardMaterial UpperWater = Material("upper", Vector4.One, .2f);
    private static readonly ForwardMaterial LowerWater = Material("lower", Vector4.One, .2f);
    private static readonly RenderPlanarReflection UpperPlane = new(700, new(0, .3f, 0), Vector3.UnitY, .002f);
    private static readonly RenderPlanarReflection LowerPlane = new(701, Vector3.Zero, Vector3.UnitY, .002f);

    public void Describe(SceneDraw draw)
    {
        var view = draw.CaptureView;
        float angle = int.TryParse(view, out int index) ? (index - 5) * .16f : view switch
        {
            "move1" => .03f, "move2" => .23f, "move3" => .43f, "move4" => .63f, _ => 0
        };
        bool near = view is "near" || view.StartsWith("move", StringComparison.Ordinal);
        bool reloadProof = view == "reload-proof";
        Vector3 eye = near ? new(2.2f + angle, .92f + .18f * angle, 2.5f + 1.4f * angle) : new(5.4f * MathF.Sin(angle), 3.3f, 6.4f * MathF.Cos(angle));
        var target = near ? new Vector3(.1f, .05f, 0) : new Vector3(-.4f, 0, 0);
        if (reloadProof)
        {
            // Frame a static rock tightly so changing foam history cannot affect the reload comparison.
            eye = new(2.3f, .26f, -.2f);
            target = new(1.6f, .12f, -.87f);
        }
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(reloadProof ? .36f : .84f, draw.Aspect, .1f, 45);
        projection.M22 = -projection.M22;
        draw.Camera = ForwardCamera.Create(eye, target, Sun * 8, Vector3.Zero) with
        {
            ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection,
            LightIntensity = 0,
            Ambient = 0
        };

        draw.DirectionalLight("sun", Sun, new(1, .89f, .72f),
            ForwardLightShadow.Directional(Sun, Vector3.Zero, 8, mapSize: 1024, normalBias: .012f, filterRadius: 2), intensity: 3);
        draw.HemisphereLight(new(.41f, .59f, .88f), new(.44f, .30f, .19f), .65f);
        draw.Builder.AddRetainedMesh(Ground).AddMaterial(GroundMaterial)
            .AddInstance("stream-bed", "bed", "ground", Matrix4x4.Identity, 500, castShadow: false);
        draw.Builder.AddRetainedMesh(Bank)
            .AddInstance("back-bank", "bank-mesh", "ground", Matrix4x4.CreateScale(6,.51f,.725f) * Matrix4x4.CreateTranslation(0,-.06f,-2.16f), 502, false)
            .AddInstance("front-bank", "bank-mesh", "ground", Matrix4x4.CreateScale(6,.26f,.85f) * Matrix4x4.CreateTranslation(0,-.29f,2.25f), 503, false)
            .AddInstance("ledge", "bank-mesh", "ground", Matrix4x4.CreateScale(2.46f,.33f,1.4f) * Matrix4x4.CreateTranslation(-2.47f,-.235f,0), 504, false);
        draw.Builder.AddMesh(Rock.Mesh).AddMaterial(RockMaterial)
            .AddInstance("rock-large", Rock.Id, "rock",
                Matrix4x4.CreateScale(.69f, .62f, .56f) * Matrix4x4.CreateTranslation(-1.2f, .51f, -.49f), 505)
            .AddInstance("rock-lower", Rock.Id, "rock",
                Matrix4x4.CreateScale(.54f) * Matrix4x4.CreateTranslation(1.6f, .06f, -.87f), 506)
            .AddInstance("rock-front", Rock.Id, "rock",
                Matrix4x4.CreateScale(.48f) * Matrix4x4.CreateTranslation(-.7f, .33f, 1.14f), 507);
        draw.Cylinder("alder-left", new(-1.55f, .97f, -1.88f), .075f, .10f, 1.2f, new(.21f, .11f, .05f, 1));
        draw.Cylinder("alder-right", new(1.28f, .92f, -1.98f), .073f, .09f, 1.1f, new(.19f, .10f, .045f, 1));
        DrawFoliage(draw);
        draw.ShadowsEnabled = false; // The named scene sun owns the shadow map.

        draw.Builder.AddRetainedMesh(Upstream).AddRetainedMesh(Downstream)
            .AddMaterial(UpperWater).AddMaterial(LowerWater)
            .AddInstance("upstream", "upper-mesh", "upper", Matrix4x4.Identity, 700, castShadow: false)
            .AddInstance("downstream", "lower-mesh", "lower", Matrix4x4.Identity, 701, castShadow: false);
        if (!reloadProof) DrawSpray(draw);
        var upper = RenderPlanarReflector.View("upper-reflection", UpperPlane, RenderViewExtent.Fixed(806, 454)) with { Layers = 1 };
        var lower = RenderPlanarReflector.View("lower-reflection", LowerPlane, RenderViewExtent.Fixed(806, 454)) with { Layers = 1 };
        RenderViewInstanceLayers[] translucentLayers = reloadProof ? [new(700, 2), new(701, 2)] : [new(700, 2), new(701, 2), new(702, 2)];
        draw.Views = new RenderViews([upper, lower], [new("upper", "reflectionFeed", upper.Id),
            new("lower", "reflectionFeed", lower.Id)], translucentLayers);
        ProjectWater("upper", UpperPlane);
        ProjectWater("lower", LowerPlane);
        float seconds = State.Tick / 64f;
        draw.SetShaderValue("foam-advection", "seconds", seconds);
        draw.SetShaderValue("caustic-pattern", "seconds", seconds);

        void ProjectWater(string id, RenderPlanarReflection plane)
        {
            var m = RenderPlanarReflector.TextureProjection(draw.Camera, plane);
            draw.SetMaterialShaderValue(id, "projectX", new Vector4(m.M11, m.M21, m.M31, m.M41));
            draw.SetMaterialShaderValue(id, "projectY", new Vector4(m.M12, m.M22, m.M32, m.M42));
            draw.SetMaterialShaderValue(id, "projectW", new Vector4(m.M14, m.M24, m.M34, m.M44));
        }
    }

    private void DrawFoliage(SceneDraw draw)
    {
        float distance = Vector3.Distance(draw.Camera.Eye, new Vector3(0, 1.45f, -1.9f));
        float fade = Math.Clamp((distance - 4.3f) / 2.2f, 0, 1);
        draw.SetMaterialShaderValue("leaf", "lodFade", fade);
        draw.SetMaterialShaderValue("leafFar", "lodFade", fade);
        float wind = MathF.Sin(State.Tick * .085f) * .18f;
        draw.Builder.AddMesh(Leaf.Mesh);
        var left = Matrix4x4.CreateRotationX(.36f + wind) * Matrix4x4.CreateTranslation(-1.55f, 1.52f, -1.88f);
        var right = Matrix4x4.CreateRotationX(.45f - wind) * Matrix4x4.CreateTranslation(1.28f, 1.41f, -1.98f);
        if (fade < 1)
        {
            draw.Builder.AddMaterial(LeafMaterial)
                .AddInstance("leaf-left-near", Leaf.Id, "leaf", left, 520)
                .AddInstance("leaf-right-near", Leaf.Id, "leaf", right, 521)
                .AddInstance("leaf-left-cross", Leaf.Id, "leaf",
                    Matrix4x4.CreateScale(.84f) * Matrix4x4.CreateRotationX(.93f) * left, 522)
                .AddInstance("leaf-right-cross", Leaf.Id, "leaf",
                    Matrix4x4.CreateScale(.84f) * Matrix4x4.CreateRotationX(-.93f) * right, 523);
        }
        if (fade > 0)
        {
            draw.Builder.AddMaterial(FarLeafMaterial)
                .AddInstance("leaf-left-far", Leaf.Id, "leafFar", left, 524)
                .AddInstance("leaf-right-far", Leaf.Id, "leafFar", right, 525);
        }
    }

    private void DrawSpray(SceneDraw draw)
    {
        const int droplets = 18, mist = 8, drifting = 10;
        float seconds = State.Tick / 64f;
        var particles = new List<(Vector3 Center, Vector2 Size)>(droplets + mist + drifting);
        for (int i = 0; i < droplets; i++)
        {
            float age = (seconds * 2.8f + i * .618f) % 1;
            float z = 2.5f * ((i * .713f) % 1 - .5f);
            particles.Add((new(.08f + .42f * age, .047f + .52f * age * (1 - age), z + .17f * age),
                new Vector2(.035f, .066f) * (1 - .59f * age)));
        }
        for (int i = 0; i < mist; i++)
        {
            float age = (seconds * .82f + i * .517f) % 1;
            float z = 2.2f * ((i * .721f) % 1 - .5f);
            particles.Add((new(.15f + .46f * age, .14f + .36f * age, z - .16f * age),
                new Vector2(.24f, .13f) * (.6f + age)));
        }
        for (int i = 0; i < drifting; i++)
        {
            float age = (seconds * .17f + i * .417f) % 1;
            float z = 2.3f * ((i * .247f) % 1 - .5f);
            particles.Add((new(.6f + 4.05f * age, .027f, z + .12f * MathF.Sin(7 * age)), new(.045f, .035f)));
        }
        particles.Sort((a, b) => Vector3.DistanceSquared(b.Center, draw.Camera.Eye)
            .CompareTo(Vector3.DistanceSquared(a.Center, draw.Camera.Eye)));
        var vertices = new List<ForwardVertex>(4 * particles.Count);
        var indices = new List<uint>(6 * particles.Count);
        foreach (var (center, size) in particles)
        {
            if (Vector4.Transform(new Vector4(center, 1), draw.Camera.ViewProjection).W <= .15f) continue;
            var sprite = ForwardGeometry.Sprite("sprite-quad", draw.Camera, center, size);
            uint index = (uint)vertices.Count;
            vertices.AddRange(sprite.Vertices);
            foreach (uint offset in sprite.Indices) indices.Add(index + offset);
        }
        var points = vertices.ToArray();
        var triangles = indices.ToArray();
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        hash.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(points.AsSpan()));
        hash.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(triangles.AsSpan()));
        var mesh = new ForwardMesh("spray-mesh", points, triangles, Convert.ToHexStringLower(hash.GetHashAndReset()), nameof(DrawSpray));
        draw.Builder.AddMesh(mesh).AddMaterial(SprayMaterial)
            .AddInstance("spray", mesh.Id, "spray", Matrix4x4.Identity, 702, castShadow: false);
    }

    private static ForwardMesh Plane(string id, float width, float depth, float y, float x)
    {
        var mesh = PrimitiveFactory.Plane(id, Fix64.Parse(width.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            Fix64.Parse(depth.ToString(System.Globalization.CultureInfo.InvariantCulture))).Mesh;
        return mesh with
        {
            Vertices = Array.ConvertAll(mesh.Vertices, v => v with { Position = v.Position + new Vector3(x, y, 0) })
        };
    }

    private static ForwardMaterial Material(string id, Vector4 color, float roughness)
        => new(id, color, 0, roughness, [255, 255, 255, 255], new string('0', 64), nameof(GameRules));
}
