using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Samples.LanternTrail;

internal static class TrailGeometry
{
    internal static ForwardMesh Box()
    {
        var v = new List<ForwardVertex>(); var indices = new List<uint>();
        foreach (var n in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ })
        {
            var u = Math.Abs(n.Y) > .5f ? Vector3.UnitX : Vector3.Normalize(Vector3.Cross(Vector3.UnitY, n));
            var w = Vector3.Cross(n, u); uint start = (uint)v.Count;
            foreach (var uv in new[] { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(1, 1), new Vector2(-1, 1) })
                v.Add(new((n + u * uv.X + w * uv.Y) * .5f, n, (uv + Vector2.One) * .5f));
            indices.AddRange([start, start + 1, start + 2, start, start + 2, start + 3]);
        }
        return Mesh("box", v, indices);
    }
    internal static ForwardMesh Round(string id, int sides, bool crystal = false)
    {
        var v = new List<ForwardVertex>(); var indices = new List<uint>();
        // Closed, bevelled radial solid. Flat facets suit the miniature scene and keep real silhouette detail.
        float[] heights = crystal ? [-.6f, -.26f, .3f, .8f] : [-.5f, -.42f, .34f, .5f];
        float[] radii = crystal ? [.02f, .42f, .36f, .01f] : [.37f, .5f, .5f, .34f];
        for (int ring = 0; ring < 3; ring++) for (int i = 0; i < sides; i++)
        {
            Vector3 Point(int r, int side) { float a = side * MathF.Tau / sides; return new(MathF.Cos(a) * radii[r], heights[r], MathF.Sin(a) * radii[r]); }
            var a = Point(ring, i); var b = Point(ring, i + 1); var c = Point(ring + 1, i + 1); var d = Point(ring + 1, i);
            var n = Vector3.Normalize(Vector3.Cross(c - a, b - a)); uint start = (uint)v.Count;
            foreach (var p in new[] { a, d, c, b }) v.Add(new(p, n, Vector2.Zero));
            indices.AddRange([start, start + 1, start + 2, start, start + 2, start + 3]);
        }
        for (int end = 0; end < 2; end++) for (int i = 0; i < sides; i++)
        {
            int r = end == 0 ? 0 : 3; var n = end == 0 ? -Vector3.UnitY : Vector3.UnitY;
            float a = i * MathF.Tau / sides, b = (i + 1) * MathF.Tau / sides; uint start = (uint)v.Count;
            var p = new Vector3(MathF.Cos(a) * radii[r], heights[r], MathF.Sin(a) * radii[r]);
            var q = new Vector3(MathF.Cos(b) * radii[r], heights[r], MathF.Sin(b) * radii[r]);
            foreach (var point in end == 0 ? new[] { new Vector3(0, heights[r], 0), p, q } : new[] { new Vector3(0, heights[r], 0), q, p }) v.Add(new(point, n, Vector2.Zero));
            indices.AddRange([start, start + 1, start + 2]);
        }
        return Mesh(id, v, indices);
    }
    private static ForwardMesh Mesh(string id, List<ForwardVertex> vertices, List<uint> indices)
    {
        var array = vertices.ToArray(); var hash = Convert.ToHexStringLower(SHA256.HashData(MemoryMarshal.AsBytes(array.AsSpan())));
        return new(id, array, indices.ToArray(), hash, "Samples.LanternTrail.TrailGeometry." + id);
    }
}
