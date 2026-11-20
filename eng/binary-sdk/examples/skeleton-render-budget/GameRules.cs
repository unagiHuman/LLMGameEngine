using System;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Gameplay.Scene;
using Engine.Rendering;

// One terrain mesh above the Standard limit of 65,536 vertices and 196,608 indices. PostModule declares
// ISkeletonRenderBudget, so SceneDraw.Builder already carries that policy and the author pipeline matches it.
// Without the declaration, AddMesh rejects this mesh with MESH_SHAPE.
public sealed class GameRules
{
    public sealed class StateData { public long Frame { get; set; } }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }

    public void Step(in Input input) => State.Frame++;

    public void Describe(SceneDraw draw)
    {
        draw.Camera = BudgetTerrain.Camera(draw.Aspect);
        draw.Builder.AddMesh(BudgetTerrain.Mesh)
            .AddOpaqueMaterial("terrain", new(.5f, .5f, .5f, 1), roughness: .9f)
            .AddInstance("terrain", BudgetTerrain.Mesh.Id, "terrain", Matrix4x4.Identity, 1, false);
    }

    public void Hud(HudLines hud) => hud.Add("Terrain vertices " + BudgetTerrain.Mesh.Vertices.Length + " with ISkeletonRenderBudget");
    public void Inspect(JsonFields fields) => fields.Add("terrainVertices", BudgetTerrain.Mesh.Vertices.Length);
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();
}

internal static class BudgetTerrain
{
    private const int Cells = 300;
    private const float HalfExtent = 6f;
    internal static readonly ForwardMesh Mesh = Grid();

    internal static ForwardCamera Camera(float aspect)
    {
        var eye = new Vector3(0, 5.2f, 9.4f);
        var target = new Vector3(0, -.2f, -.6f);
        var camera = ForwardCamera.Create(eye, target, new(-4, 7, 3), Vector3.Zero);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(.8f, aspect, .1f, 60);
        projection.M22 = -projection.M22;
        return camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection, Ambient = .5f };
    }

    private static float Height(float x, float z) => .55f * MathF.Sin(.9f * x) * MathF.Cos(.7f * z) + .25f * MathF.Sin(1.7f * x + 1.1f * z);

    private static ForwardMesh Grid()
    {
        int stride = Cells + 1;
        var vertices = new ForwardVertex[stride * stride];
        var indices = new uint[Cells * Cells * 6];
        int index = 0;
        for (int z = 0; z <= Cells; z++)
        for (int x = 0; x <= Cells; x++)
        {
            Vector2 uv = new((float)x / Cells, (float)z / Cells);
            Vector2 p = (2 * uv - Vector2.One) * HalfExtent;
            const float e = .01f;
            float h = Height(p.X, p.Y);
            float dx = (Height(p.X + e, p.Y) - Height(p.X - e, p.Y)) / (2 * e);
            float dz = (Height(p.X, p.Y + e) - Height(p.X, p.Y - e)) / (2 * e);
            vertices[z * stride + x] = new(new(p.X, h, p.Y), Vector3.Normalize(new(-dx, 1, -dz)), uv);
            if (x == Cells || z == Cells) continue;
            uint a = (uint)(z * stride + x), b = a + (uint)stride;
            indices[index++] = a; indices[index++] = b; indices[index++] = a + 1;
            indices[index++] = a + 1; indices[index++] = b; indices[index++] = b + 1;
        }
        return new("terrain", vertices, indices, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("budget-terrain"))), "Budget terrain grid");
    }
}
