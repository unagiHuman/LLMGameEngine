using Engine.Core.Jobs;
using System.Runtime.ExceptionServices;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Samples.SoftMeat;

public sealed record SoftMeatJobDiagnostics(long TopologyRevision,int Nodes,int Tets,
    int WaveCount,int MaximumWaveWidth,double AverageWaveWidth,int ParallelWaveCount,
    int WorkerCount,int[] GraphJobCounts,int DispatchesLastStep,long ScheduledSteps,long SerialSteps,
    string ExecutionMode,int ComponentCount,int ParallelBatches);

public sealed record SoftMeatJobBatchTiming(int Batch,int TetCount,bool Started,bool Finished,
    int ManagedThreadIdBegin,int ManagedThreadIdEnd,uint NativeThreadIdBegin,uint NativeThreadIdEnd,
    int ProcessorBegin,int ProcessorEnd,double[] TetWorkWallMs,double[] PhaseWaitWallMs,
    ulong[] TetWorkCycles,bool[] CycleReadsSucceeded)
{
    internal SoftMeatJobBatchTiming Copy()=>this with{
        TetWorkWallMs=(double[])TetWorkWallMs.Clone(),PhaseWaitWallMs=(double[])PhaseWaitWallMs.Clone(),
        TetWorkCycles=(ulong[])TetWorkCycles.Clone(),CycleReadsSucceeded=(bool[])CycleReadsSucceeded.Clone()};
}
public sealed record SoftMeatJobTiming(long TopologyRevision,string ExecutionMode,int WorkerCount,
    double SolveWallMs,double SerialWorkWallMs,double ScheduleCompleteWallMs,
    double[] LeaderContactWallMs,double LeaderBarrierWallMs,bool Succeeded,SoftMeatJobBatchTiming[] Batches)
{
    internal SoftMeatJobTiming Copy()=>this with{
        LeaderContactWallMs=(double[])LeaderContactWallMs.Clone(),Batches=Batches.Select(batch=>batch.Copy()).ToArray()};
}

public sealed partial class SoftMeatModel
{
    // Persistent contiguous numerical working set. Cut construction continues to
    // use reference-identity Node/Tet objects and publishes topology atomically.
    private long solverRevision=-1;
    private D[] solverPosition=[],solverOld=[],solverVelocity=[];
    private double[] solverMass=[],solverInverse=[],solverVolume=[],solverLambda=[],solverStrainCompliance=[],solverVolumeCompliance=[];
    private double[] solverStrainAlpha=[],solverVolumeAlpha=[],solverVolumeSix=[];
    private double solverAlphaDt=double.NaN;
    private int[] solverVertices=[];
    private int[][] solverWaves=[],solverComponents=[];
    private int solverMaximumWaveWidth;
    private JobScheduler? solverGraphScheduler;
    private JobGraph[] solverGraphs=[];
    private long solverGraphRevision=-1;
    private double solverDt;
    private int solverWorkers=1,solverParallelBatches,solverPreparedParallelBatches,solverDispatches;
    private string solverExecutionMode="ColumnsSerial";
    private long solverScheduledSteps,solverSerialSteps;
    private int[] solverBatchPhases=[];
    private int solverContactPhase;
    private Exception? solverBatchFailure;
    private static readonly JobGraph SolverValidationGraph=new();

    // Opt-in observations use private fixed 4-batch x 6-iteration slots. They
    // never enter the numerical state or expose a callback's live workspace.
    public bool EnableJobTiming {get;set;}
    private bool solverCollectJobTiming;
    private int solverJobTimingActive;
    private SoftMeatJobTiming? solverLastJobTiming;
    public SoftMeatJobTiming? LastJobTiming
    {
        get
        {
            if(Volatile.Read(ref solverJobTimingActive)!=0)throw new InvalidOperationException("MEAT_JOB_TIMING_IN_PROGRESS");
            return solverLastJobTiming?.Copy();
        }
    }
    private long[] timingTetWall=[],timingWaitWall=[],timingContactWall=[];
    private ulong[] timingTetCycles=[];
    private bool[] timingCycleValid=[],timingBatchStarted=[],timingBatchFinished=[];
    private int[] timingTetCounts=[],timingManagedBegin=[],timingManagedEnd=[],timingProcessorBegin=[],timingProcessorEnd=[];
    private uint[] timingNativeBegin=[],timingNativeEnd=[];
    private long timingSerialWall,timingScheduleWall,timingBarrierWall;
    private string timingExecutionMode="ColumnsSerial";
    private int timingBatchCount;

