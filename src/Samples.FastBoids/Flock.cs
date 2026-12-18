using Engine.Physics.SoftStep;
using Engine.Simulation.Fast;

namespace Samples.FastBoids;

/// <summary>
/// The J12 flock on the ECS fast path: N boids in one table, one system. Rules as J12 (artifacts/js-backend/j12): the
/// first 8 neighbours within 1 m over the 27 grid cells around (z, y, x order, rows in a cell by row), separation,
/// alignment, cohesion, a force back into the cube, a speed between 1 and 3, facing the velocity. Only the number format
/// differs: float32 with the SoftStep rules instead of Q32.32. Every boid reads the tick-start state of all boids.
/// </summary>
public sealed class Flock : IDisposable
{
    public const float Density = 2f, Radius = 1f, SepRadius = 0.35f, WSep = 20f, WAlign = 1f, WCoh = 0.8f, KBound = 2f, VMax = 3f, VMin = 1f, Dt = 1f / 64f;
    public const int MaxNeighbours = 8;

    public readonly FastWorld World;
    public readonly FastTable Boids;
    public readonly FastColumn<float> Px, Py, Pz, Vx, Vy, Vz, Qx, Qy, Qz, Qw;
    public readonly int Count, G;
    public readonly float Side;
    private readonly FlockSystem system;

    /// <summary>Neighbours found by all boids in the last tick (sum of per-chunk counts in chunk order).</summary>
    public long LastNeighbours => system.Found;

    public Flock(int count, int threads = 1, int chunkRows = 1024)
    {
        if (count < 1) throw new ArgumentOutOfRangeException(nameof(count));
        Count = count;
        Side = Cbrt(count / Density);
        var b = new FastWorldBuilder();
        var t = b.Table("boid", count);
        Px = t.Float("px"); Py = t.Float("py"); Pz = t.Float("pz");
        Vx = t.Float("vx"); Vy = t.Float("vy"); Vz = t.Float("vz");
        Qx = t.Float("qx"); Qy = t.Float("qy"); Qz = t.Float("qz"); Qw = t.Float("qw", 1f);
        Boids = t.Handle;
        float hg = Side / 2f + 2f;
        G = SoftMath.ToInt32Saturating(2f * hg);
        if (G < 2f * hg) G++;
        system = new FlockSystem(this, -hg, Side / 2f, count);
        b.System("flock", Boids, system, [Px, Py, Pz, Vx, Vy, Vz], [Px, Py, Pz, Vx, Vy, Vz, Qx, Qy, Qz, Qw], chunkRows);
        World = b.Build(threads);
        for (int i = 0; i < count; i++)
        {
            var e = World.Create(Boids);
            float x = (U(i, 0) - 0.5f) * Side, y = (U(i, 1) - 0.5f) * Side, z = (U(i, 2) - 0.5f) * Side;
            float dx = U(i, 3) - 0.5f, dy = U(i, 4) - 0.5f, dz = U(i, 5) - 0.5f;
            float l = SoftMath.Sqrt(dx * dx + dy * dy + dz * dz) + 1e-9f;
            World.Set(e, Px, x); World.Set(e, Py, y); World.Set(e, Pz, z);
            World.Set(e, Vx, 2f * dx / l); World.Set(e, Vy, 2f * dy / l); World.Set(e, Vz, 2f * dz / l);
        }
    }

    /// <summary>The J12 integer hash (the Chrome page has the same with Math.imul).</summary>
    public static uint Hash(uint x) { x ^= x >> 16; x *= 0x7feb352d; x ^= x >> 15; x *= 0x846ca68b; x ^= x >> 16; return x; }
    /// <summary>A uniform value in [0, 1): the hash scaled by 2^-32 (one rounding).</summary>
    public static float U(int i, int k) => (float)Hash((uint)(i * 8 + k) + 0x9e3779b9u) * 2.32830644e-10f;

    /// <summary>Cube root by bisection (fixed 64 halvings: the same bits everywhere).</summary>
    private static float Cbrt(float v)
    {
        float lo = 0f, hi = v > 1f ? v : 1f;
        for (int i = 0; i < 64; i++)
        {
            float mid = (lo + hi) * 0.5f;
            if (mid * mid * mid < v) lo = mid; else hi = mid;
        }
        return hi;
    }

    public void Step() => World.Step();
    public void Dispose() => World.Dispose();

    private sealed class FlockSystem(Flock f, float origin, float half, int capacity) : IFastSystem
    {
        private static readonly float R2 = Radius * Radius, RS2 = SepRadius * SepRadius, VMax2 = VMax * VMax, VMin2 = VMin * VMin;
        private static readonly float[] Inv = [0f, 1f / 1f, 1f / 2f, 1f / 3f, 1f / 4f, 1f / 5f, 1f / 6f, 1f / 7f, 1f / 8f];
        private readonly int[] cellStart = new int[f.G * f.G * f.G + 1], cellItems = new int[capacity], cellOf = new int[capacity];
        private long[] found = new long[64];
        public long Found;

        private int Cell(float p)
        {
            int c = SoftMath.ToInt32Saturating(p - origin);
            return c < 0 ? 0 : c >= f.G ? f.G - 1 : c;
        }

        // Counting sort of the rows into the cells, stable (row order inside a cell).
        public void Prepare(in FastSystemContext ctx)
        {
            var px = ctx.Read(f.Px); var py = ctx.Read(f.Py); var pz = ctx.Read(f.Pz);
            int n = px.Length, g = f.G;
            Array.Clear(cellStart);
            for (int i = 0; i < n; i++)
            {
                int c = (Cell(pz[i]) * g + Cell(py[i])) * g + Cell(px[i]);
                cellOf[i] = c; cellStart[c + 1]++;
            }
            for (int c = 0; c < cellStart.Length - 1; c++) cellStart[c + 1] += cellStart[c];
            for (int i = 0; i < n; i++) cellItems[cellStart[cellOf[i]]++] = i;
            for (int c = cellStart.Length - 1; c > 0; c--) cellStart[c] = cellStart[c - 1];
            cellStart[0] = 0;
            if (found.Length < ctx.ChunkCount) found = new long[ctx.ChunkCount * 2];
        }

