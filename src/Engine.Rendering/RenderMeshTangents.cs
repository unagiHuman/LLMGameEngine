/*
 * Copyright (C) 2011 by Morten S. Mikkelsen
 *
 * This software is provided 'as-is', without any express or implied
 * warranty. In no event will the authors be held liable for any damages
 * arising from the use of this software.
 *
 * Permission is granted to anyone to use this software for any purpose,
 * including commercial applications, and to alter it and redistribute it
 * freely, subject to the following restrictions:
 *
 * 1. The origin of this software must not be misrepresented; you must not
 *    claim that you wrote the original software. If you use this software
 *    in a product, an acknowledgment in the product documentation would be
 *    appreciated but is not required.
 * 2. Altered source versions must be plainly marked as such, and must not be
 *    misrepresented as being the original software.
 * 3. This notice may not be removed or altered from any source distribution.
 */

using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Engine.Rendering;

/// <summary>Managed triangle adaptation of MikkTSpace, using the default 180 degree grouping threshold.</summary>
public static class RenderMeshTangents
{
    private record struct Face(Vector3 Tangent, Vector3 Bitangent, bool PreservesOrientation, bool DegenerateUv);
    private readonly record struct Member(int Corner, Vector3 Tangent, Vector3 Bitangent, float Angle, bool DegenerateUv);

    /// <summary>Generate UV0 tangents. Split vertices at mirrored or discontinuous tangent frames.</summary>
    public static ForwardMesh GenerateMikkTSpace(ForwardMesh mesh, RenderBudgetPolicy? budget = null)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        mesh.Validate(budget);
        var representatives = new Dictionary<(Vector3 Position, Vector3 Normal, Vector2 Uv, Vector4 Color,
            Vector4 Attribute0, Vector4 Attribute1, Vector4 Attribute2, Vector4 Attribute3), int>();
        var welded = new int[mesh.Indices.Length];
        var attributes = mesh.CustomVertexData;
        var colorData = mesh.VertexColorData;
        for (int corner = 0; corner < welded.Length; corner++)
        {
            int index = checked((int)mesh.Indices[corner]);
            var vertex = mesh.Vertices[index];
            var key = (vertex.Position, vertex.Normal, vertex.Uv, colorData.IsEmpty ? default : colorData[index],
                Attribute(0, index), Attribute(1, index), Attribute(2, index), Attribute(3, index));
            representatives.TryAdd(key, index);
            welded[corner] = representatives[key];
        }

        var faces = new Face[welded.Length / 3];
        var collapsed = new bool[faces.Length];
        var neighbors = Enumerable.Repeat(-1, welded.Length).ToArray();
        var edges = new Dictionary<(int From, int To), Queue<int>>();
        for (int face = 0; face < faces.Length; face++)
        {
            int first = face * 3;
            var a = mesh.Vertices[welded[first]];
            var b = mesh.Vertices[welded[first + 1]];
            var c = mesh.Vertices[welded[first + 2]];
            collapsed[face] = a.Position == b.Position || a.Position == c.Position || b.Position == c.Position;
            if (collapsed[face]) continue;
            var du = b.Uv - a.Uv;
            var dv = c.Uv - a.Uv;
            var dp = b.Position - a.Position;
            var dq = c.Position - a.Position;
            float area = du.X * dv.Y - du.Y * dv.X;
            float sign = area > 0 ? 1 : -1;
            var tangent = Unit((dp * dv.Y - dq * du.Y) * sign);
            var bitangent = Unit((dq * du.X - dp * dv.X) * sign);
            faces[face] = new(tangent, bitangent, area > 0, area == 0 || tangent == Vector3.Zero || bitangent == Vector3.Zero);
            for (int edge = 0; edge < 3; edge++)
            {
                int from = welded[first + edge], to = welded[first + (edge + 1) % 3];
                if (edges.TryGetValue((to, from), out var reversed) && reversed.TryDequeue(out int mate))
                {
                    neighbors[mate] = face;
                    neighbors[first + edge] = mate / 3;
                }
                else
                {
                    if (!edges.TryGetValue((from, to), out var waiting))
                        edges[(from, to)] = waiting = new();
                    waiting.Enqueue(first + edge);
                }
            }
        }

