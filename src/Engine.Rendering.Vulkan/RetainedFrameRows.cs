using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private readonly RetainedFrameRows _frameRows = new();

    // Only the private snapshot has a journal. Public exports drop the version.
    // Preparation can visit the same revision several times, including before submission.
    internal sealed class RetainedFrameRows
    {
        private RetainedSceneVersion? _version;
        internal readonly Dictionary<int, int> ShadowlessByMaterial = [];
        internal int Crossfades { get; private set; }
        internal object? Assignments { get; private set; }

        internal void Clear()
        {
            _version = null;
            Assignments = null;
            Crossfades = 0;
            ShadowlessByMaterial.Clear();
        }

        internal bool Prepare(ForwardScene scene, bool fullValidation)
        {
            if (fullValidation || scene.RetainedVersion is not { } next ||
                !ReferenceEquals(next.LayoutRows, scene.Instances)) return false;
            if (ReferenceEquals(_version, next)) return true;

            var previous = _version;
            _version = null;
            if (previous is not null && ReferenceEquals(next.Previous, previous.Identity) &&
                ReferenceEquals(next.Layout, previous.Layout) && next.LayoutRows.Length == previous.LayoutRows.Length)
            {
                foreach (int index in next.RowChanges)
                {
                    var before = previous.LayoutRows[index];
                    var after = next.LayoutRows[index];
                    if (before.ObjectId != after.ObjectId || before.MaterialIndex != after.MaterialIndex ||
                        before.CastShadow != after.CastShadow) Assignments = next.Identity;
                    if (before.ReceiveShadow != after.ReceiveShadow || before.MaterialIndex != after.MaterialIndex ||
                        (before.LodCrossfade is null) != (after.LodCrossfade is null))
                    {
                        Count(before, -1);
                        Count(after, 1);
                    }
                }
            }
            else
            {
                Clear();
                Assignments = next.Identity;
                foreach (var row in next.LayoutRows) Count(row, 1);
            }
            _version = next;
            return true;
        }

        private void Count(ForwardInstance row, int delta)
        {
            if (row.LodCrossfade is not null) Crossfades += delta;
            if (row.ReceiveShadow) return;
            int count = ShadowlessByMaterial.GetValueOrDefault(row.MaterialIndex) + delta;
            if (count == 0) ShadowlessByMaterial.Remove(row.MaterialIndex);
            else ShadowlessByMaterial[row.MaterialIndex] = count;
        }
    }
}
