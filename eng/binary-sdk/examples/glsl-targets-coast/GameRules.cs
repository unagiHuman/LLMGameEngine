using System;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
#if !COAST_DIRECT
using Engine.Gameplay.Scene;

public sealed class GameRules
{
    public sealed class StateData { public long Frame { get; set; } }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    private bool replacedWaves;
    private bool movedSun;

    public void Step(in Input input) => State.Frame++;

    public void Describe(SceneDraw draw)
    {
        draw.Camera = CoastScene.Camera(draw.Aspect);
        CoastScene.Describe(draw.Builder);
        draw.SetMaterialShaderValue("waveHeight", CoastScene.WaveHeight);
        draw.SetShaderValue("foam", "phase", CoastScene.Phase(State.Frame));
        if (!replacedWaves && State.Frame >= CoastScene.WaveChange)
        {
            draw.SetDataTexture("waveField", CoastScene.Replacement());
            replacedWaves = true;
        }
        if (!movedSun && State.Frame >= CoastScene.SunChange)
        {
            draw.SetShaderValue("sky", "sunDirection", CoastScene.MovedSun);
            movedSun = true;
        }
    }

    public void Hud(HudLines hud) { }
    public void Inspect(JsonFields fields) => fields.Add("coastFrame", State.Frame);
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();
}
#endif

internal static class CoastScene
{
    internal const int Width = 1920, Height = 1080;
    internal const int FirstImage = 32, SecondImage = 95, LastImage = 192;
    internal const int WaveChange = 128, SunChange = 160;
    internal const float WaveHeight = .15f;
    internal static readonly Vector3 MovedSun = new(.46f, .30f, .85f);
    private static readonly Vector2 HalfExtent = new(5.65f, 3.86f);
    private static readonly ForwardMesh Terrain = Grid("beach", 112, 72, Bottom);
    private static readonly ForwardMesh Surface = JoinSurface(
        Grid("surf", 127, 63, (_, _) => (0, Vector3.UnitY), basinOnly: true),
        Grid("wet-sand", 112, 72, Bottom, 2f, .008f));

    internal static float Phase(long frame) => frame * (2.75f / 64f);

    internal static float[] Replacement()
    {
        const int width = 128, height = 64;
        var values = new float[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int pixel = (y * width + x) * 4;
            float phase = -10f * x / (width - 1) + 31f * y / (height - 1);
            values[pixel] = MathF.Sin(phase);
            values[pixel + 1] = MathF.Cos(phase);
            values[pixel + 2] = -.3f;
            values[pixel + 3] = 1f;
        }
        return values;
    }