        var assigned = new bool[welded.Length];
        var output = new Vector4[welded.Length];
        Array.Fill(output, new Vector4(1, 0, 0, -1));
        var work = new Stack<int>();
        var group = new List<Member>();
        for (int seed = 0; seed < welded.Length; seed++)
        {
            int seedFace = seed / 3;
            if (assigned[seed] || collapsed[seedFace] || faces[seedFace].DegenerateUv) continue;
            int vertex = welded[seed];
            var origin = mesh.Vertices[vertex];
            Vector3 normal = Unit(origin.Normal);
            bool orientation = faces[seedFace].PreservesOrientation;
            group.Clear();
            work.Push(seedFace);
            while (work.TryPop(out int face))
            {
                int first = face * 3;
                int offset = welded[first] == vertex ? 0 : welded[first + 1] == vertex ? 1 : 2;
                int corner = first + offset;
                if (assigned[corner]) continue;
                ref Face entry = ref faces[face];
                if (entry.DegenerateUv && !assigned[first] && !assigned[first + 1] && !assigned[first + 2])
                    entry.PreservesOrientation = orientation;
                if (entry.PreservesOrientation != orientation) continue;
                assigned[corner] = true;
                int previous = first + (offset + 2) % 3;
                int next = first + (offset + 1) % 3;
                Vector3 left = Project(mesh.Vertices[welded[previous]].Position - origin.Position, normal);
                Vector3 right = Project(mesh.Vertices[welded[next]].Position - origin.Position, normal);
                float angle = entry.DegenerateUv ? 0 : MathF.Acos(Math.Clamp(Vector3.Dot(left, right), -1, 1));
                group.Add(new(corner, Project(entry.Tangent, normal), Project(entry.Bitangent, normal), angle, entry.DegenerateUv));
                if (neighbors[previous] >= 0) work.Push(neighbors[previous]);
                if (neighbors[corner] >= 0) work.Push(neighbors[corner]);
            }

            group.Sort((left, right) => left.Corner.CompareTo(right.Corner));
            foreach (var member in group)
            {
                Vector3 weighted = default;
                foreach (var candidate in group)
                    if (!candidate.DegenerateUv && (member.Corner == candidate.Corner || member.DegenerateUv ||
                        Vector3.Dot(member.Tangent, candidate.Tangent) > -1 && Vector3.Dot(member.Bitangent, candidate.Bitangent) > -1))
                        weighted += candidate.Tangent * candidate.Angle;
                Vector3 basis = Unit(weighted);
                if (basis == Vector3.Zero)
                    basis = Project(MathF.Abs(normal.X) < .9f ? Vector3.UnitX : Vector3.UnitY, normal);
                output[member.Corner] = new(basis, orientation ? 1 : -1);
            }
        }

        var surviving = new Dictionary<int, Vector4>();
        for (int corner = 0; corner < welded.Length; corner++)
            if (!collapsed[corner / 3]) surviving.TryAdd(welded[corner], output[corner]);
        for (int corner = 0; corner < welded.Length; corner++)
            if (collapsed[corner / 3] && surviving.TryGetValue(welded[corner], out var value)) output[corner] = value;
        return Split(mesh, output, budget);

        Vector4 Attribute(int slot, int vertex) => slot < attributes.Count ? attributes[slot][vertex] : default;
    }

    private static Vector3 Unit(Vector3 value)
    {
        float length = value.LengthSquared();
        return length > 0 && float.IsFinite(length) ? value / MathF.Sqrt(length) : Vector3.Zero;
    }

    private static Vector3 Project(Vector3 value, Vector3 normal) => Unit(value - normal * Vector3.Dot(value, normal));

    private static ForwardMesh Split(ForwardMesh mesh, Vector4[] corners, RenderBudgetPolicy? budget)
    {
        var remap = new Dictionary<(uint Source, Vector4 Tangent), uint>();
        var vertices = new List<ForwardVertex>(mesh.Vertices.Length);
        var tangents = new List<Vector4>(mesh.Vertices.Length);
        var sources = mesh.HasVertexStreams ? new List<int>(mesh.Vertices.Length) : null;
        var indices = new uint[mesh.Indices.Length];
        for (int i = 0; i < indices.Length; i++)
        {
            var key = (mesh.Indices[i], corners[i]);
            if (!remap.TryGetValue(key, out uint index))
            {
                index = checked((uint)vertices.Count);
                remap.Add(key, index);
                vertices.Add(mesh.Vertices[key.Item1]);
                tangents.Add(key.Item2);
                sources?.Add((int)key.Item1);
            }
            indices[i] = index;
        }
        RenderSceneBudget.Mesh(vertices.Count, indices.Length, budget, mesh.Id);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(vertices)));
        hash.AppendData(MemoryMarshal.AsBytes(indices.AsSpan()));
        hash.AppendData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(tangents)));
        var result = mesh with
        {
            Vertices = vertices.ToArray(), Indices = indices, Tangents = tangents.ToArray(),
            AssetSha256 = Convert.ToHexStringLower(hash.GetHashAndReset())
        };
        if (sources is not null)
        {
            var colors = mesh.VertexColors;
            result = result with
            {
                VertexColors = colors is null ? null : sources.Select(i => colors[i]).ToArray(),
                VertexAttributes = mesh.CustomVertexData.Select(attribute => attribute.Remap(sources)).ToArray()
            };
            using var hasher = budget is null ? new RenderMeshContentHasher() : new RenderMeshContentHasher(budget);
            result = result with { AssetSha256 = hasher.Compute(result) };
        }
        result.Validate(budget);
        return result;
    }
}
