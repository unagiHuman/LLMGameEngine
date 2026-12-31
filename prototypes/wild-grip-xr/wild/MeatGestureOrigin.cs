using System.Numerics;

namespace MeatVolumePrototype;

public sealed partial class MeatSoft
{
    // Only a manual move is reversible. Take the snapshot once, as it leaves
    // the tap radius, and forget it before a normal release starts settling.
    // Heat, time and the poses of other cuts on the fire continue independently.
    private sealed class GestureOrigin(int piece, int version)
    {
        internal readonly int Piece = piece, Version = version;
        internal readonly List<(int Id, Vector3 Point, Vector3 Velocity)> Nodes = [];
        internal readonly List<(int Id, Quaternion Turn, bool Sleeping)> Cells = [];
        internal readonly List<(MeatBone Bone, Vector3 At, Quaternion Turn)> Bones = [];
        internal readonly Dictionary<int, Vector3> Nudges = [];
        internal (int Grain, Vector3 At)[]? Supports;
        internal Dictionary<int, Serving>? Plate;
        internal int Layer;
        internal bool Platter, SpansRim;
        internal Vector2 Middle, Half;

        internal bool Includes(int id) => id == Piece || Plate?.ContainsKey(id) == true;
    }

    private sealed partial class Serving
    {
        internal Serving Snapshot()
        {
            var copy = (Serving)MemberwiseClone();
            copy.Map = (Band[])Map.Clone();
            return copy;
        }
    }

    private GestureOrigin? origin;

    private void RememberPose(int piece)
    {
        var start = new GestureOrigin(piece, Version);
        if (served.ContainsKey(piece))
        {
            // Lifting one member also moves pieces that were stacked on it.
            // Keep their layers and support links, even across a platter resize.
            var copies = served.Values.ToDictionary(s => s, s => s.Snapshot());
            foreach (var copy in copies.Values)
                if (copy.Below is { } below) copy.Below = copies.GetValueOrDefault(below);
            start.Plate = served.ToDictionary(q => q.Key, q => copies[q.Value]);
            start.Layer = nextLayer;
            start.Platter = Dish!.LongPlate;
            start.Middle = Dish.Middle;
            start.Half = Dish.Half;
            start.SpansRim = spansRim;
        }
        start.Supports = props.GetValueOrDefault(piece);
        // A flexible cut can bend and twist in the hand. Saving only its
        // midpoint and orientation would not put its edges back on the grid.
        var saved = new bool[nodeCount];
        for (int n = 0; n < cellCount; n++)
        {
            ref readonly var c = ref cells[n];
            if (!c.Alive || !start.Includes(c.Piece)) continue;
            start.Cells.Add((n, c.Turn, c.Asleep));
            for (int j = 0; j < 8; j++)
            {
                int id = corners[8 * n + j];
                if (saved[id]) continue;
                saved[id] = true;
                start.Nodes.Add((id, x[id], v[id]));
            }
        }
        foreach (var b in Bones)
            if (start.Includes(cells[b.Cell].Piece)) start.Bones.Add((b, b.Pose.Centre, b.Pose.Turn));
        origin = start;
    }

    internal bool BeginCarry(int grain)
    {
        int piece = PieceOf(grain);
        if (piece < 0 || piece == NailedPiece || Pole?.On(piece) != null || Holding || Placing) return false;
        RememberPose(piece);
        if (GrabMiddle(grain, transport: true)) return true;
        CancelCarry();
        return false;
    }

    internal void CommitCarry() => origin = null;

    internal void CancelCarry()
    {
        if (origin is not { } start) return;
        origin = null;
        // Release must not run SetDown, which searches for new free space.
        carry = null;
        Release();
        if (start.Version != Version) return; // a completed cut owns the new cells
        foreach (var (id, by) in start.Nudges) Slide(id, -by);
        if (start.Plate != null)
        {
            served = start.Plate;
            nextLayer = start.Layer;
            spansRim = start.SpansRim;
            if (start.Platter) Dish!.SetPlatter(start.Middle, start.Half);
            else Dish!.SmallPlate();
            solid.Add(start.Piece);
            PlateShadeDirty = true;
            plateOutline = null;
            neighbour = null;
        }
        if (start.Supports != null) props[start.Piece] = start.Supports;
        else props.Remove(start.Piece);
        calm.Remove(start.Piece);
        tired.Remove(start.Piece);
        foreach (var (id, point, velocity) in start.Nodes)
        {
            x[id] = before[id] = point;
            v[id] = velocity;
        }
        bool changed = false;
        foreach (var (id, turn, asleep) in start.Cells)
        {
            changed |= cells[id].Asleep != asleep;
            cells[id].Turn = turn;
            cells[id].Asleep = asleep;
            moved.Add(cells[id].Piece);
        }
        foreach (var (bone, at, turn) in start.Bones)
            bone.Carry(Quaternion.Normalize(turn * Quaternion.Conjugate(bone.Pose.Turn)), bone.Pose.Centre, at);
        for (int i = 0; i < sampleCount; i++)
            if (start.Includes(cells[samples[i].Cell].Piece)) samples[i].Placed = false;
        metIn = -1;
        if (changed) Schedule();
        Place();
    }
}
