using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;

namespace GuineaHerd;

readonly record struct Spot(float X, float Y, float Z, float Depth, int Coat, bool Eye, int Part = 1, int Frame = 0)
{
    public void Target(float x, float z, float dx, float dz, out float tx, out float tz)
    {
        tx = Bound(x + X*dz + Z*dx);
        tz = Bound(z - X*dx + Z*dz);
    }
}

sealed class Positions
{
    public readonly Spot[] Spots;
    public readonly float Size, Layer;
    public const int Brown = 0, Black = 1, Cream = 2, White = 3;

    public readonly float PackedRadius;
    readonly int[] spawnCoats;
    public readonly int SurfaceCount, LiningCount;

    public Positions(int count)
    {
        Size = Scale(count);
        Layer = Min(.115f,.25f*Size);
        var shell = new Shell(count, Size, Layer);
        PackedRadius = shell.Radius;
        Spots = new Spot[count];
        int n = shell.Visible.Count;
        shell.Visible.CopyTo(Spots);
        // Only the core may be thinned. Keep a full outer layer and its matching lining.
        if (n < count)
        {
            var core = new List<Spot>(count-n);
            float pitch = .17f;
            do
            {
                core.Clear();
                for (float z = -GiantLength*Size*.5f; z<GiantLength*Size*.5f; z+=pitch)
                {
                    float u = .5f-z/(GiantLength*Size);
                    var section = Profile.At(u);
                    float rx = section.Radius*GiantWidth*Size/.6f;
                    float ry = (section.Back-section.Belly)*GiantHeight*Size/.96f;
                    float cy = (section.Back+section.Belly)*GiantHeight*Size/.96f;
                    if (Min(rx,ry) <= 2*Layer || (.5f-Abs(u-.5f))*GiantLength*Size <= 2*Layer) continue;
                    for (float x = -rx; x<rx; x+=pitch)
                    for (float y = cy-ry; y<cy+ry; y+=pitch)
                    {
                        float depth = (1-Sqrt(x*x/(rx*rx)+(y-cy)*(y-cy)/(ry*ry)))*Min(rx,ry);
                        if (depth <= 2*Layer) continue;
                        core.Add(new Spot(x,y-Height/2,z,depth,core.Count%4,false));
                    }
                }
                pitch *= .90f;
            } while (core.Count < count-n);
            for (int i = 0; i<count-n; i++)
                Spots[n+i] = core[(int)((2L*i+1)*core.Count/(2L*(count-n)))];
        }
        Array.Sort(Spots,(a,b) => a.Depth.CompareTo(b.Depth));
        // Freeze the original per-row shuffle before separating skin and backing.
        spawnCoats=Array.ConvertAll(Spots,p=>p.Coat);
        if (count>=1000)
        {
            _=new Surface(Spots,Size,Layer);
            Array.Sort(Spots,(a,b) => a.Depth.CompareTo(b.Depth));
        }
        foreach (var p in Spots)
        {
            if (p.Depth>2*Layer) break;
            if (p.Part is >=7 and <=10) LiningCount++;
            else SurfaceCount++;
        }
    }

    public int[] Coats(int count)
    {
        var result = new int[count];
        for (int i = 0; i < count; i++)
        {
            int first = i - i % Spots.Length;
            int j = first + (int)(Noise(i+919) * (i-first+1));
            result[i] = result[j];
            result[j] = spawnCoats[i-first];
        }
        return result;
    }
}
