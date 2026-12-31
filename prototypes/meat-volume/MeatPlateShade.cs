using Engine.Rendering;
using System.Numerics;

namespace MeatVolumePrototype;

public sealed partial class MeatSoft
{
    // The same columns that support a second cut also occlude the light.
    // Their contents are final only once the player lets go of a moved group.
    internal bool PlateShadeDirty;

    private sealed partial class Serving
    {
        internal float Occlusion(int x, int z, float y, int stride)
        {
            x -= X0; z -= Z0; y -= Low.Y;
            if (x < -4 || x >= Width + 4 || z < -4 || z >= Depth + 21) return 0;

            // A tent filter over the underside. Keep a dark core at contact,
            // fading more slowly under a raised shin or the muzzle.
            float near = 0;
            for (int j = -2; j <= 2; j++)
            {
                int row = z + j * stride;
                if ((uint)row >= Depth) continue;
                for (int i = -2; i <= 2; i++)
                {
                    int col = x + i * stride;
                    if ((uint)col >= Width) continue;
                    ref readonly var band = ref Map[row * Width + col];
                    if (band.High == 0 || (band.High - 1) * HeightUnit < y) continue;
                    float gap = Math.Max(0, (band.Low - 1) * HeightUnit - y);
                    near += (3 - Math.Abs(i)) * (3 - Math.Abs(j)) / (1 + 22 * gap);
                }
            }

            // Look back (-Z) towards the broad fire. Test the vertical span
            // along five spreading rays. The penumbra grows with height.
            float cast = 0;
            for (int i = -2; i <= 2; i++)
            {
                float hit = 0;
                for (int k = 1; k <= 6; k++)
                {
                    int back = k * (k + 1) / 2;
                    int row = z - back, col = x + i * ((k + 1) / 2);
                    if (row < 0) break;
                    if (row >= Depth || (uint)col >= Width) continue;
                    ref readonly var band = ref Map[row * Width + col];
                    if (band.High == 0) continue;
                    float h = back * Pitch;
                    float low = (band.Low - 1) * HeightUnit - y;
                    float high = (band.High - 1) * HeightUnit - y;
                    float overlap = Math.Min(high - .64f * h, 1.95f * h - low);
                    float soft = .008f + .27f * h;
                    hit = Math.Max(hit, Math.Clamp(.5f + overlap / soft, 0, 1) * (1 - 5.6f * h));
                    if (hit > .84f) break;
                }
                cast += hit * (3 - Math.Abs(i));
            }
            return near * (.62f / 81) + cast * (.56f / 9);
        }
    }

    internal void ShadePlate(ForwardVertex[] vertices, Vector4[] tint, Vector3 movedBy, bool large)
    {
        var lifted = drag.Moved ? drag.Seat : null;
        for (int n = 0; n < vertices.Length; n++)
        {
            tint[n].X = 1;
            if (vertices[n].Normal.Y <= 0 || served.Count == 0) continue;
            var p = vertices[n].Position + movedBy;
            var (x, z) = Column(p);
            float dark = 0;
            foreach (var seat in served.Values)
            {
                if (lifted != null && lifted.With(seat)) continue;
                dark = Math.Max(dark, seat.Occlusion(x, z, p.Y, large ? 2 : 1));
            }
            tint[n].X = Math.Max(.16f, 1 - dark);
        }
        PlateShadeDirty = false;
    }
}

public sealed partial class MeatDish
{
    internal ForwardMesh ShadedWood(string hash, MeatSoft soft)
    {
        bool fresh = reshape || wood == null;
        var mesh = Wood(hash);
        if (!soft.PlateShadeDirty && (!fresh || soft.ServedCount == 0)) return mesh;
        // A mesh hands out copies of its arrays, so the tint has to be given back even
        // to newly carved wood. No shadow mesh or texture.
        var tint = mesh.VertexColors!.ToArray();
        soft.ShadePlate(mesh.Vertices, tint, Moved, LongPlate);
        return wood = mesh with { VertexColors = tint };
    }
}

internal sealed partial class MeatScene
{
    private Vector4 stoneFootprint;
    private ForwardMesh[] HuntWithPlate(ForwardMesh[] parts)
    {
        if (!PlateOut) return parts;
        var d = Dish!;
        // The slab has very few vertices in its centre. Send the footprint
        // through its existing colour channels and soften the edge per pixel.
        var mark = new Vector4(.5f + d.Middle.X * .25f, .5f + d.Middle.Y * .25f,
            .10f + d.Half.X * .25f, d.LongPlate ? .20f + d.Half.Y * .25f : .10f);
        if (stoneFootprint == mark) return parts;
        for (int i = 0; i < parts.Length; i++)
        {
            var slab = parts[i];
            if (slab.Id != "hunt-rock") continue;
            var tint = new Vector4[slab.Vertices.Length];
            Array.Fill(tint, Vector4.Clamp(mark, new(.06f), new(.94f)));
            boxes.Remove(slab);
            parts[i] = slab with { VertexColors = tint };
            stoneFootprint = mark;
            break;
        }
        return parts;
    }
}
