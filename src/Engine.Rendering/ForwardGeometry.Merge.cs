using System.Numerics;

namespace Engine.Rendering;

public static partial class ForwardGeometry
{
    /// <summary>Bake static triangle meshes into one mesh in the coordinate space of the supplied transforms.
    /// All inputs must have the same optional tangent, color and named attribute layout. Custom values and UVs are copied.
    /// Register the result with <see cref="RenderSceneBuilder.AddMesh"/> and draw it with one material and an identity transform
    /// when the supplied transforms are world matrices.</summary>
    public static ForwardMesh MergeMeshes(string id, IReadOnlyList<(ForwardMesh Mesh, Matrix4x4 Transform)> parts,
        RenderBudgetPolicy? budget = null)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (string.IsNullOrWhiteSpace(id) || id.Length > 4096 || parts.Count == 0)
            throw new RenderContractException("MESH_MERGE_INPUT", "Supply an output mesh ID of 1–4096 characters and at least one static mesh with its transform.");

        var first = parts[0].Mesh ?? throw new RenderContractException("MESH_MERGE_INPUT", "Merge input 0 has no mesh.");
        var layout = first.CustomVertexData;
        bool hasTangents = !first.TangentData.IsEmpty, hasColors = !first.VertexColorData.IsEmpty;
        long vertexBytes = 32L + 16L * (layout.Count + (hasTangents ? 1 : 0) + (hasColors ? 1 : 0));
        long vertexCount = 0, indexCount = 0;
        var validated = new List<(ForwardMesh Mesh, Matrix4x4 Transform, Matrix4x4 Normal, bool Mirrored)>();

        foreach (var (mesh, transform) in parts)
        {
            if (mesh is null) throw new RenderContractException("MESH_MERGE_INPUT", $"Merge '{id}' has an input with no mesh.");
            if (mesh.UsesGpuDeformation || mesh.FixedTopologyMotion)
                throw new RenderContractException("MESH_MERGE_DEFORMATION", $"Mesh '{mesh.Id}' declares skinning, morphing or fixed-topology motion. Merge only static geometry.");
            mesh.Validate(budget);
            if (hasTangents != !mesh.TangentData.IsEmpty)
                throw AttributeMismatch(mesh, "tangent presence differs");
            if (hasColors != !mesh.VertexColorData.IsEmpty)
                throw AttributeMismatch(mesh, "vertex color presence differs");
            foreach (var attribute in layout)
            {
                var other = mesh.CustomVertexData.FirstOrDefault(candidate => candidate.Name == attribute.Name);
                if (other is null) throw AttributeMismatch(mesh, $"missing attribute '{attribute.Name}' ({attribute.Type})");
                if (other.Type != attribute.Type)
                    throw AttributeMismatch(mesh, $"attribute '{attribute.Name}' is {other.Type}, expected {attribute.Type}");
            }
            foreach (var attribute in mesh.CustomVertexData)
                if (!layout.Any(candidate => candidate.Name == attribute.Name))
                    throw AttributeMismatch(mesh, $"unexpected attribute '{attribute.Name}'");

            vertexCount += mesh.Vertices.Length;
            indexCount += mesh.Indices.Length;
            if (vertexCount > Array.MaxLength || indexCount > Array.MaxLength)
                throw new RenderContractException("MESH_MERGE_CAPACITY", $"Merge '{id}' exceeds array capacity ({vertexCount} vertices, {indexCount} indices). Split the merge into smaller meshes.");
            RenderSceneBudget.Mesh((int)vertexCount, (int)indexCount, budget, id);
            (budget ?? RenderBudgetPolicy.Compatibility).ValidateInput(vertexCount * vertexBytes + indexCount * 4);
            var (normal, mirrored) = MergeTransform(mesh.Id, transform);
            validated.Add((mesh, transform, normal, mirrored));
        }

