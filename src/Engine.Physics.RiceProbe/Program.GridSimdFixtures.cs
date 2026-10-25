using System.Numerics;
using System.Runtime.Intrinsics.X86;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics.Grains;
using Engine.Physics;

internal sealed record GridSimdFixtureReport(bool Passed, bool Avx2, int MaskCases, int RoundingCases,
    int RosterCases, int CapacityCases, int RefusalCases, string Scope, string[] Failures);
[JsonSerializable(typeof(GridSimdFixtureReport))]
internal partial class GridSimdJson : JsonSerializerContext { }

internal static partial class Program
{
    private static string? GridSimdError(Action action)
    {
        try { action(); return null; }
        catch (RigidBodyException e) { return e.Code; }
        catch (OverflowException) { return "OverflowException"; }
    }

    private static int RunGridSimdFixtures(string output)
    {
        var access = new PreparationAccess(); var failures = new List<string>();
        var mask = access.Method("SphereGridMask4", 6).CreateDelegate<Func<GrainVector,GrainVector,GrainVector,GrainVector,GrainVector,long,uint>>();
        var cutoff = access.Method("SphereGridDistanceCutoff", 1).CreateDelegate<Func<long,long>>();
        int masks = 0, rounding = 0, rosters = 0, capacities = 0, refusals = 0;
        const long unit = 65536, cell = 3 * unit / 5;
        void Check(string name, bool good) { if (!good) failures.Add(name); }
        BigInteger Round(BigInteger value)
        {
            BigInteger q=BigInteger.DivRem(value,unit,out var r);
            return q+(r>unit/2 || r==unit/2 && !q.IsEven ? 1 : 0);
        }
        bool Hit(GrainVector p,GrainVector q)
        {
            BigInteger x=(BigInteger)q.XRaw-p.XRaw,y=(BigInteger)q.YRaw-p.YRaw,z=(BigInteger)q.ZRaw-p.ZRaw;
            return BigInteger.Abs(x)<=cell && BigInteger.Abs(y)<=cell && BigInteger.Abs(z)<=cell
                && Round(x*x+y*y+z*z)<=Round((BigInteger)cell*cell);
        }
        void MaskCase(string name,GrainVector p,GrainVector a,GrainVector b,GrainVector c,GrainVector d)
        {
            if (!Avx2.IsSupported) return;
            uint expected=(Hit(p,a)?1u:0)|(Hit(p,b)?2u:0)|(Hit(p,c)?4u:0)|(Hit(p,d)?8u:0);
            Check(name,mask(p,a,b,c,d,cell)==expected);masks++;
        }
        MaskCase("inclusive-cell",default,new(cell,0,0),new(-cell,0,0),new(cell,1,0),new(cell,300,0));
        MaskCase("axis-reject",default,new(cell+1,0,0),new(0,-cell-1,0),new(0,0,cell+1),default);
        MaskCase("distance-corners",default,new(cell,cell,0),new(-cell,0,-cell),new(128,128,0),new(-128,-128,0));
        long maximum=1024*cell;
        MaskCase("range-proof",new(-maximum,-maximum,-maximum),new(maximum-1,maximum-1,maximum-1),
            new(-maximum+1,-maximum+2,-maximum+3),new(-maximum+cell,-maximum,-maximum),new(maximum-1,0,-maximum));
        var random=new Random(0x47524944);
        for(int i=0;i<256;i++)
        {
            var p=new GrainVector(random.NextInt64(-maximum,maximum),random.NextInt64(-maximum,maximum),random.NextInt64(-maximum,maximum));
            GrainVector Q()=>new(p.XRaw+random.NextInt64(-2*cell,2*cell),p.YRaw+random.NextInt64(-2*cell,2*cell),p.ZRaw+random.NextInt64(-2*cell,2*cell));
            MaskCase("random-"+i,p,Q(),Q(),Q(),Q());
        }
        foreach(long n in new long[]{0,1,2,13,14,(long)Round((BigInteger)cell*cell)})
        foreach(long offset in new long[]{-1,0,1})
        {
            long square=n*unit+unit/2+offset;
            Check("round-cutoff-"+n+"-"+offset,(square<=cutoff(n))==(Round(square)<=n));rounding++;
        }
        (RiceGrainWorld World,GrainVector[] Points) World(int count,bool simd)
        {
            var w=new RiceGrainWorld(count,RiceSolverMode.SphereAdaptive,RiceCollisionShape.Sphere, 64);
            access.Set(w,"sphereGridSimdEnabled",simd);
            return (w,access.Get<GrainVector[]>(w,"candidatePosition"));
        }
        void Roster(string name,int count,Func<int,GrainVector> point)
        {
            var (a,pa)=World(count,false);var(b,pb)=World(count,true);
            for(int i=0;i<count;i++)pa[i]=pb[i]=point(i);
            var buildA=access.Method("BuildPairs",1).CreateDelegate<Action<GrainVector[]>>(a);
            var buildB=access.Method("BuildPairs",1).CreateDelegate<Action<GrainVector[]>>(b);
            string? ea=GridSimdError(()=>buildA(pa)),eb=GridSimdError(()=>buildB(pb));
            int ca=access.Get<int>(a,"pairCount"),cb=access.Get<int>(b,"pairCount");
            Check(name+"-error",ea==eb);Check(name+"-count",ca==cb);
            Check(name+"-ordered-prefix",access.Get<(int,int)[]>(a,"pairs").AsSpan(0,ca).SequenceEqual(access.Get<(int,int)[]>(b,"pairs").AsSpan(0,cb)));
            Check(name+"-receipt-cleared",access.Get<GrainVector[]?>(b,"sphereGridPreparedPositions") is null);rosters++;
        }
        foreach(int count in new[]{1,4,5,6,7,8,9,16,63,64,65,128})
            Roster("dense-tail-"+count,count,i=>new((i%5)*31,(i%3)*47,(i%7)*13));
        Roster("negative-cells",128,i=>new(-i%11*cell/4,-i%7*cell/5,-i%5*cell/6));
        Roster("far-cells",128,i=>new((i%16)*3*cell,(i/16)*3*cell,0));
        Roster("upper-boundary",5,i=>new(i==0?1023*cell-1:1023*cell,0,0));
        Roster("lower-boundary",5,i=>new(-1024*cell,0,0));
        Roster("grid-key-refusal",5,i=>new(i==4?1024*cell:0,0,0));
        if (Avx2.IsSupported)
        for(int remaining=0;remaining<=4;remaining++)
        {
            var(a,pa)=World(5,false);var(b,pb)=World(5,true);Array.Clear(pa);Array.Clear(pb);
            var ga=access.Get<GrainGrid>(a,"grid");var gb=access.Get<GrainGrid>(b,"grid");ga.Build(pa);gb.Build(pb);
            int start=65536-remaining;access.Set(a,"pairCount",start);access.Set(b,"pairCount",start);
            var append=access.Method("AppendSphereGridPair",4).CreateDelegate<Action<GrainVector[],int,int,long>>(a);
            var chain=access.Method("AppendSphereGridChain4",4).CreateDelegate<Action<GrainVector[],int,int,long>>(b);
            string? ea=GridSimdError(()=>{for(int j=1;j<5;j++)append(pa,0,j,cell);});
            string? eb=GridSimdError(()=>chain(pb,0,1,cell));
            int ca=access.Get<int>(a,"pairCount"),cb=access.Get<int>(b,"pairCount");
            Check("capacity-"+remaining,ea==eb && ca==cb && access.Get<(int,int)[]>(a,"pairs").AsSpan(start,ca-start).SequenceEqual(access.Get<(int,int)[]>(b,"pairs").AsSpan(start,cb-start)));capacities++;
        }
        foreach(bool simd in new[]{false,true})
        {
            var(w,_)=World(1000,simd);Array.Clear(access.Get<GrainVector[]>(w,"position"));
            byte[] save=w.Save();var stats=w.LastStatistics;var timing=w.LastTimings;var aw=w.LastAdaptiveWork;var cw=w.LastAdaptiveCoverageWork;var gw=w.LastAdaptiveGeometryWork;
            var diagnostic=w.LastCcdSubdivisionDiagnostics;
            string? error=GridSimdError(()=>w.Step(false));
            Check("refusal-code-"+simd,error=="RICE_PAIR_COUNT");
            Check("refusal-authority-"+simd,w.Save().AsSpan().SequenceEqual(save)&&w.LastStatistics==stats&&w.LastTimings==timing&&w.LastAdaptiveWork==aw&&w.LastAdaptiveCoverageWork==cw&&w.LastAdaptiveGeometryWork==gw&&ReferenceEquals(w.LastCcdSubdivisionDiagnostics,diagnostic));
            Check("refusal-receipt-"+simd,access.Get<GrainVector[]?>(w,"sphereGridPreparedPositions") is null);refusals++;
        }
        var result=new GridSimdFixtureReport(failures.Count==0,Avx2.IsSupported,masks,rounding,rosters,capacities,refusals,
            "BigInteger RNE/axis oracle, original scalar ordered grid and refusal prefix, tails/cell/key boundaries, actual Step rejected Save29/public work/timing/diagnostic retention. Only current CPU AVX2 execution; fallback source remains scalar.",failures.ToArray());
        File.WriteAllText(Path.Combine(output,"grid-simd-fixtures.json"),JsonSerializer.Serialize(result,GridSimdJson.Default.GridSimdFixtureReport));
        Console.WriteLine(JsonSerializer.Serialize(result,GridSimdJson.Default.GridSimdFixtureReport));
        return result.Passed?0:1;
    }
}
