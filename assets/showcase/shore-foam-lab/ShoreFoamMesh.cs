using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Samples.ShoreFoamLab;

/// <summary>
/// An indexed, closed foam volume extracted from one evolving material field.
/// Every drainage opening is an actual hole with a six-ring rounded inner wall;
/// there is no alpha cutout or independent bump texture. Vertex identities may
/// change when a neck breaks, so FixedTopologyMotion deliberately stays false.
/// </summary>
internal static class ShoreFoamMesh
{
    // Allocate the geometry budget along the complete authored 16 m shore.
    // The front-relative chart keeps fine rows at the contact edge everywhere;
    // its spacing never depends on a camera or the current capture rectangle.
    internal const int CellsX = 320, CellsZ = 24;
    // The one premultiplied owner also contains the (CellsX+1)x13 water sheet.
    internal const int MaximumVertices = 65536 - (CellsX + 1) * 13;
    internal const int MaximumIndices = 196608 - CellsX * 12 * 6;
    internal readonly record struct MeshEvidence(int Vertices, int Indices,
        int TopTriangles, int BoundarySegments, int OpenBoundaryEdges,
        float MinimumThickness, float MaximumThickness, float ProjectedArea,
        int GuideDensitySamples, float Clock);
    internal static MeshEvidence LastEvidence { get; private set; }

    private static readonly object Gate = new();
    private static readonly Builder Reusable = new();
    internal static ForwardMesh Create(float clock, string id = "shore-foam")
    {
        lock (Gate)
        {
            var state = ShoreFoamModel.Evaluate(clock);
            var mesh = Reusable.Build(state, id);
            LastEvidence = Reusable.Evidence;
            return mesh;
        }
    }

    private sealed class Builder
    {
        private const int NodesX = CellsX + 1, NodesZ = CellsZ + 1;
        private const float StepX = (ShoreFoamModel.MaximumX - ShoreFoamModel.MinimumX) / CellsX;
        private const ulong EdgeBit = 1UL << 63;
        private readonly float[] distances = new float[NodesX * NodesZ];
        private readonly Vector2[] grid = new Vector2[NodesX * NodesZ];
        private readonly List<ForwardVertex> vertices = new(48000);
        private readonly List<uint> indices = new(150000);
        private readonly List<Vector3> normals = new(48000);
        private readonly Dictionary<(ulong Key, int Ring), uint> vertexMap = new(48000);
        private readonly Dictionary<ulong, BoundaryPoint> boundaryPoints = new(4096);
        private readonly Dictionary<ulong, ClipPoint> intersections = new(4096);
        private readonly List<(ulong A, ulong B)> boundary = new(4096);
        private readonly Dictionary<ulong, int> boundaryDegrees = new(4096);
        private ShoreFoamState state = null!;
        private int topTriangles;
        private float projectedArea, minThickness, maxThickness;
        internal MeshEvidence Evidence { get; private set; }

        private readonly record struct ClipPoint(ulong Key, Vector2 Xz, float Value, bool Contour);
        private readonly record struct BoundaryPoint(Vector2 Xz, Vector2 Outward, float Seat, float Height, float Density, float Width, bool FineRim);

