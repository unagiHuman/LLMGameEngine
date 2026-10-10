using Engine.Core.Jobs;
using System.Runtime.ExceptionServices;

namespace Samples.SoftMeat;

public sealed record SoftMeatJobDiagnostics(long TopologyRevision,int Nodes,int Tets,
    int WaveCount,int MaximumWaveWidth,double AverageWaveWidth,int ParallelWaveCount,
    int WorkerCount,int[] GraphJobCounts,int DispatchesLastStep,long ScheduledSteps,long SerialSteps,
    string ExecutionMode,int ComponentCount,int ParallelBatches);

public sealed partial class SoftMeatModel
{
    // Persistent contiguous numerical working set. Cut construction continues to
    // use reference-identity Node/Tet objects and publishes topology atomically.
    private long solverRevision=-1;
    private D[] solverPosition=[],solverOld=[],solverVelocity=[];
    private double[] solverMass=[],solverInverse=[],solverVolume=[],solverLambda=[];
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
    private static readonly JobGraph SolverValidationGraph=new();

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
        var last=new int[nodes.Count];Array.Fill(last,-1);var waves=new List<List<int>>();
        for(int i=0;i<tets.Count;i++)
        {
            var tet=tets[i];int wave=0;
            for(int v=0;v<4;v++){solverVertices[i*4+v]=tet.V[v];wave=Math.Max(wave,last[tet.V[v]]+1);}
            for(int r=0;r<3;r++)for(int c=0;c<3;c++)solverInverse[i*9+r*3+c]=tet.Inv[r,c];
            solverVolume[i]=tet.Volume;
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
        solverDt=dt;solverWorkers=scheduler?.WorkerCount??1;solverDispatches=0;
        if(solverWorkers==1||solverComponents.Length<2)
        {
            scheduler?.Schedule(SolverValidationGraph).Complete();
            solverParallelBatches=0;solverExecutionMode="ColumnsSerial";solverSerialSteps++;
            for(int iteration=0;iteration<6;iteration++)
            {for(int t=0;t<tets.Count;t++)SolveColumnTet(t);FinishColumnIteration();}
            FinishColumnBarriers();return;
        }
        PrepareSolverGraphs(scheduler!);
        foreach(var graph in solverGraphs)
        {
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
        // use at most four whole-component batches (31 graph nodes per tick).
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
        var graph=new JobGraph();JobHandle[] previous=[];
        for(int iteration=0;iteration<6;iteration++)
        {
            var handles=new JobHandle[batches.Length];
            for(int batch=0;batch<batches.Length;batch++)
            {
                var ids=batches[batch];
                handles[batch]=graph.Add(()=>{foreach(int tet in ids)SolveColumnTet(tet);},previous);
            }
            // Every piece must finish before grab/floor/current block bounds;
            // the following iteration depends on this exact contact boundary.
            previous=[graph.Add(FinishColumnIteration,handles)];
        }
        graph.Add(FinishColumnBarriers,previous);solverGraphs=[graph];
        solverGraphScheduler=scheduler;solverGraphRevision=TopologyRevision;
        solverParallelBatches=solverPreparedParallelBatches=batchCount;solverExecutionMode="ComponentJobs";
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
        var fi=Column(i);var fj=Column(j);double c=D.Dot(fi,fj)-(i==j?1:0);
        var g1=fj*solverInverse[m+i]+fi*solverInverse[m+j];
        var g2=fj*solverInverse[m+3+i]+fi*solverInverse[m+3+j];
        var g3=fj*solverInverse[m+6+i]+fi*solverInverse[m+6+j];
        int k=i==j?i:i==0?j+2:5;
        SolveColumn(tet,c,-g1-g2-g3,g1,g2,g3,1.0/(strainModulus*solverVolume[tet]),k);
    }
    private void SolveColumnVolume(int tet)
    {
        int v=tet*4;var a=solverPosition[solverVertices[v]];var b=solverPosition[solverVertices[v+1]]-a;var c=solverPosition[solverVertices[v+2]]-a;var d=solverPosition[solverVertices[v+3]]-a;
        var g1=D.Cross(c,d)/(6*solverVolume[tet]);var g2=D.Cross(d,b)/(6*solverVolume[tet]);var g3=D.Cross(b,c)/(6*solverVolume[tet]);
        SolveColumn(tet,D.Dot(b,D.Cross(c,d))/(6*solverVolume[tet])-1,-g1-g2-g3,g1,g2,g3,1.0/(volumeModulus*solverVolume[tet]),6);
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
    private void SolveColumn(int tet,double c,D g0,D g1,D g2,D g3,double compliance,int slot)
    {
        int v=tet*4,a0=solverVertices[v],a1=solverVertices[v+1],a2=solverVertices[v+2],a3=solverVertices[v+3],lambda=tet*7+slot;
        double alpha=compliance/(solverDt*solverDt),denominator=alpha;
        denominator+=g0.Squared/solverMass[a0]+g1.Squared/solverMass[a1]+g2.Squared/solverMass[a2]+g3.Squared/solverMass[a3];
        if(denominator<=1e-20)return;
        double dl=(-c-alpha*solverLambda[lambda])/denominator;solverLambda[lambda]+=dl;
        solverPosition[a0]+=g0*(dl/solverMass[a0]);solverPosition[a1]+=g1*(dl/solverMass[a1]);
        solverPosition[a2]+=g2*(dl/solverMass[a2]);solverPosition[a3]+=g3*(dl/solverMass[a3]);
    }
}