    public SoftMeatJobDiagnostics InspectJobs()
    {
        PrepareSolverColumns();
        return new(TopologyRevision,nodes.Count,tets.Count,solverWaves.Length,solverMaximumWaveWidth,
            solverWaves.Length==0?0:(double)tets.Count/solverWaves.Length,0,
            solverWorkers,solverExecutionMode=="ComponentJobs"?solverGraphs.Select(graph=>graph.Count).ToArray():[],
            solverDispatches,solverScheduledSteps,solverSerialSteps,
            solverExecutionMode,solverComponents.Length,solverParallelBatches);
    }

    private void PrepareSolverColumns()
    {
        if(solverRevision==TopologyRevision)return;
        solverPosition=new D[nodes.Count];solverOld=new D[nodes.Count];solverVelocity=new D[nodes.Count];
        solverMass=new double[nodes.Count];for(int i=0;i<nodes.Count;i++)solverMass[i]=nodes[i].Mass;
        solverVertices=new int[tets.Count*4];solverInverse=new double[tets.Count*9];
        solverVolume=new double[tets.Count];solverLambda=new double[tets.Count*7];
        solverStrainCompliance=new double[tets.Count];solverVolumeCompliance=new double[tets.Count];
        solverStrainAlpha=new double[tets.Count];solverVolumeAlpha=new double[tets.Count];solverVolumeSix=new double[tets.Count];solverAlphaDt=double.NaN;
        var last=new int[nodes.Count];Array.Fill(last,-1);var waves=new List<List<int>>();
        for(int i=0;i<tets.Count;i++)
        {
            var tet=tets[i];int wave=0;
            for(int v=0;v<4;v++){solverVertices[i*4+v]=tet.V[v];wave=Math.Max(wave,last[tet.V[v]]+1);}
            for(int r=0;r<3;r++)for(int c=0;c<3;c++)solverInverse[i*9+r*3+c]=tet.Inv[r,c];
            solverVolume[i]=tet.Volume;
            solverStrainCompliance[i]=1.0/(strainModulus*tet.Volume);solverVolumeCompliance[i]=1.0/(volumeModulus*tet.Volume);
            solverVolumeSix[i]=6*tet.Volume;
            while(waves.Count<=wave)waves.Add([]);waves[wave].Add(i);
            for(int v=0;v<4;v++)last[tet.V[v]]=wave;
        }
        solverWaves=waves.Select(wave=>wave.ToArray()).ToArray();
        solverMaximumWaveWidth=solverWaves.Length==0?0:solverWaves.Max(wave=>wave.Length);
        // A component is built from shared-node union, not surface adjacency.
        // Every whole component owns disjoint positions/lambdas. Its tets keep
        // their original relative order, so interleaving components commutes.
        var labels=ComponentLabels();var components=new Dictionary<int,List<int>>();
        for(int i=0;i<tets.Count;i++)
        {
            int label=labels[solverVertices[i*4]];
            for(int v=1;v<4;v++)if(labels[solverVertices[i*4+v]]!=label)
                throw new InvalidOperationException("A solver tet crosses node-connected components.");
            if(!components.TryGetValue(label,out var component))components.Add(label,component=[]);
            component.Add(i);
        }
        solverComponents=components.Values.Select(component=>component.ToArray()).ToArray();
        solverRevision=TopologyRevision;solverGraphRevision=-1;solverGraphScheduler=null;solverGraphs=[];
        solverParallelBatches=solverPreparedParallelBatches=0;solverExecutionMode="ColumnsSerial";
    }

