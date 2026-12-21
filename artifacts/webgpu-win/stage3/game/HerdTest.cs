using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Simulation.Fast;
using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;

namespace GuineaHerd;

static class HerdTest
{
    const int End = Hz*20, Checkpoint = Hz*4 + 48;
    sealed class Timing
    {
        readonly long[] ticks = new long[End];
        int count;
        long bytes, peak, initial;
        public void Add(long elapsed, long allocated)
        {
            if (count == 0) initial = allocated;
            ticks[count++] = elapsed;
            bytes += allocated;
            peak = long.Max(peak,allocated);
        }

        static float Ms(long value) => value * 1000f / Stopwatch.Frequency;
        public object Summary(Mode mode)
        {
            Array.Sort(ticks,0,count);
            return new { state = mode.ToString(), samples = count,
                medianMs = (Ms(ticks[(count-1)/2])+Ms(ticks[count/2]))*.5f,
                p95Ms = Ms(ticks[(count*95+99)/100-1]), maxMs = Ms(ticks[count-1]),
                allocatedBytes = bytes, firstSampleBytes = initial, laterSamplesBytes = bytes-initial, bytesPerTick = bytes/(float)count, maxBytesPerTick = peak };
        }
    }

    sealed class Cycle(int start)
    {
        public int GatherTick { get; } = start;
        public float? Reached95Seconds { get; set; }
        public float? Reached99Seconds { get; set; }
        public int Assigned { get; set; }
        public int MatchedCoats { get; set; }
        public int HiddenAtLock { get; set; }
        public int BurstTick { get; set; }
        public int AirborneAtBurst { get; set; }
        public float? GroundedSeconds { get; set; }
        public float SpreadMedianM { get; set; }
        public float Spread99M { get; set; }
    }

    sealed class Audit(Herd herd, int count)
    {
        public readonly List<Cycle> Cycles = [];
        public float WalkMetres, RunMetres;
        public float MaxDegrees, MaxSlip;
        public int TurnTicks, Detached, Contacts, QuarterTicks, ReverseTicks;
        readonly float[] plantX=new float[count], plantZ=new float[count];
        readonly bool[] planted=new bool[count], detached=new bool[count];
        public readonly List<int> ClosePairs = [];
        readonly int[] heads = new int[Grid.Side*Grid.Side], next = new int[count];
        public int MinCount = count, MaxCount = count, HiddenResidual, Below, Outside, NonFinite, AirborneResidual;
        readonly float[] distances = new float[count];