    internal static ForwardCamera Camera(float aspect)
    {
        var eye = new Vector3(2.15f, 2.65f, 6.88f);
        var target = new Vector3(0, .10f, -.45f);
        var camera = ForwardCamera.Create(eye, target, new(-4, 6, 4), Vector3.Zero);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(.77f, aspect, .1f, 50);
        projection.M22 = -projection.M22;
        return camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection, Ambient = .55f };
    }

    internal static void Describe(RenderSceneBuilder scene)
    {
        scene.AddMesh(Terrain).AddMesh(Surface).AddMesh(ForwardGeometry.Cube("rock"))
            .AddOpaqueMaterial("sand", new(.70f, .49f, .27f, 1), roughness: .88f)
            .AddOpaqueMaterial("reef", new(.30f, .14f, .082f, 1), roughness: .75f)
            .AddOpaqueMaterial("rock", new(.29f, .25f, .20f, 1), roughness: .83f)
            .AddMaterial(Transparent("surf"))
            .AddInstance("beach", Terrain.Id, "sand", Matrix4x4.Identity, 1, false)
            .AddInstance("surf-and-wet-sand", Surface.Id, "surf", Matrix4x4.Identity, 2, false);
        Rock("reef-flat", "reef", new(-1.1f, -.67f, .9f), new(.86f, .17f, .26f), .38f, 4);
        Rock("reef-tip", "reef", new(-.61f, -.64f, .55f), new(.26f, .19f, .46f), .38f, 5);
        Rock("bank-rock", "rock", new(2.87f, .08f, -.64f), new(.46f, .33f, .41f), -.31f, 6);
        Rock("bank-pebble", "rock", new(3.36f, .04f, -.55f), new(.22f, .19f, .27f), .18f, 7);

        void Rock(string id, string material, Vector3 center, Vector3 halfSize, float angle, uint objectId)
            => scene.AddInstance(id, "rock", material, Matrix4x4.CreateScale(halfSize) * Matrix4x4.CreateRotationY(angle)
                * Matrix4x4.CreateTranslation(center), objectId, false);
    }

    // The skeleton binds one premultiplied author program. One ordered mesh contains both surfaces.
    private static ForwardMesh JoinSurface(ForwardMesh water, ForwardMesh sand)
    {
        var vertices = new ForwardVertex[water.Vertices.Length + sand.Vertices.Length];
        water.Vertices.CopyTo(vertices, 0);
        sand.Vertices.CopyTo(vertices, water.Vertices.Length);
        var indices = new uint[water.Indices.Length + sand.Indices.Length];
        water.Indices.CopyTo(indices, 0);
        for (int i = 0; i < sand.Indices.Length; i++)
            indices[water.Indices.Length + i] = (uint)water.Vertices.Length + sand.Indices[i];
        return new("coast-surface", vertices, indices, Hash("coast-surface"), "Water and wet sand");
    }

    private static ForwardMaterial Transparent(string id)
        => new(id, Vector4.One, 0, .4f, [255, 255, 255, 255], Hash(id), "GLSL coast")
        { Blend = ForwardMaterialBlend.Premultiplied };

    private static (float Height, Vector3 Normal) Bottom(float x, float z)
    {
        float radius = RadiusSquared(x, z);
        float height = 1.43f * (radius - 1f);
        float slope = 1f;
        if (height > 0)
        {
            slope = MathF.Exp(-height * 2.2f);
            height = (1 - slope) / 2.2f;
        }
        float ripple = .019f * MathF.Sin(2.4f * x) * MathF.Sin(3.2f * z);
        float dx = slope * 2.86f * x / (4.38f * 4.38f) + .0456f * MathF.Cos(2.4f * x) * MathF.Sin(3.2f * z);
        float dz = slope * 2.86f * z / (2.78f * 2.78f) + .0608f * MathF.Sin(2.4f * x) * MathF.Cos(3.2f * z);
        return (height + ripple, Vector3.Normalize(new(-dx, 1, -dz)));
    }

    private static float RadiusSquared(float x, float z)
        => x * x / (4.38f * 4.38f) + z * z / (2.78f * 2.78f);

    private static ForwardMesh Grid(string id, int columns, int rows, Func<float, float, (float Height, Vector3 Normal)> surface,
        float uvOffset = 0, float heightOffset = 0, bool basinOnly = false)
    {
        int stride = columns + 1;
        var vertices = new ForwardVertex[stride * (rows + 1)];
        var indices = new uint[columns * rows * 6];
        int index = 0;
        for (int z = 0; z <= rows; z++)
        for (int x = 0; x <= columns; x++)
        {
            Vector2 uv = new((float)x / columns, (float)z / rows);
            Vector2 p = (2 * uv - Vector2.One) * HalfExtent;
            // Extend the dry foreground to the bottom of the fixed view.
            if (!basinOnly) p.Y += 8f * MathF.Max(0, p.Y - 3.55f);
            var (height, normal) = surface(p.X, p.Y);
            vertices[z * stride + x] = new(new(p.X, height + heightOffset, p.Y), normal, uv + new Vector2(uvOffset, 0));
            if (x == columns || z == rows || basinOnly && RadiusSquared(p.X, p.Y) > 1.23f) continue;

            uint a = (uint)(z * stride + x), b = a + (uint)stride;
            int i = index;
            index += 6;
            indices[i] = a;
            indices[i + 1] = b;
            indices[i + 2] = a + 1;
            indices[i + 3] = a + 1;
            indices[i + 4] = b;
            indices[i + 5] = b + 1;
        }
        return new(id, vertices, indices[..index], Hash(id), "GLSL coast grid");
    }

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
