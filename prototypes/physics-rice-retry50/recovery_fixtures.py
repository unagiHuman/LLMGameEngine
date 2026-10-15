"""Focused private recovery fixtures, added to the Refined fixture entry."""
from pathlib import Path
ENTRY='src/Engine.Physics.RiceProbe/Program.RefinedFixtures.cs'
FILE='src/Engine.Physics.RiceProbe/Program.RetryRecoveryFixtures.cs'
FIXTURE=r'''using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics.Grains;

internal sealed record RetryRecoveryFixtureReport(bool Passed, int Cases, int LateRecoveryEpisodes, string[] Failures);
[JsonSerializable(typeof(RetryRecoveryFixtureReport))]
internal partial class RetryRecoveryFixtureJson : JsonSerializerContext { }

internal static partial class Program
{
    private static int RunRetryRecoveryFixtures(string output)
    {
        const long s = 65536;
        var access=new PreparationAccess(); var failures=new List<string>(); int cases=0, lateEpisodes=0;
        object Get(RiceGrainWorld w,string name)=>access.Get<object>(w,name);
        void Set(RiceGrainWorld w,string name,object value)=>access.Set(w,name,value);
        object? Call(RiceGrainWorld w,string name,params object[] args)=>access.Invoke(w,name,args);
        void Check(bool value,string name){cases++;if(!value)failures.Add(name);}
        void Row(Array rows,int slot,int a,int b)
        {
            object row=Activator.CreateInstance(access.RowType)!;
            void Field(string name,object v)=>access.Row(name).SetValue(row,v);
            Field("A",a);Field("B",b);Field("Direction",GrainVector.UnitX);Field("TargetRaw",0L);
            Field("ImpulseRaw",0L);Field("InverseMassRaw",s/2);Field("Prepared",true);rows.SetValue(row,slot);
        }
        long Impulse(Array rows,int slot)=>(long)access.Row("ImpulseRaw").GetValue(rows.GetValue(slot))!;
        RiceGrainWorld Setup(bool chain)
        {
            var w=new RiceGrainWorld(8,RiceSolverMode.SphereAdaptive,RiceCollisionShape.Sphere,50,RiceBowlMotionProfile.TickAligned50,RiceAdaptiveSolverProfile.Refined);
            w.Step(false); Call(w,"BeginAdaptiveSupport"); Call(w,"ResetRetryRecoveryWork");
            var rows=(Array)Get(w,"sphereNormalRows");var active=(int[])Get(w,"activePersistent");var flags=(bool[])Get(w,"activePersistentFlags");Array.Clear(flags);
            int count=chain?3:2;Set(w,"activePersistentCount",count);
            for(int i=0;i<count;i++){active[i]=i;flags[i]=true;Row(rows,i,chain?i:2*i,chain?i+1:2*i+1);}
            var gaps=(long[])Get(w,"persistentGaps");for(int i=0;i<count;i++)gaps[i]=-2000;
            var v=(GrainVector[])Get(w,"candidateVelocity");Array.Clear(v);v[0]=new(s,0,0);v[1]=new(-s,0,0);
            if(chain){v[2]=new(-s,0,0);v[3]=new(-s,0,0);}else{v[2]=new(123,456,789);v[3]=new(321,654,987);}
            Call(w,"PrepareRetryRecoveryGraph");return w;
        }
        var simple=Setup(false);var sv=(GrainVector[])Get(simple,"candidateVelocity");var sr=(Array)Get(simple,"sphereNormalRows");
        GrainVector untouched2=sv[2],untouched3=sv[3];long momentum=sv[0].XRaw+sv[1].XRaw;
        bool changed=(bool)Call(simple,"SolveRetryRecoveryRows",0,new GrainScalar(1311))!;
        Check(changed && Impulse(sr,0)>0 && Impulse(sr,0)<=512*s,"single-pair-impulse");
        Check(sv[0].XRaw+sv[1].XRaw==momentum && sv[1].XRaw-sv[0].XRaw>=-1,"single-pair-momentum-and-speed");
        Check(sv[2]==untouched2 && sv[3]==untouched3 && Impulse(sr,1)==0,"disconnected-row-untouched");
        Check((long)Get(simple,"auditLoadRetryExtraChecks")<=2 && (long)Get(simple,"auditLoadRetryAffectedBodies")==2,"single-pair-work-bound");
        Check((long)Get(simple,"auditLoadRetryGraphBuildRows")==2,"cold-graph-accounted");

        var chain=Setup(true);var cv=(GrainVector[])Get(chain,"candidateVelocity");long total=cv.Take(4).Sum(v=>v.XRaw);
        Check((bool)Call(chain,"SolveRetryRecoveryRows",0,new GrainScalar(1310))!,"chain-changed");
        Check(cv.Take(4).Sum(v=>v.XRaw)==total,"chain-momentum");
        Check((long)Get(chain,"auditLoadRetryAffectedBodies")==4 && (long)Get(chain,"auditLoadRetryExtraChecks")<=6,"chain-propagation-and-two-pass-bound");
        var budget=Setup(true);Set(budget,"auditLoadRetryExtraChecks",1024L);var bv=(GrainVector[])Get(budget,"candidateVelocity");var copy=(GrainVector[])bv.Clone();
        Check(!(bool)Call(budget,"SolveRetryRecoveryRows",0,new GrainScalar(1311))! && bv.AsSpan().SequenceEqual(copy),"step-budget-no-write");
        Check((long)Get(budget,"auditLoadRetryBudgetFailures")==1,"step-budget-diagnostic");
        var partial=Setup(true);Set(partial,"auditLoadRetryExtraChecks",1023L);
        Check(!(bool)Call(partial,"SolveRetryRecoveryRows",0,new GrainScalar(1311))! && (long)Get(partial,"auditLoadRetryExtraChecks")==1024,"midpass-budget-bounded");
        // Stale/absent witness cannot trigger a new solve, nor can Compatible.
        var noWitness=Setup(false);var nv=(GrainVector[])Get(noWitness,"candidateVelocity");copy=(GrainVector[])nv.Clone();
        bool no=(bool)Call(noWitness,"TryRetryRecovery",new GrainScalar(1311),100*s,100L,(int)s,default(GrainBowlPose),0,0)!;
        Check(!no && nv.AsSpan().SequenceEqual(copy) && (long)Get(noWitness,"auditLoadRetryEpisodes")==0,"missing-witness-noop");
        var compatible=new RiceGrainWorld(8,RiceSolverMode.SphereAdaptive,RiceCollisionShape.Sphere,50);
        Check(((Array)Get(compatible,"retryRecoveryCurrent")).Length==0,"compatible-no-scratch");

        string input=Environment.GetEnvironmentVariable("RICE_RETRY_FIXTURE_INPUT")??throw new InvalidOperationException("RICE_RETRY_FIXTURE_INPUT required");
        byte[] seed=File.ReadAllBytes(input);var late=RiceGrainWorld.Load(seed);
        // A private invalid axis is a fault injection after successful Load.
        // Sphere dynamics ignore this axis until the final authority check.
        // It forces a real late RICE_AXIS_NORM after recovery has run, without
        // adding a special failure branch to the numerical implementation.
        var axes=(GrainVector[])Get(late,"axis");axes[0]=new(0,2*s,0);
        byte[] before=late.Save();var stats=late.LastStatistics;var work=late.LastAdaptiveWork;var coverage=late.LastAdaptiveCoverageWork;var geometry=late.LastAdaptiveGeometryWork;var timings=late.LastTimings;
        string? failure=null;try{late.Step(true);}catch(Exception e){failure=e.Message;}
        lateEpisodes=checked((int)(long)Get(late,"auditLoadRetryEpisodes"));
        Check(failure is not null && failure.Contains("RICE_AXIS_NORM",StringComparison.Ordinal) && lateEpisodes>0,"late-refusal-after-recovery");
        Check(before.AsSpan().SequenceEqual(late.Save()) && late.LastStatistics==stats && late.LastAdaptiveWork==work && late.LastAdaptiveCoverageWork==coverage && late.LastAdaptiveGeometryWork==geometry && late.LastTimings==timings,"late-refusal-public-state-held");
        var baseline=RiceGrainWorld.Load(seed);Set(baseline,"retryRecoveryEnabled",false);baseline.Step(true);
        var recovered=RiceGrainWorld.Load(seed);recovered.Step(true);
        Check((long)Get(baseline,"auditLoadRetryEpisodes")==0 && (long)Get(recovered,"auditLoadRetryEpisodes")>0,"off-on-actual-trial-reach");
        Check((long)Get(recovered,"auditLoadRetryExtraChecks")<=1024 && (long)Get(recovered,"auditLoadRetryEpisodes")<=2 && (long)Get(recovered,"auditLoadRetryRevalidations")<=2,"actual-step-budget");
        var report=new RetryRecoveryFixtureReport(failures.Count==0,cases,lateEpisodes,failures.ToArray());
        File.WriteAllText(Path.Combine(output,"retry-recovery-fixtures.json"),JsonSerializer.Serialize(report,RetryRecoveryFixtureJson.Default.RetryRecoveryFixtureReport));
        Console.WriteLine($"retry recovery {report.Passed} cases={cases} lateEpisodes={lateEpisodes}");return report.Passed?0:1;
    }
}
'''
def changes(root):
    before=(root/ENTRY).read_text();anchor='''    private static int RunRefinedFixtures(string output)
    {''';assert before.count(anchor)==1
    return {ENTRY:(before,before.replace(anchor,anchor+'\n        if (RunRetryRecoveryFixtures(output) != 0) return 1;')),FILE:('',FIXTURE)}
