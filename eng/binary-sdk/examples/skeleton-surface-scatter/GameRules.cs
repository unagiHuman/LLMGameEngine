using System.Numerics;
using Engine.Assets;
using Engine.Gameplay.Scene;
using Engine.Rendering;

public sealed class GameRules : IRetainedSceneRules, ISkeletonProductOptions
{
    private const int PatchCells = 32;
    private const int TerrainCells = 2 * PatchCells;
    private const int TriangleCount = 2 * TerrainCells * TerrainCells;
    private const int RockCount = 180;
    private const int PebbleCount = 20_000;
    private static readonly Vector3 Sun = Vector3.Normalize(new(-4, 5, 3));

    public sealed class StateData { }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();
    public IReadOnlyList<string> ViewNames => ["near"];
    public void Step(in Input input) { }
    public void Hud(HudLines hud) { }
    public void Inspect(JsonFields fields) { }
    public void Describe(SceneDraw draw)
    {
        SetupScene(draw);
        UpdateScene(draw);
    }

    public void SetupScene(SceneDraw draw)
    {
        var terrain = MakeTerrain();
        var rock = Stone("boulder", 1, new(1, .66f, .8f));
        var pebble = Stone("pebble", 0, new(1, .61f, .76f));
        var rocks = SurfaceScatter.Scatter(terrain, new(201, new(RockCount, 4_000, TriangleCount), Bounds(rock))
        {
            Count = RockCount, MinimumDistance = 1.1f, MinimumScale = .27f, MaximumScale = .76f,
            NormalAlignment = .95f, MaximumTiltRadians = .09f, MinimumEmbed = .22f, MaximumEmbed = .38f
        });
        var pebbles = ScatterPebbles(terrain, Bounds(pebble), rocks.Footprints);
        var tints = new Vector3[pebbles.Transforms.Length];
        for (int i = 0; i < tints.Length; i++)
        {
            float tone = (VegetationPlacement.Hash((uint)i) >> 8) * (1f / (1 << 24));
            tints[i] = Vector3.Lerp(new(.19f, .20f, .19f), new(.55f, .46f, .35f), tone);
        }

        draw.Builder.AddMesh(rock).AddMesh(pebble)
            .AddMaterial(Surface("stone", Vector4.One))
            .AddMaterial(Surface("pebble", Vector4.One))
            .AddMaterial(Surface("soil", new(.46f, .35f, .23f, 1)) with { VertexColors = true })
            .AddRetainedInstances(new("rocks", rock.Id, "stone", rocks.Transforms.Span, 10))
            .AddRetainedInstances(new("pebbles", pebble.Id, "pebble", pebbles.Transforms.Span, 1000, tints, castShadow: false));

        uint objectId = 1;
        for (int z = 0; z < TerrainCells; z += PatchCells)
        for (int x = 0; x < TerrainCells; x += PatchCells)
        {
            string id = $"ground-{x}-{z}";
            var patch = TerrainMeshBuilder.Patch(terrain, id, x, z, PatchCells);
            var colors = new Vector4[patch.Vertices.Length];
            for (int i = 0; i < colors.Length; i++)
                colors[i] = GroundColor(patch.Vertices[i].Position, rocks.Footprints.Span);
            draw.Builder.AddMesh(patch with { VertexColors = colors })
                .AddInstance(id, id, "soil", Matrix4x4.Identity, objectId++, castShadow: false);
        }

        draw.DirectionalLight("sun", Sun, new(1, .93f, .81f),
            ForwardLightShadow.Directional(Sun, new(0, 0, 1), 11, mapSize: 1024, filterRadius: 1), intensity: 2.15f);
        draw.HemisphereLight(new(.67f, .76f, .93f), new(.37f, .28f, .2f), .7f);
        draw.ShadowsEnabled = false; // The named sun supplies the shadow.
    }