        internal ForwardMesh Build(ShoreFoamState current, string id)
        {
            state = current;
            vertices.Clear(); indices.Clear(); normals.Clear(); vertexMap.Clear();
            boundaryPoints.Clear(); boundary.Clear(); boundaryDegrees.Clear(); intersections.Clear();
            topTriangles = 0; projectedArea = 0; minThickness = float.PositiveInfinity; maxThickness = 0;
            for (int x = 0; x < NodesX; x++)
            {
                float px = ShoreFoamModel.MinimumX + StepX * x;
                float currentFront = ShoreFoamModel.Front(px, state.Clock), birthFront = ShoreFoamModel.Front(px, 3f);
                for (int z = 0; z < NodesZ; z++)
                {
                    int index = z * NodesX + x;
                    Vector2 p = FrontGrid(px, z, currentFront, state.TailDepth);
                    grid[index] = p;
                    distances[index] = ShoreFoamModel.SignedDistance(state, p.X, p.Y, currentFront, birthFront);
                }
            }
            for (int z = 0; z < CellsZ; z++)
                for (int x = 0; x < CellsX; x++)
                {
                    int a = z * NodesX + x, b = a + NodesX, c = b + 1, d = a + 1;
                    ClipTriangle(a, b, c);
                    ClipTriangle(a, c, d);
                }
            foreach (var edge in boundary) AddRoundedWall(edge.A, edge.B);
            int open = 0;
            foreach (int degree in boundaryDegrees.Values) if (degree != 2) open++;
            if (vertices.Count == 0)
            {
                // The engine requires a mesh even before the foam event. This
                // single nondegenerate triangle is buried under the bounded sand.
                vertices.Add(new(new(-.001f, -3, 0), Vector3.UnitY, Vector2.Zero));
                vertices.Add(new(new(0, -3, .001f), Vector3.UnitY, Vector2.Zero));
                vertices.Add(new(new(.001f, -3, 0), Vector3.UnitY, Vector2.Zero));
                indices.AddRange([0, 1, 2]);
            }
            else
            {
                for (int i = 0; i < vertices.Count; i++)
                {
                    var value = vertices[i]; var n = normals[i];
                    float length = n.LengthSquared();
                    value.Normal = float.IsFinite(length) && length > 1e-14f
                        ? n / MathF.Sqrt(length) : Vector3.UnitY;
                    vertices[i] = value;
                }
            }
            if (vertices.Count > MaximumVertices || indices.Count > MaximumIndices)
                throw new InvalidOperationException($"SHORE_FOAM_MESH_BUDGET {vertices.Count}/{indices.Count}");
            ForwardVertex[] v = vertices.ToArray(); uint[] ix = indices.ToArray();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(MemoryMarshal.AsBytes(v.AsSpan()));
            hash.AppendData(MemoryMarshal.AsBytes(ix.AsSpan()));
            var mesh = new ForwardMesh(id, v, ix, Convert.ToHexStringLower(hash.GetHashAndReset()),
                "ShoreFoamMesh/closed-material-contour-v1");
            mesh.Validate();
            Evidence = new(v.Length, ix.Length, topTriangles, boundary.Count, open,
                float.IsFinite(minThickness) ? minThickness : 0, maxThickness, projectedArea,
                topTriangles > 0 ? FoamReferenceGuide.Width * FoamReferenceGuide.Height : 0, state.Clock);
            return mesh;
        }

        private void ClipTriangle(int a, int b, int c)
        {
            ClipPoint pa = Node(a), pb = Node(b), pc = Node(c);
            if (pa.Value <= 0 && pb.Value <= 0 && pc.Value <= 0) return;
            Span<ClipPoint> input = stackalloc ClipPoint[3] { pa, pb, pc };
            Span<ClipPoint> polygon = stackalloc ClipPoint[4]; int count = 0;
            for (int i = 0; i < 3; i++)
            {
                ClipPoint start = input[i], end = input[(i + 1) % 3];
                bool inside = start.Value > 0, nextInside = end.Value > 0;
                if (inside) polygon[count++] = start;
                if (inside != nextInside) polygon[count++] = Intersection(start, end);
            }
            if (count < 3) return;
            Span<uint> top = stackalloc uint[4], bottom = stackalloc uint[4];
            for (int i = 0; i < count; i++)
            {
                top[i] = SurfaceVertex(polygon[i], true);
                bottom[i] = SurfaceVertex(polygon[i], false);
                ClipPoint next = polygon[(i + 1) % count];
                if (polygon[i].Contour && next.Contour && polygon[i].Key != next.Key)
                {
                    boundary.Add((polygon[i].Key, next.Key));
                    IncrementBoundary(polygon[i].Key); IncrementBoundary(next.Key);
                }
            }
            for (int i = 1; i < count - 1; i++)
            {
                Triangle(top[0], top[i], top[i + 1]);
                Triangle(bottom[0], bottom[i + 1], bottom[i]);
                topTriangles++;
                Vector2 p = polygon[i].Xz - polygon[0].Xz, q = polygon[i + 1].Xz - polygon[0].Xz;
                projectedArea += MathF.Abs(p.X * q.Y - p.Y * q.X) * .5f;
            }
        }