    private void SolveColumnStep(double dt,JobScheduler? scheduler)
    {
        if(!EnableJobTiming)
        {solverLastJobTiming=null;SolveColumnStepCore(dt,scheduler);return;}
        long started=Stopwatch.GetTimestamp();
        PrepareJobTiming();solverCollectJobTiming=true;Volatile.Write(ref solverJobTimingActive,1);
        bool succeeded=false;
        try{SolveColumnStepCore(dt,scheduler);succeeded=true;}
        finally
        {
            long elapsed=Stopwatch.GetTimestamp()-started;
            try{solverLastJobTiming=CreateJobTiming(elapsed,succeeded);}
            finally{solverCollectJobTiming=false;Volatile.Write(ref solverJobTimingActive,0);}
        }
    }
    private void SolveColumnStepCore(double dt,JobScheduler? scheduler)
    {
        solverDt=dt;solverWorkers=scheduler?.WorkerCount??1;solverDispatches=0;
        if(solverAlphaDt!=dt)
        {
            for(int i=0;i<tets.Count;i++)
            {solverStrainAlpha[i]=solverStrainCompliance[i]/(dt*dt);solverVolumeAlpha[i]=solverVolumeCompliance[i]/(dt*dt);}
            solverAlphaDt=dt;
        }
        if(solverWorkers==1||solverComponents.Length<2)
        {
            if(solverCollectJobTiming)timingExecutionMode="ColumnsSerial";
            if(scheduler is not null)
            {
                long scheduled=solverCollectJobTiming?Stopwatch.GetTimestamp():0;
                try{scheduler.Schedule(SolverValidationGraph).Complete();}
                finally{if(solverCollectJobTiming)timingScheduleWall+=Stopwatch.GetTimestamp()-scheduled;}
            }
            solverParallelBatches=0;solverExecutionMode="ColumnsSerial";solverSerialSteps++;
            if(solverCollectJobTiming)RunTimedSerialColumns();
            else
            {for(int iteration=0;iteration<6;iteration++){for(int t=0;t<tets.Count;t++)SolveColumnTet(t);FinishColumnIteration();}FinishColumnBarriers();}
            return;
        }
        if(solverCollectJobTiming)timingExecutionMode="ComponentJobs";
        PrepareSolverGraphs(scheduler!);
        if(solverCollectJobTiming)timingBatchCount=solverParallelBatches;
        Array.Clear(solverBatchPhases);solverContactPhase=0;solverBatchFailure=null;
        foreach(var graph in solverGraphs)
        {
            long scheduled=solverCollectJobTiming?Stopwatch.GetTimestamp():0;
            JobCompletion? completion=null;
            try
            {
                completion=scheduler!.Schedule(graph);solverDispatches++;
                try{completion.Complete();}
                catch(JobExecutionException error) when(error.InnerException is not null)
                {ExceptionDispatchInfo.Capture(error.InnerException).Throw();throw;}
            }
            finally
            {
                // A caller interruption cannot let callbacks retain a working
                // column that the next cut/reset/tick might otherwise reuse.
                if(completion is not null)DrainColumnJobs(completion);
                if(solverCollectJobTiming)timingScheduleWall+=Stopwatch.GetTimestamp()-scheduled;
            }
        }
        solverScheduledSteps++;
    }

    private static void DrainColumnJobs(JobCompletion completion)
    {
        while(true)
        {
            try{completion.Complete();return;}
            catch(ThreadInterruptedException){ }
            catch(JobExecutionException){return;}
        }
    }

    private void PrepareSolverGraphs(JobScheduler scheduler)
    {
        if(solverGraphRevision==TopologyRevision&&ReferenceEquals(solverGraphScheduler,scheduler))
        {solverParallelBatches=solverPreparedParallelBatches;solverExecutionMode="ComponentJobs";return;}
        // This bounded sample exposes 1/2/4 workers; wider borrowed pools still
        // use at most four whole-component batches.
        int batchCount=Math.Min(4,Math.Min(scheduler.WorkerCount,solverComponents.Length));
        var batchTets=new List<int>[batchCount];var loads=new int[batchCount];
        for(int batch=0;batch<batchCount;batch++)batchTets[batch]=[];
        // Stable first-component order, least-loaded batch with index tie-break.
        // Never split a component across workers, even when its size dominates.
        foreach(var component in solverComponents)
        {
            int batch=0;for(int b=1;b<batchCount;b++)if(loads[b]<loads[batch])batch=b;
            batchTets[batch].AddRange(component);loads[batch]+=component.Length;
        }
        var batches=batchTets.Select(batch=>batch.ToArray()).ToArray();
        var graph=new JobGraph();solverBatchPhases=new int[batches.Length];
        for(int batch=0;batch<batches.Length;batch++)
        {
            int participant=batch;var ids=batches[batch];
            graph.Add(()=>RunColumnBatch(participant,ids));
        }
        solverGraphs=[graph];
        solverGraphScheduler=scheduler;solverGraphRevision=TopologyRevision;
        solverParallelBatches=solverPreparedParallelBatches=batchCount;solverExecutionMode="ComponentJobs";
    }

