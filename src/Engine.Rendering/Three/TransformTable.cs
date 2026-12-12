using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    public sealed partial class WebGLRenderer
    {
        private InstanceRegistration?[]? transformSlots;
        private MaterialValue[]? transformMaterials;

        private bool SingleDraw(ThreeDraw render) =>
            commands.Count == 1 && render.Hidden is null && render.Materials is null && acceptedCube is null &&
            !useInstanceLayers && !OmitShadowlessBinding && batches.Count == 0 && deformations.Count == 0 &&
            swapInstances.Count == 0 && swapBatches.Count == 0;

        // Restrict the slot mapping to ordinary, opaque meshes. Billboards, order
        // changes, swaps and multi-view selections still use the complete edit path.
        private void CacheTransformSlots(ThreeDraw render)
        {
            transformSlots = null;
            if (!SingleDraw(render) || instances.Count == 0 || renderOrders is not null) return;
            foreach (var entry in instances.Values)
                if (entry.Mesh.GetType() != typeof(Mesh) || entry.Material is not MeshColorMaterial ||
                    entry.Material.UsesTranslucentProgram || entry.Geometry is InstancedBufferGeometry) return;
            var slots = new InstanceRegistration?[nodes.Count];
            for (int i = 0; i < nodes.Count; ++i)
                if (nodes[i].Object is Mesh mesh) slots[i] = instances[mesh];
            transformSlots = slots;
            transformMaterials = acceptedForward.Materials;
            transforms!.DrawChanged = false;
        }

        private bool TrySubmitTransforms(RenderSceneBuilder builder, ThreeDraw render)
        {
            var slots = transformSlots;
            // A rejected edit must retry every unsubmitted world on the next frame.
            transformSlots = null;
            var table = transforms!;
            if (slots is null || table.DrawChanged || !SingleDraw(render) ||
                !ReferenceEquals(transformMaterials, acceptedForward.Materials)) return false;
            foreach (var (geometry, registration) in geometries)
                if (registration.Changed(geometry) || geometry.morphAttributes.Count != 0) return false;

            worldEdits.Clear();
            var touched = table.Touched.AsSpan(0, table.TouchedCount);
            foreach (int i in touched)
                if (slots[i] is { } entry && entry.World != table.World[i])
                    worldEdits.Add(new(entry.Id, entry.ObjectId, i));
            if (worldEdits.Count != 0)
            {
                var edits = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(worldEdits);
                if (!builder.TrySetWorlds(edits, table.World)) return false;
                foreach (ref readonly var edit in edits) slots[edit.Slot]!.World = table.World[edit.Slot];
            }
            transformSlots = slots;
            return true;
        }
    }

    // Slot numbers follow Collect's preorder. A subtree occupies [slot, End[slot]).
    // No back references to scene objects: a retained Vector3 must not root its siblings.
    internal sealed class TransformTable
    {
        internal readonly N.Vector3[] Position, Scale;
        internal readonly N.Quaternion[] Rotation;
        internal readonly N.Matrix4x4[] Local, World;
        internal readonly int[] Parent, End;
        private readonly ulong[] dirty;
        internal readonly int[] Touched;
        internal int TouchedCount;
        internal bool Displaced, DrawChanged;

        internal TransformTable(List<(Object3D Object, int Parent)> nodes)
        {
            int count = nodes.Count;
            Position = new N.Vector3[count];
            Scale = new N.Vector3[count];
            Rotation = new N.Quaternion[count];
            Local = new N.Matrix4x4[count];
            World = new N.Matrix4x4[count];
            Parent = new int[count];
            End = new int[count];
            Touched = new int[count];
            dirty = new ulong[(count + 63) / 64];
            for (int i = count - 1; i >= 0; --i)
            {
                var (node, parent) = nodes[i];
                node.BindTransforms(this, i);
                Parent[i] = parent;
                if (End[i] == 0) End[i] = i + 1;
                if (parent >= 0 && End[parent] == 0) End[parent] = End[i];
            }
        }

        // A bit per handle coalesces component writes and arbitrary parent/child write order.
        internal void Mark(int index) => dirty[index >> 6] |= 1UL << (index & 63);

        internal void Refresh(List<(Object3D Object, int Parent)> nodes, bool force)
        {
            TouchedCount = 0;
            for (int root = 0; root < nodes.Count; root = End[root])
                if (nodes[root].Object.parent is { } ancestor)
                {
                    ancestor.RefreshAncestors();
                    Mark(root);
                }
            if (force)
            {
                for (int i = 0; i < nodes.Count; i++) nodes[i].Object.RefreshWorld(true, inTraversal: true);
            }
            else
            {
                int through = 0;
                for (int word = 0; word < dirty.Length; ++word)
                {
                    ulong bits = dirty[word];
                    while (bits != 0)
                    {
                        int start = (word << 6) + N.BitOperations.TrailingZeroCount(bits);
                        bits &= bits - 1;
                        if (start < through) continue;
                        through = End[start];
                        // A matrixWorld read can already have refreshed the root. Descendants
                        // still check their parent's revision in that case.
                        for (int i = start; i < through; ++i)
                        {
                            nodes[i].Object.RefreshWorld(Parent[i] < 0 && nodes[i].Object.parent is not null, inTraversal: true);
                            Touched[TouchedCount++] = i;
                        }
                    }
                }
            }
            Array.Clear(dirty);
        }
    }
}
