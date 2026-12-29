using System.Numerics;

namespace MeatVolumePrototype;

public sealed partial class MeatSoft
{
    internal bool FiniteOff()
    {
        for (int i = 0; i < nodeCount; i++)
            if (!float.IsFinite(x[i].LengthSquared()) || !float.IsFinite(v[i].LengthSquared())) return false;
        foreach (var b in Bones)
            if (!float.IsFinite(b.Pose.Centre.LengthSquared()) || !float.IsFinite(Quaternion.Dot(b.Pose.Turn, b.Pose.Turn))) return false;
        return true;
    }

    internal Vector3[] OffSnapshot() => x[..nodeCount];
    internal float OffDrift(Vector3[] from)
    {
        if (from.Length != nodeCount) return float.PositiveInfinity;
        float far = 0;
        for (int i = 0; i < nodeCount; i++) far = Math.Max(far, Vector3.DistanceSquared(from[i], x[i]));
        return MathF.Sqrt(far);
    }

    // Independent of the forecast and the contact sampling rate.
    internal IEnumerable<(int Piece, int Grain, int Count, double Grams, float Deep, float Bottom, bool Asleep)> OffPieces()
    {
        var found = new Dictionary<int, (int Grain, int Count, float Deep, bool Awake)>();
        for (int i = 0; i < volume.Inside.Length; i++)
        {
            if (!volume.Inside[i] || PieceOf(i) is not (>= 0 and var piece)) continue;
            var item = found.GetValueOrDefault(piece);
            if (item.Count++ == 0) item.Grain = i;
            item.Awake |= !cells[grainCell[i]].Asleep;
            if (piece != NailedPiece)
            {
                var p = At(i);
                float floor = Math.Abs(p.X) < BoardHalf.X && Math.Abs(p.Z) < BoardHalf.Y ? BoardTop : TableTop;
                item.Deep = Math.Max(item.Deep, floor - p.Y);
            }
            found[piece] = item;
        }
        foreach (var (piece, item) in found)
        {
            var box = BoundsOf(piece, Quaternion.Identity, default);
            yield return (piece, item.Grain, item.Count, item.Count * Math.Pow(volume.H, 3) * 1.06e6,
                item.Deep, box.Low.Y, !item.Awake);
        }
    }
}