    private void RunColumnBatch(int participant,int[] ids)
    {
        if(solverCollectJobTiming){RunTimedColumnBatch(participant,ids);return;}
        try
        {
            for(int iteration=0;iteration<6;iteration++)
            {
                if(Volatile.Read(ref solverBatchFailure) is not null)return;
                foreach(int tet in ids)SolveColumnTet(tet);
                Volatile.Write(ref solverBatchPhases[participant],iteration+1);
                if(participant==0)
                {
                    for(int peer=1;peer<solverBatchPhases.Length;peer++)
                        if(!WaitColumnPhase(ref solverBatchPhases[peer],iteration+1))return;
                    FinishColumnIteration();Volatile.Write(ref solverContactPhase,iteration+1);
                }
                else if(!WaitColumnPhase(ref solverContactPhase,iteration+1))return;
            }
            if(participant==0)FinishColumnBarriers();
        }
        catch(Exception error)
        {Interlocked.CompareExchange(ref solverBatchFailure,error,null);throw;}
    }
    private void RunTimedSerialColumns()
    {
        long started=Stopwatch.GetTimestamp();
        try
        {
            for(int iteration=0;iteration<6;iteration++)
            {for(int tet=0;tet<tets.Count;tet++)SolveColumnTet(tet);FinishTimedColumnIteration(iteration);}
            FinishTimedColumnBarriers();
        }
        finally{timingSerialWall=Stopwatch.GetTimestamp()-started;}
    }
    private void RunTimedColumnBatch(int participant,int[] ids)
    {
        try
        {
            BeginBatchTiming(participant,ids.Length);
            for(int iteration=0;iteration<6;iteration++)
            {
                if(Volatile.Read(ref solverBatchFailure) is not null)return;
                int slot=participant*6+iteration;
                long work=Stopwatch.GetTimestamp();bool cycleValid=ReadThreadCycles(out ulong cycles);
                try{foreach(int tet in ids)SolveColumnTet(tet);}
                finally
                {
                    timingTetWall[slot]=Stopwatch.GetTimestamp()-work;
                    bool endValid=ReadThreadCycles(out ulong endCycles);
                    timingCycleValid[slot]=cycleValid&&endValid&&endCycles>=cycles;
                    if(timingCycleValid[slot])timingTetCycles[slot]=endCycles-cycles;
                }
                Volatile.Write(ref solverBatchPhases[participant],iteration+1);
                if(participant==0)
                {
                    for(int peer=1;peer<solverBatchPhases.Length;peer++)
                        if(!WaitTimedColumnPhase(ref solverBatchPhases[peer],iteration+1,slot))return;
                    // All disjoint pieces are finished; preserve the same global
                    // grab/floor/current block/contact boundary before advancing.
                    FinishTimedColumnIteration(iteration);Volatile.Write(ref solverContactPhase,iteration+1);
                }
                else if(!WaitTimedColumnPhase(ref solverContactPhase,iteration+1,slot))return;
            }
            if(participant==0)FinishTimedColumnBarriers();
        }
        catch(Exception error)
        {Interlocked.CompareExchange(ref solverBatchFailure,error,null);throw;}
        finally{EndBatchTiming(participant);}
    }

    private bool WaitTimedColumnPhase(ref int phase,int expected,int slot)
    {
        if(!solverCollectJobTiming)return WaitColumnPhase(ref phase,expected);
        long started=Stopwatch.GetTimestamp();
        try{return WaitColumnPhase(ref phase,expected);}
        finally{timingWaitWall[slot]+=Stopwatch.GetTimestamp()-started;}
    }
    private void FinishTimedColumnIteration(int iteration)
    {
        if(!solverCollectJobTiming){FinishColumnIteration();return;}
        long started=Stopwatch.GetTimestamp();
        try{FinishColumnIteration();}
        finally{timingContactWall[iteration]=Stopwatch.GetTimestamp()-started;}
    }
    private void FinishTimedColumnBarriers()
    {
        if(!solverCollectJobTiming){FinishColumnBarriers();return;}
        long started=Stopwatch.GetTimestamp();
        try{FinishColumnBarriers();}
        finally{timingBarrierWall=Stopwatch.GetTimestamp()-started;}
    }

