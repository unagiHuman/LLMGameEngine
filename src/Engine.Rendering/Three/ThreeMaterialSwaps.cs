using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>Mesh.material assignments made after a draw was recorded in the current frame.</summary>
    internal static class MaterialAssignments
    {
        [ThreadStatic] private static List<Mesh>? log;

        internal static void Note(Mesh mesh)
        {
            if (log is { Count: < 4096 } pending) pending.Add(mesh);
        }

        internal static void Begin() => log ??= [];

        internal static void End() => log = null;

        internal static List<Mesh>? Pending => log is { Count: > 0 } pending ? pending : null;
    }

    internal static string ObjectLabel(Object3D node)
        => node.name.Length != 0 ? $"{node.GetType().Name} '{node.name}'" : $"unnamed {node.GetType().Name}";

    public sealed partial class WebGLRenderer
    {
        /// <summary>The engine records every draw of a frame and draws them with the scene state at the end of the
        /// callback. A material assigned between two draws would silently apply to the earlier draw too.</summary>
        private void CheckMaterialAssignments()
        {
            if (MaterialAssignments.Pending is not { } pending) return;
            try
            {
                foreach (var mesh in pending)
                {
                    Object3D root = mesh;
                    while (root.parent is { } parent) root = parent;
                    if (root is not Scene scene) continue;
                    for (int i = 0; i < commands.Count; i++)
                        if (commands[i].Scene == scene && commands[i].Hidden?.Contains(mesh) != true)
                            throw new RenderContractException("THREE_MATERIAL_SWAP_IN_FRAME",
                                $"{ObjectLabel(mesh)}: mesh.material changed after draw {i + 1} ({commands[i].Label}) rendered its scene in the same frame. " +
                                "The engine draws all renders of a frame with one material per mesh, so the earlier render would also use the new material.")
                            {
                                Hint = "Create a second Mesh that shares the geometry (new THREE.Mesh(mesh.geometry, otherMaterial)), add both, " +
                                    "and switch visible between the renders, or put the second mesh in another Scene."
                            };
                }
            }
            finally
            {
                pending.Clear();
            }
        }
    }
}
