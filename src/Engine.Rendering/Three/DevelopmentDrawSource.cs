#if SHADER_DEVELOPMENT_WORKER
namespace Engine.Three;

public static partial class THREE
{
    internal sealed record DrawSource(string ObjectName, string ObjectType, int SceneIndex,
        string MaterialName, string MaterialType, string? Shader, uint FirstId, int InstanceCount);

    public sealed partial class WebGLRenderer
    {
        // Resolve against the accepted registrations, including per-render material substitutions.
        // One InstancedMesh owns a contiguous ID range even when culling splits its submissions.
        internal DrawSource? DevelopmentDraw(uint id, string program)
        {
            foreach (var row in instances.Values.Concat(swapInstances.Values))
                if (row.ObjectId == id) return Describe(row.Mesh, row.Material, id, 1);
            foreach (var batch in batches.Values)
                if (Contains(batch)) return Describe(batch.Mesh, batch.Mesh.material, batch.FirstObject, batch.Drawn);
            foreach (var (key, batch) in swapBatches)
                if (Contains(batch)) return Describe(key.Mesh, key.Material, batch.FirstObject, batch.Drawn);
            return null;

            bool Contains(Batch batch) => id >= batch.FirstObject && id - batch.FirstObject < batch.Drawn;
            DrawSource Describe(Mesh mesh, Material material, uint first, int count)
            {
                int index = nodes.FindIndex(node => ReferenceEquals(node.Object, mesh));
                string type = mesh.GetType().Name;
                return new(string.IsNullOrWhiteSpace(mesh.name) ? $"{type}#{index}" : mesh.name, type, index,
                    material.name, material.GetType().Name, (material as ShaderMaterial)?.DiagnosticLabel(program), first, count);
            }
        }

        internal string[] DevelopmentFullscreenPasses() => commands.Skip(mainDraw + 1)
            .Where(draw => !draw.Hold && (draw.Material is not null || draw.FullscreenCopy))
            .Select(draw => draw.Id).ToArray();
    }
}
#endif