        public void Observe(int tick, Mode mode)
        {
            var w = herd.World; var p = herd.P; var b = herd.B;
            int n = w.Count(p.Table);
            MinCount = int.Min(MinCount,n); MaxCount = int.Max(MaxCount,n);
            var x = w.Current(p.X); var y = w.Current(p.Y); var z = w.Current(p.Z);
            var slot = w.Current(p.Slot); var hidden = w.Current(p.Hidden); var coat = w.Current(p.Coat);
            float bx = w.Current(b.X)[0], bz = w.Current(b.Z)[0];
            float dx = w.Current(b.Dx)[0], dz = w.Current(b.Dz)[0];
            float oldX=w.Previous(b.Dx)[0], oldZ=w.Previous(b.Dz)[0];
            float chord=Sqrt(Distance2(dx-oldX,dz-oldZ));
            float angle=chord*(1+chord*chord/24)*(180/Pi);
            MaxDegrees=Max(MaxDegrees,angle);
            bool turning=angle>.00001f && (mode is Mode.Giant or Mode.Gathering);
            if (turning) TurnTicks++;
            if (tick<4*Hz && (dz<0 || Abs(dx)>.00001f)) ReverseTicks=tick+2;
            if (tick>=7*Hz && tick<11*Hz && (dx<0 || Abs(dz)>.00001f)) QuarterTicks=tick+2-7*Hz;
            var packed=w.Current(p.Packed); var lastPacked=w.Previous(p.Packed);
            float travel = Sqrt(Distance2(bx-w.Previous(b.X)[0],bz-w.Previous(b.Z)[0]));
            if (tick < 4*Hz) WalkMetres += travel;
            if (tick >= 7*Hz && tick < 11*Hz) RunMetres += travel;
            if (tick+1 is 4*Hz or 14*Hz or 20*Hz) ClosePairs.Add(CountClosePairs(x,z));
            if (tick == 4*Hz || tick == 14*Hz) Cycles.Add(new Cycle(tick));
            Cycle? cycle = Cycles.Count > 0 ? Cycles[^1] : null;
            bool release = tick == 11*Hz || tick == 17*Hz;
            if (release) { cycle!.BurstTick = tick; Array.Clear(planted); }
            bool spread = cycle != null && cycle.BurstTick > 0 && tick+1-cycle.BurstTick == Hz*3;
            int near = 0, assigned = 0, matched = 0, air = 0, invisible = 0;
            for (int i = 0; i < n; i++)
            {
                if (!IsFinite(x[i]) || !IsFinite(y[i]) || !IsFinite(z[i])) NonFinite++;
                if (y[i] < 0) Below++;
                if (Abs(x[i]) > Field/2 || Abs(z[i]) > Field/2) Outside++;
                if (y[i] != 0) air++;
                if (hidden[i] != 0) invisible++;
                if (spread) distances[i] = Distance2(x[i]-bx,z[i]-bz);
                if (slot[i] < 0 || mode == Mode.Burst)
                {
                    if (turning && lastPacked[i]>=1 && !detached[i]) { detached[i]=true; Detached++; }
                    continue;
                }
                var s = herd.Shape.Spots[slot[i]];
                herd.Grid.Target(s,out float tx,out float ty,out float tz);
                float dy = y[i]-ty;
                float error = Distance2(x[i]-tx,z[i]-tz)+dy*dy;
                if (turning && (mode==Mode.Giant || lastPacked[i]>=1 || packed[i]>=1) && !detached[i] &&
                    (error>.001f*.001f || packed[i]<1))
                {
                    detached[i]=true;
                    Detached++;
                }
                // Track every bottom-row toe against its first planted world
                // position, including the whole turn and the straight run.
                if (s.Part==6 && s.Y<.002f)
                {
                    bool contact=packed[i]>=1 && y[i]<=s.Y+.000001f;
                    if (contact && planted[i])
                    {
                        Contacts++;
                        MaxSlip=Max(MaxSlip,Sqrt(Distance2(x[i]-plantX[i],z[i]-plantZ[i])));
                    }
                    else { plantX[i]=x[i]; plantZ[i]=z[i]; }
                    planted[i]=contact;
                }
                if (error <= .3f*.3f) near++;
                if (s.Coat == coat[i]) matched++;
                if (hidden[i] != 0 && (error != 0 || s.Depth <= 2*herd.Shape.Layer)) HiddenResidual++;
                assigned++;
            }
            if (mode is Mode.Scatter or Mode.Burst) HiddenResidual = int.Max(HiddenResidual,invisible);
            if (mode == Mode.Scatter) AirborneResidual = int.Max(AirborneResidual,air);
            if (cycle == null) return;
            if (mode is Mode.Gathering or Mode.Giant)
            {
                int target = int.Min(n,herd.Shape.Spots.Length);
                float seconds = (tick+1-cycle.GatherTick)*Dt;
                if (near*100 >= target*95) cycle.Reached95Seconds ??= seconds;
                if (near*100 >= target*99) cycle.Reached99Seconds ??= seconds;
                if (mode == Mode.Giant && w.Current(b.Age)[0] == 0)
                {
                    cycle.Assigned = assigned;
                    cycle.MatchedCoats = matched;
                    cycle.HiddenAtLock = invisible;
                }
            }
            if (release) cycle.AirborneAtBurst = air;
            if (cycle.BurstTick != 0 && air == 0) cycle.GroundedSeconds ??= (tick+1-cycle.BurstTick)*Dt;
            if (!spread) return;
            Array.Sort(distances,0,n);
            cycle.SpreadMedianM = (Sqrt(distances[(n-1)/2])+Sqrt(distances[n/2]))*.5f;
            cycle.Spread99M = Sqrt(distances[(n*99+99)/100-1]);
        }

        // Separate audit grid at the end of each scattered interval.
        int CountClosePairs(ReadOnlySpan<float> x, ReadOnlySpan<float> z)
        {
            Array.Clear(heads);
            int total = 0;
            for (int i = 0; i < x.Length; i++)
            {
                int cell = Grid.CellAt(x[i],z[i]);
                for (int row = cell-Grid.Side; row <= cell+Grid.Side; row += Grid.Side)
                for (int a = row-1; a <= row+1; a++)
                for (int link = heads[a]; link != 0; link = next[link-1])
                    if (Distance2(x[i]-x[link-1],z[i]-z[link-1]) < Length*Length) total++;
                next[i] = heads[cell]; heads[cell] = i+1;
            }
            return total;
        }

        static float Distance2(float x,float z) => x*x + z*z;
    }

    static string Hash(byte[] state) => Convert.ToHexString(SHA256.HashData(state));

