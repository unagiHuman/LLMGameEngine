using static Engine.Numerics.Deterministic.SoftMath;
using Engine.Simulation.Fast;
using static GuineaHerd.Tuning;

namespace GuineaHerd;

sealed class Grid(Pigs p, Boss b, Positions shape, int capacity) : IFastSystem
{
    public const int Side = (int)(Field / Cell) + 4;
    public readonly int[] Heads = new int[Side*Side], Next = new int[capacity];
    readonly int[] assignments = new int[capacity], order = new int[capacity], work = new int[capacity];
    readonly uint[] keys = new uint[capacity];
    readonly byte[] preference = CoatVariants(capacity);

    // Same four draws per row as herd.ts. The second selects the cocoa/tan mix in coat.ts.
    static byte[] CoatVariants(int count)
    {
        var result=new byte[count];
        uint state=351;
        static uint NextSeed(uint x) => unchecked(x*1664525u+1013904223u);
        for (int i=0;i<count;i++)
        {
            state=NextSeed(NextSeed(state));
            float seed=state/4294967296f, shade=seed*13.71f;
            // Hold the agouti style for interior white slots.
            result[i]=(byte)((shade-(int)shade<.30f ? 1 : 0) | ((int)(seed*6)==4 ? 2 : 0));
            state=NextSeed(NextSeed(state));
        }
        return result;
    }

    readonly float radius = Radius(capacity) + .5f;
    public bool AllAssigned => shape.Spots.Length>=capacity && Now.State is Mode.Gathering or Mode.Giant;
    public Frame Now { get; private set; }

    public float Phase {get; private set;}
    float bend;

    // A single continuous spine for the outer coat, its lining and the legs.
    // The tangent turns ahead of the centre at the nose and trails it at the rump.
    public void Pose(Spot s,out float side,out float y,out float axis)
    {
        side=s.X+bend*s.Z*s.Z; axis=s.Z;
        y=s.Y;
        if (s.Part is 6 or 14) b.Feet[Foot.Index(s)].Pose(s,shape.Size,ref side,ref y,ref axis);
    }

    public void Target(Spot s,out float x,out float y,out float z)
    {
        var f=Now;
        if (bend==0 && s.Part is not (6 or 14))
        {
            s.Target(f.X,f.Z,f.Dx,f.Dz,out x,out z);
            y=s.Y;
            return;
        }
        Pose(s,out float side,out y,out float axis);
        x=Bound(f.X+side*f.Dz+axis*f.Dx);
        z=Bound(f.Z-side*f.Dx+axis*f.Dz);
    }

    public static int CellAt(float x,float z) =>
        ((int)((z+Field/2)/Cell)+1)*Side + (int)((x+Field/2)/Cell)+1;

    public int Slot(int i, int previous) => Now.Assign ? assignments[i] :
        Now.State == Mode.Scatter ? -1 : previous;

    public void Prepare(in FastSystemContext c)
    {
        Now = Frame.Predict(in c,b,shape.Size,radius);
        var f=Now;
        bend=.021f*f.Turn/(Frame.MaxTurn*shape.Size);
        float distance=(f.StepX*f.Dx+f.StepZ*f.Dz)/shape.Size;
        float advance=f.Stepping ? (distance+2.15f*Abs(f.Turn))/1.84f : 0;
        float previous=f.Stepping ? c.Read(b.Phase)[0] : 0;
        float delta=advance+Min(advance,Max(0,1-previous)*.5f);
        Phase=previous+delta;
        if (Phase>=2) Phase--;
        foreach (var foot in b.Feet) foot.Prepare(in c,in f,shape.Size,Phase,delta,advance,distance);
        var x = c.Read(p.X); var z = c.Read(p.Z); var slots = c.Read(p.Slot);
        if (Now.Assign) Assign(x,z,c.Read(p.Coat));
        if (Now.State == Mode.Burst || (AllAssigned && Now.State==Mode.Giant)) return;
        var y=c.Read(p.Y); var packed=c.Read(p.Packed);
        Array.Clear(Heads);
        for (int i = 0; i < x.Length; i++)
        {
            if (Slot(i,slots[i]) >= 0 && (Now.State!=Mode.Gathering || y[i]>Height || packed[i]>0)) continue;
            int cell = CellAt(x[i],z[i]);
            Next[i] = Heads[cell];
            Heads[cell] = i+1;
        }
    }

    void Assign(ReadOnlySpan<float> x, ReadOnlySpan<float> z, ReadOnlySpan<float> coats)
    {
        int n = x.Length, take = int.Min(n, shape.Spots.Length);
        Array.Fill(assignments,-1);
        const int cocoa = 4, agouti = 5;
        Span<int> first = stackalloc int[6];
        first.Fill(-1);
        for (int i = 0; i < n; i++)
        {
            float dx = x[i] - (Now.X-Now.StepX), dz = z[i] - (Now.Z-Now.StepZ);
            keys[i] = BitConverter.SingleToUInt32Bits(dx*dx + dz*dz);
            order[i] = i;
        }
        // Stable radix order of non-negative float32 distances. Row breaks ties.
        Span<int> bins = stackalloc int[256];
        for (int shift = 0; take < n && shift < 32; shift += 8)
        {
            bins.Clear();
            int[] src = (shift & 8) == 0 ? order : work, dst = src == order ? work : order;
            for (int i = 0; i < n; i++) bins[(byte)(keys[src[i]] >> shift)]++;
            for (int j = 0, offset = 0; j < bins.Length; j++)
            {
                int size = bins[j]; bins[j] = offset; offset += size;
            }
            for (int i = 0; i < n; i++) dst[bins[(byte)(keys[src[i]] >> shift)]++] = src[i];
        }
        for (int k = take-1; k >= 0; k--)
        {
            int i = order[k], color = (int)coats[i];
            if (color == Positions.Brown && (preference[i]&1)!=0) color = cocoa;
            if (color == Positions.White && (preference[i]&2)!=0) color = agouti;
            Next[i] = first[color]; first[color] = i;
        }
        // Reserve eyes first. Put unavoidable colour mismatches as far inside as possible.
        int pending = 0;
        for (int pass = 0; pass < 2; pass++)
        for (int j = 0; j < take; j++)
        {
            Spot s = shape.Spots[j];
            if (s.Eye != (pass == 0)) continue;
            int color = s.Coat;
            if (color == Positions.Brown && first[cocoa] >= 0 &&
                (s.Part is 2 or 8 || first[color] < 0)) color = cocoa;
            if (color == Positions.White && first[color]<0) color = agouti;
            int i = first[color];
            if (i < 0) { work[pending++] = j; continue; }
            assignments[i] = j;
            first[color] = Next[i];
        }
        foreach (int head in first)
            for (int i = head; i >= 0; i = Next[i]) assignments[i] = work[--pending];
    }

    public void Run(in FastChunk c) { }
}