        private ClipPoint Node(int index)
        {
            return new((ulong)index + 1, grid[index], distances[index], false);
        }
        private static Vector2 FrontGrid(float x, int z, float front, float tailDepth)
        {
            // Increasing row indices still increase world z, preserving the
            // existing top/bottom winding. Six rows span the 20 cm contact
            // zone; the remaining 18 cover its growing retained tail. Keep an
            // explicit margin outside the field even when TailDepth is small.
            float farBehind = MathF.Max(.24f, tailDepth + .10f);
            float behind = z <= 18
                ? farBehind + (.14f - farBehind) * (z / 18f)
                : .14f - .20f * ((z - 18) / 6f);
            return new(x, front - behind);
        }
        private ClipPoint Intersection(ClipPoint a, ClipPoint b)
        {
            ulong lo = Math.Min(a.Key, b.Key), hi = Math.Max(a.Key, b.Key);
            ulong key = EdgeBit | (lo << 32) | hi;
            if (intersections.TryGetValue(key, out ClipPoint accepted)) return accepted;
            // Adjacent triangles solve the same sorted edge, yielding identical
            // coordinates. Locate the actual curved material boundary, rather
            // than just interpolating a coarse density texture threshold.
            ClipPoint first = a.Key < b.Key ? a : b, last = a.Key < b.Key ? b : a;
            float left = 0, right = 1; bool positive = first.Value > 0;
            for (int i = 0; i < 9; i++)
            {
                float middle = (left + right) * .5f;
                Vector2 p = first.Xz + (last.Xz - first.Xz) * middle;
                bool sign = ShoreFoamModel.SignedDistance(state, p.X, p.Y) > 0;
                if (sign == positive) left = middle; else right = middle;
            }
            float t = (left + right) * .5f;
            var point = new ClipPoint(key, first.Xz + (last.Xz - first.Xz) * t, 0, true);
            intersections.Add(key, point); return point;
        }
        private uint SurfaceVertex(ClipPoint point, bool top)
        {
            int ring = top ? 0 : 5;
            if (vertexMap.TryGetValue((point.Key, ring), out uint found)) return found;
            var sample = ShoreFoamModel.At(state, point.Xz.X, point.Xz.Y);
            float seat = ShoreFoamModel.FoamSeatHeight(point.Xz.X, point.Xz.Y, state.Clock);
            float y = top ? seat + sample.Thickness : seat - .0009f;
            minThickness = MathF.Min(minThickness, sample.Thickness + .0009f);
            maxThickness = MathF.Max(maxThickness, sample.Thickness + .0009f);
            uint index = AddVertex(new(point.Xz.X, y, point.Xz.Y), sample.Thickness, sample.Density);
            vertexMap.Add((point.Key, ring), index);
            if (point.Contour && !boundaryPoints.ContainsKey(point.Key))
            {
                const float delta = .003f;
                float gx = ShoreFoamModel.SignedDistance(state, point.Xz.X + delta, point.Xz.Y)
                    - ShoreFoamModel.SignedDistance(state, point.Xz.X - delta, point.Xz.Y);
                float gz = ShoreFoamModel.SignedDistance(state, point.Xz.X, point.Xz.Y + delta)
                    - ShoreFoamModel.SignedDistance(state, point.Xz.X, point.Xz.Y - delta);
                var outward = new Vector2(-gx, -gz);
                outward = outward.LengthSquared() > 1e-12f ? Vector2.Normalize(outward) : Vector2.UnitY;
                float width = Math.Clamp(.34f * sample.Thickness, .0005f, .005f);
                var interior = point.Xz - outward * .009f;
                bool fineRim = ShoreFoamModel.At(state, interior.X, interior.Y).Thickness > .008f;
                boundaryPoints.Add(point.Key, new(point.Xz, outward, seat, sample.Thickness, sample.Density, width, fineRim));
            }
            return index;
        }
        private uint RoundedVertex(ulong key, int ring)
        {
            if (vertexMap.TryGetValue((key, ring), out uint found)) return found;
            var p = boundaryPoints[key];
            float outward = p.FineRim ? ring switch { 1 => .30f, 2 => .43f, 3 => .33f, _ => .12f }
                : ring == 1 ? .43f : .33f;
            float y = p.FineRim ? ring switch { 1 => .92f, 2 => .66f, 3 => .32f, _ => .06f }
                : ring == 1 ? .75f : .25f;
            Vector2 xz = p.Xz + p.Outward * (p.Width * outward);
            uint index = AddVertex(new(xz.X, p.Seat + p.Height * y, xz.Y), p.Height, p.Density);
            vertexMap.Add((key, ring), index); return index;
        }
        private void AddRoundedWall(ulong a, ulong b)
        {
            // Thin rear ridges need four profile vertices, thick advancing rims
            // retain six. A shared-point zipper connects unequal profiles without
            // opening a mesh seam or assigning a new contour identity.
            ReadOnlySpan<int> thin = stackalloc int[] { 0, 1, 2, 5 };
            ReadOnlySpan<int> fine = stackalloc int[] { 0, 1, 2, 3, 4, 5 };
            var ap = boundaryPoints[a]; var bp = boundaryPoints[b];
            ReadOnlySpan<int> ar = ap.FineRim ? fine : thin, br = bp.FineRim ? fine : thin;
            int ai = 0, bi = 0;
            while (ai < ar.Length - 1 || bi < br.Length - 1)
            {
                float an = ai < ar.Length - 1 ? Drop(ap.FineRim, ar[ai + 1]) : float.PositiveInfinity;
                float bn = bi < br.Length - 1 ? Drop(bp.FineRim, br[bi + 1]) : float.PositiveInfinity;
                if (an <= bn)
                {
                    Triangle(RoundedVertex(a, ar[ai]), RoundedVertex(a, ar[ai + 1]), RoundedVertex(b, br[bi])); ai++;
                }
                else
                {
                    Triangle(RoundedVertex(a, ar[ai]), RoundedVertex(b, br[bi + 1]), RoundedVertex(b, br[bi])); bi++;
                }
            }
        }
        private static float Drop(bool fine, int ring)
            => ring == 0 ? 0 : ring == 5 ? 1 : fine
                ? ring switch { 1 => .08f, 2 => .34f, 3 => .68f, _ => .94f }
                : ring == 1 ? .25f : .75f;
        private uint AddVertex(Vector3 position, float height, float density)
        {
            uint index = (uint)vertices.Count;
            // Both sides and the rounded pore walls carry the same canonical
            // optical thickness/density. The material guide remains a shape
            // chart; the renderer need not reconstruct it from world position.
            vertices.Add(new(position, Vector3.UnitY, new(MathF.Max(0, height + .0009f), density)));
            normals.Add(Vector3.Zero); return index;
        }
        private void Triangle(uint a, uint b, uint c)
        {
            indices.Add(a); indices.Add(b); indices.Add(c);
            Vector3 normal = Vector3.Cross(vertices[(int)b].Position - vertices[(int)a].Position,
                vertices[(int)c].Position - vertices[(int)a].Position);
            normals[(int)a] += normal; normals[(int)b] += normal; normals[(int)c] += normal;
        }
        private void IncrementBoundary(ulong key)
            => boundaryDegrees[key] = boundaryDegrees.GetValueOrDefault(key) + 1;
    }
}