        public void Run(in FastChunk chunk)
        {
            var px = chunk.Read(f.Px); var py = chunk.Read(f.Py); var pz = chunk.Read(f.Pz);
            var vx = chunk.Read(f.Vx); var vy = chunk.Read(f.Vy); var vz = chunk.Read(f.Vz);
            var opx = chunk.Write(f.Px); var opy = chunk.Write(f.Py); var opz = chunk.Write(f.Pz);
            var ovx = chunk.Write(f.Vx); var ovy = chunk.Write(f.Vy); var ovz = chunk.Write(f.Vz);
            var oqx = chunk.Write(f.Qx); var oqy = chunk.Write(f.Qy); var oqz = chunk.Write(f.Qz); var oqw = chunk.Write(f.Qw);
            int g = f.G;
            long foundSum = 0;
            for (int r = 0; r < chunk.Count; r++)
            {
                int self = chunk.Start + r;
                float x = px[self], y = py[self], z = pz[self], wx = vx[self], wy = vy[self], wz = vz[self];
                float ax = 0f, ay = 0f, az = 0f;
                int count = 0;
                float sumVx = 0f, sumVy = 0f, sumVz = 0f, sumDx = 0f, sumDy = 0f, sumDz = 0f, sepX = 0f, sepY = 0f, sepZ = 0f;
                int ccx = Cell(x), ccy = Cell(y), ccz = Cell(z);
                for (int dz = -1; dz <= 1 && count < MaxNeighbours; dz++)
                {
                    int zz = ccz + dz; if ((uint)zz >= (uint)g) continue;
                    for (int dy = -1; dy <= 1 && count < MaxNeighbours; dy++)
                    {
                        int yy = ccy + dy; if ((uint)yy >= (uint)g) continue;
                        for (int dx = -1; dx <= 1 && count < MaxNeighbours; dx++)
                        {
                            int xx = ccx + dx; if ((uint)xx >= (uint)g) continue;
                            int cell = (zz * g + yy) * g + xx;
                            for (int k = cellStart[cell], e = cellStart[cell + 1]; k < e; k++)
                            {
                                int j = cellItems[k]; if (j == self) continue;
                                float ex = px[j] - x, ey = py[j] - y, ez = pz[j] - z;
                                if (ex > 1f || ex < -1f || ey > 1f || ey < -1f || ez > 1f || ez < -1f) continue;
                                float d2 = ex * ex + ey * ey + ez * ez;
                                if (d2 >= R2) continue;
                                sumVx += vx[j]; sumVy += vy[j]; sumVz += vz[j]; sumDx += ex; sumDy += ey; sumDz += ez;
                                if (d2 < RS2) { sepX -= ex; sepY -= ey; sepZ -= ez; }
                                if (++count == MaxNeighbours) break;
                            }
                        }
                    }
                }
                foundSum += count;
                if (count > 0)
                {
                    float inv = Inv[count];
                    ax += WAlign * (sumVx * inv - wx) + WCoh * (sumDx * inv) + WSep * sepX;
                    ay += WAlign * (sumVy * inv - wy) + WCoh * (sumDy * inv) + WSep * sepY;
                    az += WAlign * (sumVz * inv - wz) + WCoh * (sumDz * inv) + WSep * sepZ;
                }
                ax += Bound(x); ay += Bound(y); az += Bound(z);
                wx += ax * Dt; wy += ay * Dt; wz += az * Dt;
                float s2 = wx * wx + wy * wy + wz * wz;
                float nx = 0f, ny = 0f, nz = 1f;
                if (s2 > 0f)
                {
                    float sp = SoftMath.Sqrt(s2);
                    if (sp < 0.0625f) { wx = 0f; wy = 0f; wz = VMin; }
                    else
                    {
                        float invS = 1f / sp;
                        nx = wx * invS; ny = wy * invS; nz = wz * invS;
                        if (s2 > VMax2) { wx = nx * VMax; wy = ny * VMax; wz = nz * VMax; }
                        else if (s2 < VMin2) { wx = nx * VMin; wy = ny * VMin; wz = nz * VMin; }
                    }
                }
                else wz = VMin;
                x += wx * Dt; y += wy * Dt; z += wz * Dt;
                // Facing the velocity: the rotation from +Z to n, normalize(-ny, nx, 0, 1 + nz).
                float qx = -ny, qy = nx, qw = 1f + nz;
                float n2 = qx * qx + qy * qy + qw * qw;
                if (n2 < 0.01f) { qx = 0f; qy = 1f; qw = 0f; }
                else { float iq = SoftMath.InverseSqrt(n2); qx *= iq; qy *= iq; qw *= iq; }
                opx[r] = x; opy[r] = y; opz[r] = z; ovx[r] = wx; ovy[r] = wy; ovz[r] = wz;
                oqx[r] = qx; oqy[r] = qy; oqz[r] = 0f; oqw[r] = qw;
            }
            found[chunk.Index] = foundSum;
        }

        public void Finish(in FastSystemContext ctx)
        {
            long sum = 0;
            for (int i = 0; i < ctx.ChunkCount; i++) sum += found[i];
            Found = sum;
        }

        private float Bound(float p) => p > half ? -KBound * (p - half) : p < -half ? KBound * (-half - p) : 0f;
    }
}
