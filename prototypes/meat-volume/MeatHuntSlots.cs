using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

// Inside the namespace, so that the browser build finds its own plain matrix.
using DrawPart = (Engine.Rendering.ForwardMesh Mesh, int Material, Matrix4x4 World, bool Shadow);

internal sealed partial class MeatScene
{
    private HuntSlots? huntSlots;

    // Cull by logical name first. Only the final, visible patches need GPU names.
    private sealed class HuntSlots
    {
        // Keep the saw's public name even when it goes out of view.
        internal const int Count = 119;
        private const int Vertices = 65_536, Indices = 196_608;
        private const string Saw = "hunt-bow-saw";
        private readonly string[] names = [.. Enumerable.Range(0, Count).Select(i => $"hunt-slot-{i}")];
        private readonly Dictionary<string, int> prior = [];
        private readonly Dictionary<string, int> keep = [];
        private readonly bool[] used = new bool[Count];
        private readonly (ForwardMesh? Source, ForwardMesh? Sent)[] cache = new (ForwardMesh?, ForwardMesh?)[Count];
        private int free;

        internal void Reserve(List<DrawPart> parts)
        {
            Array.Clear(used); free = 0;
            foreach (var p in parts)
                if (prior.TryGetValue(p.Mesh.Id, out int slot))
                {
                    keep[p.Mesh.Id] = slot;
                    used[slot] = true;
                }
            prior.Clear();
            for (int i = 0; i < Count; i++) if (!used[i]) cache[i] = default;
        }

        internal ForwardMesh Bind(ForwardMesh mesh)
        {
            if (mesh.Id == Saw) return mesh;
            if (!keep.Remove(mesh.Id, out int slot))
            {
                while (used[free]) free++;
                slot = free++;
            }
            prior[mesh.Id] = slot;
            ref var pair = ref cache[slot];
            if (!ReferenceEquals(pair.Source, mesh)) pair = (mesh, mesh with { Id = names[slot] });
            return pair.Sent!;
        }

        internal static bool Fits(ForwardMesh mesh) => mesh.Vertices.Length <= Vertices && mesh.Indices.Length <= Indices;

        // Large unpartitioned sheets can also cross the index limit.
        internal static IEnumerable<ForwardMesh> Split(ForwardMesh mesh)
        {
            int part = 0, at = 0;
            var map = new int[mesh.Vertices.Length];
            var vertices = new List<ForwardVertex>();
            var indices = new List<uint>();
            List<Vector4>? colors = mesh.VertexColors is { Length: > 0 } ? [] : null;
            while (at < mesh.Indices.Length)
            {
                if (at > 0) { Array.Clear(map); vertices.Clear(); indices.Clear(); colors?.Clear(); }
                while (at < mesh.Indices.Length && vertices.Count + 3 <= Vertices && indices.Count + 3 <= Indices)
                {
                    for (int j = 0; j < 3; j++)
                    {
                        var index = mesh.Indices[at++];
                        if (map[index] == 0)
                        {
                            vertices.Add(mesh.Vertices[index]);
                            colors?.Add(mesh.VertexColors![index]);
                            map[index] = vertices.Count;
                        }
                        indices.Add((uint)(map[index] - 1));
                    }
                }
                yield return mesh with { Id = mesh.Id + "-part-" + part++, Vertices = [.. vertices],
                    Indices = [.. indices], VertexColors = colors?.ToArray() };
            }
        }

        // Only under slot pressure, pair small compatible patches within both limits.
        internal static void Pack(List<DrawPart> parts, int limit)
        {
            while (parts.Count > limit)
            {
                int left = -1, right = -1, best = int.MaxValue;
                for (int i = 0; i < parts.Count; i++)
                {
                    var a = parts[i];
                    if (a.Mesh.Id == Saw) continue;
#if WEB
                    // Particle buffers have spare capacity, never concatenate their unused tails.
                    if (a.Mesh.Active.HasValue) continue;
#endif
                    for (int j = i + 1; j < parts.Count; j++)
                    {
                        var b = parts[j];
#if WEB
                        if (b.Mesh.Active.HasValue) continue;
#endif
                        if (b.Mesh.Id == Saw || a.Material != b.Material || a.World != b.World || a.Shadow != b.Shadow ||
                            (a.Mesh.VertexColors is null) != (b.Mesh.VertexColors is null)) continue;
                        int v = a.Mesh.Vertices.Length + b.Mesh.Vertices.Length;
                        int n = a.Mesh.Indices.Length + b.Mesh.Indices.Length;
                        if (v <= Vertices && n <= Indices && v * 12 + n < best) (left, right, best) = (i, j, v * 12 + n);
                    }
                }
                if (left < 0) break;
                var item = parts[left];
                var first = item.Mesh; var second = parts[right].Mesh;
                item.Mesh = first with
                {
                    // If the earth oven came second, keep its food priority
                    // in the subsequent vertex-budget pass.
                    Id = second.Id == "hunt-earth" ? second.Id : first.Id,
                    Vertices = [.. first.Vertices, .. second.Vertices],
                    Indices = [.. first.Indices, .. second.Indices.Select(i => i + (uint)first.Vertices.Length)],
                    VertexColors = first.VertexColors == null ? null : [.. first.VertexColors, .. second.VertexColors!]
                };
                parts[left] = item;
                parts.RemoveAt(right);
            }
        }
    }
}
