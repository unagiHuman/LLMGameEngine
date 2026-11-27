namespace Engine.Rendering;

/// <summary>A private snapshot of a mesh to register again in successive scene declarations.</summary>
/// <remarks>The destination builder applies its usual validation and budget when accepting the snapshot.
/// Create another snapshot to submit edits to the source mesh.</remarks>
public sealed class RetainedForwardMesh
{
    public RetainedForwardMesh(ForwardMesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        Mesh = mesh with { Vertices = mesh.Vertices?.ToArray()!, Indices = mesh.Indices?.ToArray()! };
    }

    internal ForwardMesh Mesh { get; }
}