    private void PrepareJobTiming()
    {
        if(timingTetWall.Length==0)
        {
            timingTetWall=new long[24];timingWaitWall=new long[24];timingContactWall=new long[6];
            timingTetCycles=new ulong[24];timingCycleValid=new bool[24];
            timingBatchStarted=new bool[4];timingBatchFinished=new bool[4];timingTetCounts=new int[4];
            timingManagedBegin=new int[4];timingManagedEnd=new int[4];timingProcessorBegin=new int[4];timingProcessorEnd=new int[4];
            timingNativeBegin=new uint[4];timingNativeEnd=new uint[4];
        }
        Array.Clear(timingTetWall);Array.Clear(timingWaitWall);Array.Clear(timingContactWall);
        Array.Clear(timingTetCycles);Array.Clear(timingCycleValid);Array.Clear(timingBatchStarted);Array.Clear(timingBatchFinished);
        Array.Clear(timingTetCounts);Array.Clear(timingManagedBegin);Array.Clear(timingManagedEnd);
        Array.Fill(timingProcessorBegin,-1);Array.Fill(timingProcessorEnd,-1);Array.Clear(timingNativeBegin);Array.Clear(timingNativeEnd);
        timingSerialWall=timingScheduleWall=timingBarrierWall=0;
        timingExecutionMode="ColumnsSerial";timingBatchCount=0;
    }
    private void BeginBatchTiming(int participant,int tetCount)
    {
        timingTetCounts[participant]=tetCount;timingManagedBegin[participant]=Environment.CurrentManagedThreadId;
        timingProcessorBegin[participant]=Thread.GetCurrentProcessorId();
        if(OperatingSystem.IsWindows())timingNativeBegin[participant]=JobTimingGetCurrentThreadId();
        timingBatchStarted[participant]=true;
    }
    private void EndBatchTiming(int participant)
    {
        timingManagedEnd[participant]=Environment.CurrentManagedThreadId;timingProcessorEnd[participant]=Thread.GetCurrentProcessorId();
        if(OperatingSystem.IsWindows())timingNativeEnd[participant]=JobTimingGetCurrentThreadId();
        timingBatchFinished[participant]=true;
    }
    private static bool ReadThreadCycles(out ulong cycles)
    {
        cycles=0;
        // -2 is the Windows GetCurrentThread pseudo-handle. The returned raw
        // cycle delta is not wall time and is not converted to milliseconds.
        return OperatingSystem.IsWindows()&&JobTimingQueryThreadCycleTime((nint)(-2),out cycles);
    }
    [DllImport("kernel32.dll",EntryPoint="QueryThreadCycleTime",ExactSpelling=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool JobTimingQueryThreadCycleTime(nint thread,out ulong cycles);
    [DllImport("kernel32.dll",EntryPoint="GetCurrentThreadId",ExactSpelling=true)]
    private static extern uint JobTimingGetCurrentThreadId();
    private static double JobTimingMilliseconds(long ticks)=>(double)ticks*1000/Stopwatch.Frequency;
    private SoftMeatJobTiming CreateJobTiming(long solveTicks,bool succeeded)
    {
        int count=timingBatchCount;
        var batches=new SoftMeatJobBatchTiming[count];
        for(int batch=0;batch<count;batch++)
        {
            var work=new double[6];var wait=new double[6];var cycles=new ulong[6];var valid=new bool[6];
            for(int iteration=0;iteration<6;iteration++)
            {int slot=batch*6+iteration;work[iteration]=JobTimingMilliseconds(timingTetWall[slot]);wait[iteration]=JobTimingMilliseconds(timingWaitWall[slot]);cycles[iteration]=timingTetCycles[slot];valid[iteration]=timingCycleValid[slot];}
            batches[batch]=new(batch,timingTetCounts[batch],timingBatchStarted[batch],timingBatchFinished[batch],
                timingManagedBegin[batch],timingManagedEnd[batch],timingNativeBegin[batch],timingNativeEnd[batch],
                timingProcessorBegin[batch],timingProcessorEnd[batch],work,wait,cycles,valid);
        }
        var contacts=new double[6];for(int i=0;i<6;i++)contacts[i]=JobTimingMilliseconds(timingContactWall[i]);
        return new(TopologyRevision,timingExecutionMode,solverWorkers,JobTimingMilliseconds(solveTicks),
            JobTimingMilliseconds(timingSerialWall),JobTimingMilliseconds(timingScheduleWall),contacts,
            JobTimingMilliseconds(timingBarrierWall),succeeded,batches);
    }

    private bool WaitColumnPhase(ref int phase,int expected)
    {
        long started=Stopwatch.GetTimestamp();int spins=0;
        while(Volatile.Read(ref phase)<expected)
        {
            if(Volatile.Read(ref solverBatchFailure) is not null)return false;
            Thread.SpinWait(64);
            // Missing participants/fault injection cannot strand the borrowed
            // pool forever. This is a failure bound, not the frame-time budget.
            if((++spins&127)==0&&Stopwatch.GetElapsedTime(started).TotalSeconds>=5)
                throw new TimeoutException("MEAT_JOB_PARTICIPANT_TIMEOUT");
        }
        return Volatile.Read(ref solverBatchFailure) is null;
    }

    private void SolveColumnTet(int tet)
    {
        for(int axis=0;axis<3;axis++)SolveColumnStrain(tet,axis,axis);
        SolveColumnStrain(tet,0,1);SolveColumnStrain(tet,0,2);SolveColumnStrain(tet,1,2);
        SolveColumnVolume(tet);
    }

    private void FinishColumnIteration()
    {
        if(grab is{}g)
        {
            D p=default;double denominator=1e-8/(solverDt*solverDt);
            for(int i=0;i<3;i++){p+=solverPosition[g.Ids[i]]*g.Weights[i];denominator+=g.Weights[i]*g.Weights[i]/solverMass[g.Ids[i]];}
            D correction=(g.Target-p)/denominator;double motion=correction.Length;
            if(motion>0)
            {
                double maximum=0;for(int i=0;i<3;i++)maximum=Math.Max(maximum,g.Weights[i]/solverMass[g.Ids[i]]);
                if(motion*maximum>.01)correction*=.01/(motion*maximum);
            }
            for(int i=0;i<3;i++)solverPosition[g.Ids[i]]+=correction*(g.Weights[i]/solverMass[g.Ids[i]]);
        }
        ClampColumnFloor();SolveColumnSliceContact();
    }

    private void FinishColumnBarriers()
    {
        for(int contact=0;contact<4;contact++)
        {
            for(int tet=0;tet<tets.Count;tet++)SolveColumnBarrier(tet);
            ClampColumnFloor();SolveColumnSliceContact();
        }
    }
    private void ClampColumnFloor()
    {for(int i=0;i<solverPosition.Length;i++)if(solverPosition[i].Y<FloorHeight)solverPosition[i]=solverPosition[i] with{Y=FloorHeight};}
    private void SolveColumnSliceContact()
    {
        // Slice-only main-piece AABB, one-sided +X; no reciprocal impulse,
        // general fragment contact or self-contact is introduced here.
        if(!IsSliceMode||!sliceDetached)return;
        D lo=new(double.PositiveInfinity,double.PositiveInfinity,double.PositiveInfinity),hi=-lo;
        foreach(int id in blockContactIds){lo=D.Min(lo,solverPosition[id]);hi=D.Max(hi,solverPosition[id]);}
        foreach(int id in sliceContactIds)
        {
            var p=solverPosition[id];
            if(p.Y>=lo.Y-1e-8&&p.Y<=hi.Y&&p.Z>=lo.Z&&p.Z<=hi.Z&&p.X>=lo.X&&p.X<hi.X+.00005)
                solverPosition[id]=p with{X=hi.X+.00005};
        }
    }

    private void SolveColumnStrain(int tet,int i,int j)
    {
        int v=tet*4,a0=solverVertices[v],a1=solverVertices[v+1],a2=solverVertices[v+2],a3=solverVertices[v+3],m=tet*9;
        var a=solverPosition[a0];var e1=solverPosition[a1]-a;var e2=solverPosition[a2]-a;var e3=solverPosition[a3]-a;
        D Column(int k)=>e1*solverInverse[m+k]+e2*solverInverse[m+3+k]+e3*solverInverse[m+6+k];
        var fi=Column(i);var fj=i==j?fi:Column(j);double c=D.Dot(fi,fj)-(i==j?1:0);
        var g1=fj*solverInverse[m+i]+fi*solverInverse[m+j];
        var g2=fj*solverInverse[m+3+i]+fi*solverInverse[m+3+j];
        var g3=fj*solverInverse[m+6+i]+fi*solverInverse[m+6+j];
        int k=i==j?i:i==0?j+2:5;
        SolveColumn(tet,c,-g1-g2-g3,g1,g2,g3,solverStrainAlpha[tet],k);
    }
    private void SolveColumnVolume(int tet)
    {
        int v=tet*4;var a=solverPosition[solverVertices[v]];var b=solverPosition[solverVertices[v+1]]-a;var c=solverPosition[solverVertices[v+2]]-a;var d=solverPosition[solverVertices[v+3]]-a;
        var cross=D.Cross(c,d);var g1=cross/solverVolumeSix[tet];var g2=D.Cross(d,b)/solverVolumeSix[tet];var g3=D.Cross(b,c)/solverVolumeSix[tet];
        SolveColumn(tet,D.Dot(b,cross)/solverVolumeSix[tet]-1,-g1-g2-g3,g1,g2,g3,solverVolumeAlpha[tet],6);
    }
    private void SolveColumnBarrier(int tet)
    {
        int v=tet*4,a0=solverVertices[v],a1=solverVertices[v+1],a2=solverVertices[v+2],a3=solverVertices[v+3];
        var a=solverPosition[a0];var b=solverPosition[a1]-a;var c=solverPosition[a2]-a;var d=solverPosition[a3]-a;
        double ratio=D.Dot(b,D.Cross(c,d))/(6*solverVolume[tet]);if(ratio>=.55)return;
        var g1=D.Cross(c,d)/(6*solverVolume[tet]);var g2=D.Cross(d,b)/(6*solverVolume[tet]);var g3=D.Cross(b,c)/(6*solverVolume[tet]);var g0=-g1-g2-g3;
        D Mobile(D g,int id)=>solverPosition[id].Y<=FloorHeight+1e-8&&g.Y<0?g with{Y=0}:g;
        g0=Mobile(g0,a0);g1=Mobile(g1,a1);g2=Mobile(g2,a2);g3=Mobile(g3,a3);
        double denominator=g0.Squared/solverMass[a0]+g1.Squared/solverMass[a1]+g2.Squared/solverMass[a2]+g3.Squared/solverMass[a3];
        if(denominator<1e-20)return;double impulse=(.55-ratio)/denominator;
        solverPosition[a0]+=g0*(impulse/solverMass[a0]);solverPosition[a1]+=g1*(impulse/solverMass[a1]);
        solverPosition[a2]+=g2*(impulse/solverMass[a2]);solverPosition[a3]+=g3*(impulse/solverMass[a3]);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void SolveColumn(int tet,double c,D g0,D g1,D g2,D g3,double alpha,int slot)
    {
        int v=tet*4,a0=solverVertices[v],a1=solverVertices[v+1],a2=solverVertices[v+2],a3=solverVertices[v+3],lambda=tet*7+slot;
        double denominator=alpha;
        denominator+=g0.Squared/solverMass[a0]+g1.Squared/solverMass[a1]+g2.Squared/solverMass[a2]+g3.Squared/solverMass[a3];
        if(denominator<=1e-20)return;
        double dl=(-c-alpha*solverLambda[lambda])/denominator;solverLambda[lambda]+=dl;
        solverPosition[a0]+=g0*(dl/solverMass[a0]);solverPosition[a1]+=g1*(dl/solverMass[a1]);
        solverPosition[a2]+=g2*(dl/solverMass[a2]);solverPosition[a3]+=g3*(dl/solverMass[a3]);
    }
}