    public void UpdateScene(SceneDraw draw)
    {
        var eye = new Vector3(1.0f, Height(1.0f, 4.6f) + 1.30f, 4.6f);
        var target = new Vector3(-.8f, Height(-.8f, 1.8f) + .12f, 1.8f);
        var lens = Matrix4x4.CreatePerspectiveFieldOfView(.86f, draw.Aspect, .075f, 55);
        lens.M22 = -lens.M22;
        draw.Camera = ForwardCamera.Create(eye, target, Sun * 10, Vector3.Zero) with
        {
            ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * lens,
            LightIntensity = 0,
            Ambient = 0
        };
    }

    private static SurfaceScatterResult ScatterPebbles(TerrainHeightfield terrain, SurfaceScatterObject bounds,
        ReadOnlyMemory<SurfaceScatterFootprint> rocks) =>
        SurfaceScatter.Scatter(terrain, new(127, new(PebbleCount, 100_000, TriangleCount), bounds)
        {
            Count = PebbleCount, MinimumDistance = .12f, MinimumScale = .035f, MaximumScale = .10f,
            NormalAlignment = .98f, MaximumTiltRadians = .10f, MinimumEmbed = .18f, MaximumEmbed = .34f,
            Mask = (point, _) =>
            {
                foreach (var rock in rocks.Span)
                {
                    float margin = rock.Radius + .12f;
                    if (PlanarDistanceSquared(point, rock.Position) < margin * margin) return false;
                }
                return true;
            }
        });

    private static Vector4 GroundColor(Vector3 point, ReadOnlySpan<SurfaceScatterFootprint> rocks)
    {
        float occlusion = 0;
        foreach (var rock in rocks)
        {
            float reach = rock.Radius * 1.5f;
            float weight = Math.Clamp(1 - PlanarDistanceSquared(point, rock.Position) / (reach * reach), 0, 1);
            occlusion = MathF.Max(occlusion, weight * weight);
        }
        float mottling = .80f + .09f * MathF.Sin(1.8f * point.X + .7f * point.Z)
            + .08f * MathF.Cos(2.5f * point.Z - 2.1f * point.X);
        return new(new Vector3(mottling * (1 - .55f * occlusion)), 1);
    }

    private static float PlanarDistanceSquared(Vector3 a, Vector3 b) =>
        Vector2.DistanceSquared(new(a.X, a.Z), new(b.X, b.Z));

    private static TerrainHeightfield MakeTerrain()
    {
        var heights = new int[(TerrainCells + 1) * (TerrainCells + 1)];
        for (int z = 0; z <= TerrainCells; z++)
        for (int x = 0; x <= TerrainCells; x++)
            heights[z * (TerrainCells + 1) + x] = (int)MathF.Round(1000 * Height(x * .5f - 16, z * .5f - 16));
        return new(TerrainCells + 1, TerrainCells + 1, -16_000, -16_000, 500, heights);
    }

    private static float Height(float x, float z) => .125f * x - .10f * z
        + .78f * MathF.Sin(.29f * x + .18f * z) + .24f * MathF.Cos(.68f * z - .24f * x);

    private static ForwardMesh Stone(string id, int detail, Vector3 dimensions) =>
        ForwardGeometry.MergeMeshes(id, [(PrimitiveFactory.Icosahedron(id, 1, detail).Mesh, Matrix4x4.CreateScale(dimensions))]);

    private static SurfaceScatterObject Bounds(ForwardMesh mesh)
    {
        float bottom = mesh.Vertices.Min(v => v.Position.Y);
        float top = mesh.Vertices.Max(v => v.Position.Y);
        float radius = mesh.Vertices.Max(v => new Vector2(v.Position.X, v.Position.Z).Length());
        return new(bottom, top - bottom, radius);
    }

    private static ForwardMaterial Surface(string id, Vector4 color) =>
        new(id, color, 0, .87f, [255, 255, 255, 255], new string('0', 64), nameof(GameRules));
}