    public static int Run(Options config)
    {
        var times = new Timing[] { new(),new(),new(),new() };
        byte[]? checkpoint = null;
        var hashes = new List<string>();
        Audit audit;
        int delta;
        using (var herd = new Herd(config))
        {
            audit = new Audit(herd,config.Count);
            FastWorld w = herd.World;
            for (int tick = 0; tick < End; tick++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread()+w.WorkerAllocatedBytes;
                long start = Stopwatch.GetTimestamp();
                herd.Input(Controls.Script(w.Tick));
                w.Step();
                long duration = Stopwatch.GetTimestamp()-start;
                long bytes = GC.GetAllocatedBytesForCurrentThread()+w.WorkerAllocatedBytes-before;
                Mode mode = (Mode)(int)w.Current(herd.B.State)[0];
                times[(int)mode].Add(duration,bytes);
                audit.Observe(tick,mode);
                if (config.Resume && w.Tick == Checkpoint) checkpoint = w.Save();
                if (w.Tick % Hz == 0) hashes.Add(Hash(w.Save()));
            }
            delta = w.Count(herd.P.Table)-config.Count;
        }

        bool? resumeMatches = null;
        var resumedHashes = new List<string>();
        if (checkpoint != null)
        {
            using var other = new Herd(config);
            other.World.Load(checkpoint);
            bool same = other.World.Tick == Checkpoint && Hash(checkpoint) == Hash(other.World.Save());
            while (other.World.Tick < End)
            {
                other.Input(Controls.Script(other.World.Tick));
                other.World.Step();
                if (other.World.Tick % Hz != 0) continue;
                string hash = Hash(other.World.Save());
                resumedHashes.Add(hash);
                same &= hash == hashes[(int)other.World.Tick/Hz-1];
            }
            resumeMatches = same;
        }

        string path = config.Output!;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var file = File.Create(path);
        using var json = new Utf8JsonWriter(file,new JsonWriterOptions { Indented = true });
        json.WriteStartObject();
        json.WriteNumber("count",config.Count); json.WriteNumber("giant",config.GiantCount);
        json.WriteNumber("threads",config.Threads); json.WriteNumber("hz",Hz);
        json.WriteNumber("ticks",End);
        json.WriteStartArray("timing");
#if !HERD_WASM
        for (int i = 0; i < times.Length; i++) JsonSerializer.Serialize(json,times[i].Summary((Mode)i));
#endif
        json.WriteEndArray();
#if !HERD_WASM
        json.WritePropertyName("cycles"); JsonSerializer.Serialize(json,audit.Cycles);
#endif
        json.WriteNumber("walkMetres",audit.WalkMetres);
        json.WriteNumber("runMetres",audit.RunMetres);
        float slipRatio=audit.MaxSlip/(GiantLength*Scale(config.GiantCount));
        json.WriteNumber("maxHeadingDegreesPerTick",audit.MaxDegrees);
        json.WriteNumber("reverseSeconds",audit.ReverseTicks*Dt);
        json.WriteNumber("quarterTurnSeconds",audit.QuarterTicks*Dt);
        json.WriteNumber("turnTicks",audit.TurnTicks);
        json.WriteNumber("toeContactSamples",audit.Contacts);
        json.WriteNumber("maxToeSlipMetres",audit.MaxSlip);
        json.WriteNumber("maxToeSlipBodyLengths",slipRatio);
        json.WriteNumber("detachedDuringTurn",audit.Detached);
#if !HERD_WASM
        json.WritePropertyName("pairsUnderBodyLengthAt4_14_20s"); JsonSerializer.Serialize(json,audit.ClosePairs);
#endif
        json.WriteNumber("countDelta",delta); json.WriteNumber("minCount",audit.MinCount);
        json.WriteNumber("maxCount",audit.MaxCount); json.WriteNumber("hiddenResidual",audit.HiddenResidual);
        json.WriteNumber("airborneResidual",audit.AirborneResidual);
        json.WriteNumber("belowGround",audit.Below); json.WriteNumber("outside",audit.Outside);
        json.WriteNumber("nonFinite",audit.NonFinite);
        json.WriteNumber("hashInterval",Hz);
#if !HERD_WASM
        json.WritePropertyName("sha256"); JsonSerializer.Serialize(json,hashes);
#endif
        if (resumeMatches.HasValue)
        {
            json.WriteNumber("resumeTick",Checkpoint); json.WriteBoolean("resumeMatches",resumeMatches.Value);
#if !HERD_WASM
            json.WritePropertyName("resumedSha256"); JsonSerializer.Serialize(json,resumedHashes);
#endif
        }
        json.WriteEndObject();
        return resumeMatches==false || audit.MaxDegrees>150f/Hz+.0001f || audit.TurnTicks==0 ||
            (config.Count>=config.GiantCount && config.GiantCount>=10000 && audit.Contacts==0) ||
            slipRatio>.05f || audit.Detached!=0 ? 1 : 0;
    }
}