        var vertices = new ForwardVertex[(int)vertexCount];
        var indices = new uint[(int)indexCount];
        var tangents = hasTangents ? new Vector4[vertices.Length] : null;
        var colors = hasColors ? new Vector4[vertices.Length] : null;
        var attributeValues = layout.Select(_ => new Vector4[vertices.Length]).ToArray();
        int startVertex = 0, startIndex = 0;
        foreach (var (mesh, transform, normalMatrix, mirrored) in validated)
        {
            for (int i = 0; i < mesh.Vertices.Length; i++)
            {
                var vertex = mesh.Vertices[i];
                var position = Vector3.Transform(vertex.Position, transform);
                if (!RenderMath.Finite(position)) throw InvalidMergeTransform(mesh.Id, $"vertex {i} has a non-finite baked position");
                var normal = MergeDirection(mesh.Id, Vector3.TransformNormal(vertex.Normal, normalMatrix), "normal", i);
                vertices[startVertex + i] = new(position, normal, vertex.Uv);
                if (tangents is not null)
                {
                    var tangent = mesh.TangentData[i];
                    var direction = Vector3.TransformNormal(new(tangent.X, tangent.Y, tangent.Z), transform);
                    tangents[startVertex + i] = new(MergeDirection(mesh.Id, direction, "tangent", i), mirrored ? -tangent.W : tangent.W);
                }
            }

            // Bake reflections into the triangle winding so the output has the same front face convention.
            uint offset = (uint)startVertex;
            for (int i = 0; i < mesh.Indices.Length; i += 3)
            {
                indices[startIndex + i] = offset + mesh.Indices[i];
                indices[startIndex + i + 1] = offset + mesh.Indices[i + (mirrored ? 2 : 1)];
                indices[startIndex + i + 2] = offset + mesh.Indices[i + (mirrored ? 1 : 2)];
            }
            if (colors is not null) mesh.VertexColorData.CopyTo(colors.AsSpan(startVertex));
            for (int i = 0; i < layout.Count; i++)
            {
                string name = layout[i].Name;
                mesh.CustomVertexData.First(attribute => attribute.Name == name).Data.CopyTo(attributeValues[i].AsSpan(startVertex));
            }
            startVertex += mesh.Vertices.Length;
            startIndex += mesh.Indices.Length;
        }

        var merged = new ForwardMesh(id, vertices, indices, "", "ForwardGeometry.MergeMeshes")
        {
            Tangents = tangents,
            VertexColors = colors,
            VertexAttributes = layout.Select((attribute, i) => ForwardAttribute.Restore(attribute.Name, attribute.Type, attributeValues[i])).ToArray()
        };
        return merged with { AssetSha256 = RenderMeshContentHasher.ComputeMeshContent(merged) };

        RenderContractException AttributeMismatch(ForwardMesh mesh, string reason) => new("MESH_MERGE_ATTRIBUTE_MISMATCH",
            $"Merge '{id}' input mesh '{mesh.Id}' does not match mesh '{first.Id}': {reason}. Use the same vertex streams on all inputs or merge compatible groups separately.");
    }

    private static (Matrix4x4 Normal, bool Mirrored) MergeTransform(string meshId, Matrix4x4 transform)
    {
        if (transform.M14 != 0 || transform.M24 != 0 || transform.M34 != 0 || transform.M44 != 1)
            throw InvalidMergeTransform(meshId, "the matrix must be affine");
        if (RenderInstanceDiagnostics.TransformReason(transform, out var inverse) is { } reason)
            throw InvalidMergeTransform(meshId, reason);
        return (Matrix4x4.Transpose(inverse), transform.GetDeterminant() < 0);
    }

    private static Vector3 MergeDirection(string meshId, Vector3 value, string stream, int index)
    {
        var abs = Vector3.Abs(value);
        float largest = MathF.Max(abs.X, MathF.Max(abs.Y, abs.Z));
        if (!float.IsFinite(largest) || largest == 0)
            throw InvalidMergeTransform(meshId, $"vertex {index} has an invalid baked {stream}");
        return Vector3.Normalize(value / largest);
    }

    private static RenderContractException InvalidMergeTransform(string meshId, string reason) => new("MESH_MERGE_TRANSFORM",
        $"Input mesh '{meshId}' cannot be baked: {reason}. Supply a finite, invertible affine transform.");
}
