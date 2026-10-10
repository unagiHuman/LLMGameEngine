using System.Numerics;
using Engine.Core.Jobs;
using System.Runtime.CompilerServices;

namespace Samples.SoftMeat;

public readonly record struct CutResult(bool Accepted, string Reason, int AffectedTets)
{ public int Affected => AffectedTets; }
public sealed record SurfaceData(Vector3[] Positions, Vector3[] Normals, int[] Indices, int[] CutIndices)
{
    // Rendering coordinates remain attached to the cut's material state.
    // Keep the original constructor and numerical surface streams unchanged.
    public Vector3[] RestPositions { get; init; } = [];
}
public readonly record struct SoftMeatBounds(Vector3 Minimum, Vector3 Maximum);
public readonly record struct SoftMeatDiagnostics(bool IsFinite, double RestVolume, double Mass,
    double MinimumVolumeRatio, double MaximumStrain, int SurfaceTriangles, int CutTriangles);
public readonly record struct SoftMeatTopologyDiagnostics(bool IsConforming, int UnmatchedInternalFaces,
    int NonManifoldFaces, int BoundaryFaceMismatches, int NonManifoldSurfaceEdges);
public readonly record struct SoftMeatSliceDiagnostics(bool Enabled, bool Detached, double Thickness,
    int Nodes, double Mass, Vector3 Center, double TiltDegrees, double BendingMetres,
    double RigidFitRmsMetres, double RigidFitMaximumMetres,
    double RmsSpeed, double MaximumSpeed, int FloorContacts, double MinimumY, double MaximumY,
    int BlockContacts, double BlockPenetrationMetres,
    bool Settled, bool IsFinite);

/// <summary>
/// A bounded CPU experiment, not the Engine.Physics contract. Authoritative positions,
/// rest shapes, velocities and masses are doubles. Float vectors enter only through
/// quantized commands or leave through presentation. A material plane is globally
/// refined with shared nodes before only its finite touched patch is released.
/// The crack tip follows the boundaries of touched prepared plane triangles.
/// </summary>
public sealed partial class SoftMeatModel
{
    public const int MaximumNodes = 1500, MaximumTets = 2000, MaximumCuts = 64;
    public const double FixedStep = 1.0 / 120.0;
    public const double FloorHeight = .50;
    public const string Algorithm = "CPU double / XPBD Green-strain + signed volume / conforming plane refinement + finite patch separation";
    private const double Density = 1040, MinimumRestVolume = 1e-10, PlaneEpsilon = 1e-8;
    private List<Node> nodes = [];
    private List<Tet> tets = [];
    private Grab? grab;
    private List<MaterialPlane> materialPlanes=[];
    private D[] savedPosition=[],savedVelocity=[];
    // Lower shape stiffness gives a gentler pull and bend while retaining
    // the existing volume stiffness, damping and numerical quality guards.
    private double strainModulus=4500, volumeModulus=70000, damping=1;
    private bool bladePushApplied;
    private int[] sliceContactIds=[],blockContactIds=[];
    private long sliceContactRevision=-1;
    private bool sliceDetached;
    private long componentRevision=-1,topologyDiagnosticsRevision=-1;
    private int[] componentLabels=[];
    private int componentCount;
    private SoftMeatTopologyDiagnostics topologyDiagnostics;
    private long emptySweepRevision=-1;
    private MaterialPlane? emptySweepPlane;
    private bool emptySweepPrepared;
    private List<FaceIncidence> emptySweepPairs=[];
    public bool IsSliceMode { get; private set; }
    public double SliceThickness { get; private set; }
    public double SlicePlaneX => .10-SliceThickness;
    public long RejectedSteps { get; private set; }
    public long AppliedSteps { get; private set; }
    public long StepCalls => AppliedSteps+RejectedSteps;
    private int cuts;
    public long TopologyRevision { get; private set; }
    public int NodeCount => nodes.Count;
    public int TetCount => tets.Count;
    public int PieceCount => Components();
    public bool IsGrabbed => grab is not null;
    public SoftMeatBounds Bounds
    {
        get
        {
            var lo = new D(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
            var hi = new D(double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);
            foreach (var n in nodes) { lo = D.Min(lo, n.P); hi = D.Max(hi, n.P); }
            return new(lo.Float, hi.Float);
        }
    }

    public SoftMeatModel():this(Enumerable.Range(0,5).Select(x=>-.36+.72*x/4).ToArray(),.51,.28,2,-.20,.40,3) { }

    /// <summary>A .20 x .08 x .10m volume block with two cells through the
    /// proposed slice thickness. This changes resolution and material, not pose
    /// animation: separated material keeps the same XPBD volume solver.</summary>
    public static SoftMeatModel CreateSliceBlock(double thickness=.015)
    {
        if(!double.IsFinite(thickness)||thickness<.01||thickness>.02)throw new ArgumentOutOfRangeException(nameof(thickness));
        double plane=.10-thickness;
        var result=new SoftMeatModel([-.10,-.055,-.01,.035,.070,plane,plane+thickness/2,.10],.501,.08,4,-.05,.10,5)
        {IsSliceMode=true,SliceThickness=thickness,strainModulus=1200,volumeModulus=70000,damping=2.5};
        return result;
    }

    private SoftMeatModel(double[] xs,double bottom,double height,int ny,double back,double depth,int nz)
    {
        int nx=xs.Length-1;
        int Id(int x, int y, int z) => (z * (ny + 1) + y) * (nx + 1) + x;
        for (int z = 0; z <= nz; z++) for (int y = 0; y <= ny; y++) for (int x = 0; x <= nx; x++)
            nodes.Add(new(new(xs[x],bottom+height*y/ny,back+depth*z/nz)));
        for (int z = 0; z < nz; z++) for (int y = 0; y < ny; y++) for (int x = 0; x < nx; x++)
        {
            int a = Id(x,y,z), b = Id(x+1,y,z), c = Id(x+1,y+1,z), d = Id(x,y+1,z);
            int e = Id(x,y,z+1), f = Id(x+1,y,z+1), g = Id(x+1,y+1,z+1), h = Id(x,y+1,z+1);
            foreach (var v in new[] { new[]{a,b,c,g}, new[]{a,c,d,g}, new[]{a,d,h,g}, new[]{a,h,e,g}, new[]{a,e,f,g}, new[]{a,f,b,g} })
                tets.Add(MakeTet(v, new byte[4], nodes));
        }
        var faces = new Dictionary<FaceKey, List<(Tet Tet,int Face)>>();
        foreach (var t in tets) for (int f = 0; f < 4; f++)
        {
            var face = Face(t.V, f); var key = FaceKey.Of(face[0],face[1],face[2]);
            if (!faces.TryGetValue(key,out var list)) faces[key] = list = [];
            list.Add((t,f));
        }
        foreach (var face in faces.Values) if (face.Count == 1) face[0].Tet.Tags[face[0].Face] = 1;
        RebuildMass(nodes,tets);
    }

    public void Step(double dt)=>Step(dt,null);
    public void Step(double dt,JobScheduler? scheduler)
    {
        if (!double.IsFinite(dt) || dt <= 0 || dt > 1.0 / 30) throw new ArgumentOutOfRangeException(nameof(dt));
        if(IsSliceMode)PrepareSliceContact();
        PrepareSolverColumns();
        double decay=Math.Exp(-damping*dt);
        if(savedPosition.Length!=nodes.Count) { savedPosition=new D[nodes.Count]; savedVelocity=new D[nodes.Count]; }
        for(int i=0;i<nodes.Count;i++)
        {
            var n=nodes[i]; savedPosition[i]=n.P; savedVelocity[i]=n.Velocity;
            solverOld[i]=n.P;
            solverVelocity[i]=(n.Velocity+new D(0,-9.81*dt,0))*decay;
            solverPosition[i]=n.P+solverVelocity[i]*dt;
        }
        Array.Clear(solverLambda);
        SolveColumnStep(dt,scheduler);
        for(int i=0;i<nodes.Count;i++)
        {
            var velocity=(solverPosition[i]-solverOld[i])/dt;
            if(velocity.Length>3)velocity*=3/velocity.Length;
            if(solverPosition[i].Y<=FloorHeight+1e-8)velocity=new(velocity.X*.8,Math.Max(0,velocity.Y),velocity.Z*.8);
            solverVelocity[i]=velocity;
            // Node/Tet objects retain their cut identity. The continuous columns
            // own every numerical update during this tick and publish only after
            // all workers have drained; other APIs see the canonical objects.
            var n=nodes[i];n.P=solverPosition[i];n.Old=solverOld[i];n.Velocity=velocity;
        }
        for(int i=0;i<tets.Count;i++)Array.Copy(solverLambda,i*7,tets[i].Lambda,0,7);
        if(!Admissible(nodes,tets))
        {
            for(int i=0;i<nodes.Count;i++) { nodes[i].P=savedPosition[i]; nodes[i].Old=savedPosition[i]; nodes[i].Velocity=savedVelocity[i]*.25; }
            foreach(var t in tets) Array.Clear(t.Lambda);
            RejectedSteps++;
        }
        else AppliedSteps++;
    }

    private (D Minimum,D Maximum) BlockContactBounds()
    {
        D lo=new(double.PositiveInfinity,double.PositiveInfinity,double.PositiveInfinity),hi=-lo;
        foreach(int id in blockContactIds){lo=D.Min(lo,nodes[id].P);hi=D.Max(hi,nodes[id].P);}
        return(lo,hi);
    }

    public bool TryPick(Vector3 rayOrigin,Vector3 rayDirection,out Vector3 hit)
    { var selected=Pick(rayOrigin,rayDirection); hit=selected is null?default:selected.Target.Float; return selected is not null; }
    public bool TryGrab(Vector3 rayOrigin,Vector3 rayDirection,out Vector3 hit)
    { var selected=Pick(rayOrigin,rayDirection); hit=selected is null?default:selected.Target.Float; if(selected is null)return false;grab=selected;return true; }
    private Grab? Pick(Vector3 rayOrigin,Vector3 rayDirection)
    {
        if (!TryCommand(rayOrigin,out var origin)||!TryCommand(rayDirection,out var direction)||direction.Squared<1e-12) return null;
        direction=direction.Normalized; double best=double.PositiveInfinity; Grab? selected=null;
        foreach (var t in tets) for(int f=0;f<4;f++) if(t.Tags[f]!=0)
        {
            var ids=Face(t.V,f);
            if (!RayTriangle(origin,direction,nodes[ids[0]].P,nodes[ids[1]].P,nodes[ids[2]].P,out double distance,out double u,out double v)||distance>=best) continue;
            best=distance; selected=new(ids,[1-u-v,u,v],origin+direction*distance);
        }
        return selected;
    }
    public void MoveGrab(Vector3 target) { if(grab is { } g && TryCommand(target,out var p)) g.Target=p; }
    public void ReleaseGrab()=>grab=null;

    /// <summary>A one-shot, mass-proportional knife-contact impulse on the
    /// detached slice's upper region. Subsequent motion uses only the ordinary
    /// gravity, elastic constraints and board contact; no rotation is prescribed.</summary>
    public bool ApplyBladePush(double upperSpeed=.12)
    {
        if(!double.IsFinite(upperSpeed)||upperSpeed<0||upperSpeed>.25)throw new ArgumentOutOfRangeException(nameof(upperSpeed));
        if(!IsSliceMode||bladePushApplied)return false;
        var (ids,detached)=SliceNodes();if(!detached)return false;
        foreach(int id in ids)
        {
            var n=nodes[id];double weight=Math.Clamp(((n.Rest.Y-.501)/.08-.25)/.75,0,1);
            n.Velocity+=new D(upperSpeed*weight,0,0);
        }
        bladePushApplied=true;return true;
    }

    public SoftMeatSliceDiagnostics InspectSlice()
    {
        if(!IsSliceMode)return default;
        var (ids,detached)=SliceNodes();double mass=0,speedSquared=0,maximumSpeedSquared=0;
        PrepareSliceInspectionRest(ids);
        double minimumY=double.PositiveInfinity,maximumY=double.NegativeInfinity;int contact=0;D center=default;
        Span<D> bandCenter=stackalloc D[5];bandCenter.Clear();bool finite=true;
        for(int index=0;index<ids.Length;index++)
        {
            var n=nodes[ids[index]];mass+=n.Mass;center+=n.P*n.Mass;
            speedSquared+=n.Mass*n.Velocity.Squared;maximumSpeedSquared=Math.Max(maximumSpeedSquared,n.Velocity.Squared);
            minimumY=Math.Min(minimumY,n.P.Y);maximumY=Math.Max(maximumY,n.P.Y);
            if(n.P.Y<=FloorHeight+.0003)contact++;
            int band=inspectionBands[index];
            bandCenter[band]+=n.P*n.Mass;
            finite&=n.P.Finite&&n.Velocity.Finite&&double.IsFinite(n.Mass)&&n.Mass>0;
        }
        if(mass>0)center/=mass;
        for(int b=0;b<5;b++)if(inspectionBandMass[b]>0)bandCenter[b]/=inspectionBandMass[b];
        var fit=RigidFit(ids,center,mass);
        D axis=bandCenter[4]-bandCenter[0];
        double tilt=Math.Acos(Math.Clamp(fit.Rotate(new(0,1,0)).Y,-1,1))*180/Math.PI;
        double bend=0;
        for(int b=1;b<4;b++)if(inspectionBandMass[b]>0)
        {
            var restCurve=inspectionBandRest[b]-(inspectionBandRest[0]+(inspectionBandRest[4]-inspectionBandRest[0])*(b/4.0));
            bend=Math.Max(bend,(bandCenter[b]-(bandCenter[0]+axis*(b/4.0))-fit.Rotate(restCurve)).Length);
        }
        double rms=mass>0?Math.Sqrt(speedSquared/mass):0,maxSpeed=Math.Sqrt(maximumSpeedSquared);
        bool settled=detached&&tilt>=75&&maximumY-FloorHeight<=SliceThickness+.015&&rms<=.005&&maxSpeed<=.02&&contact>=3;
        int blockContacts=0;double penetration=0;
        if(detached)
        {
            var (lo,hi)=BlockContactBounds();
            foreach(int id in ids)
            {
                var p=nodes[id].P;
                if(p.Y>=lo.Y-1e-8&&p.Y<=hi.Y&&p.Z>=lo.Z&&p.Z<=hi.Z&&p.X>=lo.X)
                {if(p.X<=hi.X+.0002)blockContacts++;penetration=Math.Max(penetration,Math.Max(0,hi.X-p.X));}
            }
        }
        return new(true,detached,SliceThickness,ids.Length,mass,center.Float,tilt,bend,fit.Rms,fit.Maximum,rms,maxSpeed,contact,minimumY,maximumY,blockContacts,penetration,settled,finite);
    }

    // Mass-weighted Horn quaternion fit removes rigid translation and rotation
    // from the bending evidence. It uses authoritative volume nodes, including
    // each node's lumped mass once, rather than duplicated rendering vertices.
    private RigidInspectionFit RigidFit(int[] ids,D center,double mass)
    {
        Span<double> s=stackalloc double[9];s.Clear();
        Span<double> av=stackalloc double[3],bv=stackalloc double[3];
        for(int index=0;index<ids.Length;index++)
        {
            var n=nodes[ids[index]];var a=inspectionCenteredRest[index];var b=n.P-center;
            av[0]=a.X;av[1]=a.Y;av[2]=a.Z;bv[0]=b.X;bv[1]=b.Y;bv[2]=b.Z;
            for(int i=0;i<3;i++)for(int j=0;j<3;j++)s[i*3+j]+=n.Mass*av[i]*bv[j];
        }
        double trace=s[0]+s[4]+s[8];
        Span<double> eigen=stackalloc double[16]{trace,s[5]-s[7],s[6]-s[2],s[1]-s[3],
            s[5]-s[7],s[0]-s[4]-s[8],s[1]+s[3],s[2]+s[6],
            s[6]-s[2],s[1]+s[3],-s[0]+s[4]-s[8],s[5]+s[7],
            s[1]-s[3],s[2]+s[6],s[5]+s[7],-s[0]-s[4]+s[8]};
        double shift=0;for(int i=0;i<4;i++){double row=0;for(int j=0;j<4;j++)row+=Math.Abs(eigen[i*4+j]);shift=Math.Max(shift,row);}
        Span<double> q=stackalloc double[4]{1,0,0,0},next=stackalloc double[4];
        for(int iteration=0;iteration<40;iteration++)
        {
            double length=0;for(int i=0;i<4;i++){next[i]=shift*q[i];for(int j=0;j<4;j++)next[i]+=eigen[i*4+j]*q[j];length+=next[i]*next[i];}
            if(length<1e-30)break;length=Math.Sqrt(length);for(int i=0;i<4;i++)q[i]=next[i]/length;
        }
        var fit=new RigidInspectionFit(new(q[1],q[2],q[3]),q[0],0,0);
        double squared=0,maximum=0;
        for(int index=0;index<ids.Length;index++){var n=nodes[ids[index]];double residual=(n.P-center-fit.Rotate(inspectionCenteredRest[index])).Squared;squared+=n.Mass*residual;maximum=Math.Max(maximum,residual);}
        return fit with{Rms=Math.Sqrt(squared/mass),Maximum=Math.Sqrt(maximum)};
    }

    // Rest coordinates, lumped mass and slice membership change only when an
    // accepted cut publishes a new topology. Dynamic diagnostics still inspect
    // every current node and retain the original mass-weighted summation order.
    private long inspectionSliceRevision=-1;
    private int[] inspectionBands=[];
    private D[] inspectionCenteredRest=[];
    private readonly double[] inspectionBandMass=new double[5];
    private readonly D[] inspectionBandRest=new D[5];
    private void PrepareSliceInspectionRest(int[] ids)
    {
        if(inspectionSliceRevision==TopologyRevision)return;
        inspectionBands=new int[ids.Length];inspectionCenteredRest=new D[ids.Length];
        Array.Clear(inspectionBandMass);Array.Clear(inspectionBandRest);
        double mass=0;D restCenter=default;
        for(int index=0;index<ids.Length;index++)
        {
            var n=nodes[ids[index]];mass+=n.Mass;restCenter+=n.Rest*n.Mass;
            int band=Math.Clamp((int)Math.Round((n.Rest.Y-.501)/.02),0,4);inspectionBands[index]=band;
            inspectionBandMass[band]+=n.Mass;inspectionBandRest[band]+=n.Rest*n.Mass;
        }
        restCenter/=mass;
        for(int b=0;b<5;b++)if(inspectionBandMass[b]>0)inspectionBandRest[b]/=inspectionBandMass[b];
        for(int index=0;index<ids.Length;index++)inspectionCenteredRest[index]=nodes[ids[index]].Rest-restCenter;
        inspectionSliceRevision=TopologyRevision;
    }
    private readonly record struct RigidInspectionFit(D Imaginary,double Scalar,double Rms,double Maximum)
    {public D Rotate(D v)=>v+D.Cross(Imaginary,D.Cross(Imaginary,v)+v*Scalar)*2;}

    private (int[] Ids,bool Detached) SliceNodes()
    {
        PrepareSliceContact();return(sliceContactIds,sliceDetached);
    }
    private void PrepareSliceContact()
    {
        if(sliceContactRevision==TopologyRevision)return;
        var labels=ComponentLabels();int tip=0;
        for(int i=1;i<nodes.Count;i++)if(nodes[i].Rest.X>nodes[tip].Rest.X)tip=i;
        int selected=labels[tip];bool detached=labels.Any(label=>label!=selected);
        sliceContactIds=Enumerable.Range(0,nodes.Count).Where(i=>detached?labels[i]==selected:nodes[i].Rest.X>=SlicePlaneX-PlaneEpsilon).ToArray();
        blockContactIds=detached?Enumerable.Range(0,nodes.Count).Where(i=>labels[i]!=selected).ToArray():[];
        sliceDetached=detached;sliceContactRevision=TopologyRevision;
    }

    public CutResult CutSweep(Vector3 bladeA0,Vector3 bladeB0,Vector3 bladeA1,Vector3 bladeB1)
    {
        if(cuts>=MaximumCuts) return new(false,"CUT_LIMIT_OLD_STATE_HELD",0);
        if(!TryCommand(bladeA0,out var a)||!TryCommand(bladeB0,out var b)||!TryCommand(bladeA1,out var c)||!TryCommand(bladeB1,out var d)) return new(false,"CUT_COMMAND_NONFINITE_OLD_STATE_HELD",0);
        var n1=D.Cross(b-a,d-a); var n2=D.Cross(d-a,c-a);
        if(n1.Squared<1e-16 && n2.Squared<1e-16) return new(false,"CUT_DEGENERATE_OLD_STATE_HELD",0);
        bool coplanar=n1.Squared>=1e-16 && n2.Squared>=1e-16 && Math.Abs(D.Dot(n1.Normalized,c-a))<PlaneEpsilon;
        try
        {
            // Only a fully prepared, held coplanar plane can prove a no-op
            // without candidate refinement. Any touched pair uses the old path.
            if(coplanar&&PreparedSweepIsEmpty(a,n1.Normalized,new(a,b,d),new(a,d,c)))
                return new(false,"CUT_NO_NEW_MATERIAL",0);
        }
        catch(CutException e) { return new(false,e.Message+"_OLD_STATE_HELD",0); }
        var candidateNodes=new List<Node>(nodes.Count);foreach(var node in nodes)candidateNodes.Add(node.Copy());
        var candidateTets=new List<Tet>(tets.Count);foreach(var tet in tets)candidateTets.Add(tet.Copy());
        var candidatePlanes=new List<MaterialPlane>(materialPlanes);
        double before=tets.Sum(t=>t.Volume); int affected=0;
        try
        {
            if(coplanar)
                affected=CoherentCut(candidateNodes,ref candidateTets,candidatePlanes,a,n1.Normalized,[new(a,b,d),new(a,d,c)]);
            else
            {
                if(n1.Squared>=1e-16) affected+=CoherentCut(candidateNodes,ref candidateTets,candidatePlanes,a,n1.Normalized,[new(a,b,d)]);
                if(n2.Squared>=1e-16) affected+=CoherentCut(candidateNodes,ref candidateTets,candidatePlanes,a,n2.Normalized,[new(a,d,c)]);
            }
            if(affected==0) return new(false,"CUT_NO_NEW_MATERIAL",0);
            if(candidateTets.Count>MaximumTets||candidateNodes.Count>MaximumNodes) return new(false,"CUT_TOPOLOGY_BUDGET_OLD_STATE_HELD",0);
            double after=candidateTets.Sum(t=>t.Volume);
            if(Math.Abs(after-before)>Math.Max(1e-12,before*1e-9)) return new(false,"CUT_REST_VOLUME_OLD_STATE_HELD",0);
            Compact(candidateNodes,candidateTets); RebuildMass(candidateNodes,candidateTets);
            var topology=Topology(candidateTets);
            if(!topology.IsConforming)return new(false,$"CUT_NONCONFORMING_TOPOLOGY_{topology.UnmatchedInternalFaces}_{topology.NonManifoldFaces}_{topology.BoundaryFaceMismatches}_{topology.NonManifoldSurfaceEdges}_OLD_STATE_HELD",0);
            if(candidateNodes.Any(n=>!n.P.Finite||!n.Rest.Finite||!n.Velocity.Finite||!double.IsFinite(n.Mass)||n.Mass<=0)) return new(false,"CUT_STATE_INVALID_OLD_STATE_HELD",0);
            if(!Admissible(candidateNodes,candidateTets)) return new(false,"CUT_DEFORMATION_INVALID_OLD_STATE_HELD",0);
        }
        catch(CutException e) { return new(false,e.Message+"_OLD_STATE_HELD",0); }
        nodes=candidateNodes; tets=candidateTets; materialPlanes=candidatePlanes; grab=null; cuts++; TopologyRevision++;
        return new(true,"LOCAL_CELL_CUT_ACCEPTED",affected);
    }

    private bool PreparedSweepIsEmpty(D worldPoint,D worldNormal,Triangle first,Triangle second)
    {
        // Match CoherentCut's canonical plane and first held-plane lookup.
        if((Math.Abs(worldNormal.X)>=Math.Abs(worldNormal.Y)&&Math.Abs(worldNormal.X)>=Math.Abs(worldNormal.Z)?worldNormal.X:Math.Abs(worldNormal.Y)>=Math.Abs(worldNormal.Z)?worldNormal.Y:worldNormal.Z)<0) worldNormal=-worldNormal;
        double offset=D.Dot(worldNormal,worldPoint);
        var held=materialPlanes.FirstOrDefault(p=>D.Dot(p.WorldNormal,worldNormal)>.999999&&Math.Abs(p.WorldOffset-offset)<.0001);
        if(held is null)return false;
        if(emptySweepRevision!=TopologyRevision||!ReferenceEquals(emptySweepPlane,held))
        {
            // Cache only authoritative rest topology. Failed candidate planes
            // and faces never enter this cache; Step changes no rest geometry.
            emptySweepRevision=TopologyRevision;emptySweepPlane=held;emptySweepPrepared=true;emptySweepPairs=[];
            double Distance(int id)=>D.Dot(nodes[id].Rest-held.RestPoint,held.RestNormal);
            foreach(var tet in tets)
            {
                int positive=0,negative=0;
                for(int i=0;i<4;i++){double signed=Distance(tet.V[i]);if(signed>PlaneEpsilon)positive++;if(signed< -PlaneEpsilon)negative++;}
                if(positive!=0&&negative!=0){emptySweepPrepared=false;break;}
            }
            if(emptySweepPrepared)
                foreach(var pair in FaceAdjacency(tets).Values)if(pair.Count==2&&pair.IsUncut)
                {
                    var ids=FaceVertices(pair.First.Tet.V,pair.First.Face);
                    if(Math.Abs(Distance(ids.A))<=PlaneEpsilon&&Math.Abs(Distance(ids.B))<=PlaneEpsilon&&Math.Abs(Distance(ids.C))<=PlaneEpsilon)emptySweepPairs.Add(pair);
                }
        }
        if(!emptySweepPrepared)return false;
        D Map(D p)
        {
            var delta=p-held.WorldOrigin;
            var material=held.RestOrigin+held.MapX*delta.X+held.MapY*delta.Y+held.MapZ*delta.Z;
            return material-held.RestNormal*D.Dot(material-held.RestPoint,held.RestNormal);
        }
        Triangle[] region=[new(Map(first.A),Map(first.B),Map(first.C)),new(Map(second.A),Map(second.B),Map(second.C))];
        // Preserve CutPlane's pair -> region triangle -> incident tet order.
        // A hit falls back immediately, so the old path still evaluates every
        // later pair, including any exception and candidate state guard.
        foreach(var pair in emptySweepPairs)
            if(PairTouchesRegion(region,pair,nodes))return false;
        return true;
    }

    private int CoherentCut(List<Node> ns,ref List<Tet> ts,List<MaterialPlane> planes,D worldPoint,D worldNormal,Triangle[] region)
    {
        // A repeated coplanar stroke follows its first material-space cut plane.
        // This is a bounded authoring approximation: it does not continuously
        // reslice a deforming cap against the unchanged world-space blade plane.
        // First contact requires current-world blade/tet intersection. Later
        // sweeps on that held plane select only their transformed finite patch.
        if((Math.Abs(worldNormal.X)>=Math.Abs(worldNormal.Y)&&Math.Abs(worldNormal.X)>=Math.Abs(worldNormal.Z)?worldNormal.X:Math.Abs(worldNormal.Y)>=Math.Abs(worldNormal.Z)?worldNormal.Y:worldNormal.Z)<0) worldNormal=-worldNormal;
        double offset=D.Dot(worldNormal,worldPoint);
        var held=planes.FirstOrDefault(p=>D.Dot(p.WorldNormal,worldNormal)>.999999&&Math.Abs(p.WorldOffset-offset)<.0001);
        if(held is null)
        {
            Tet? first=null;
            foreach(var tet in ts)
            {
                foreach(var triangle in region)if(TriangleTouchesTet(triangle,tet,ns)){first=tet;break;}
                if(first is not null)break;
            }
            if(first is null)return 0;
            var p0=ns[first.V[0]].P;var x=ns[first.V[1]].P-p0;var y=ns[first.V[2]].P-p0;var z=ns[first.V[3]].P-p0;
            double det=D.Dot(x,D.Cross(y,z)); if(Math.Abs(det)<1e-12)throw new CutException("CUT_CURRENT_TET_DEGENERATE");
            var delta=worldPoint-p0;var bary=new D(D.Dot(delta,D.Cross(y,z))/det,D.Dot(delta,D.Cross(z,x))/det,D.Dot(delta,D.Cross(x,y))/det);
            var rest0=ns[first.V[0]].Rest;var r1=ns[first.V[1]].Rest-rest0;var r2=ns[first.V[2]].Rest-rest0;var r3=ns[first.V[3]].Rest-rest0;
            var restPoint=rest0+r1*bary.X+r2*bary.Y+r3*bary.Z;
            D Column(int k)=>x*first.Inv[0,k]+y*first.Inv[1,k]+z*first.Inv[2,k];
            var restNormal=new D(D.Dot(worldNormal,Column(0)),D.Dot(worldNormal,Column(1)),D.Dot(worldNormal,Column(2))).Normalized;
            // The bounded slice fixture authors one known material plane in its
            // mesh. First real world contact still supplies the finite patch's
            // affine map. Holding that authored plane avoids a micron-wide cell
            // beside the same mesh plane after the block settles under gravity.
            // Other planes and the ordinary free-cut mode retain the old mapping.
            if(IsSliceMode&&worldNormal.X>.999999&&Math.Abs(offset-SlicePlaneX)<.00002)
            {restPoint=new(SlicePlaneX,.501,0);restNormal=new(1,0,0);}
            var w0=D.Cross(y,z)/det;var w1=D.Cross(z,x)/det;var w2=D.Cross(x,y)/det;
            D RestColumn(int k)=>r1*(k==0?w0.X:k==1?w0.Y:w0.Z)+r2*(k==0?w1.X:k==1?w1.Y:w1.Z)+r3*(k==0?w2.X:k==1?w2.Y:w2.Z);
            held=new(worldNormal,offset,restPoint,restNormal,p0,rest0,RestColumn(0),RestColumn(1),RestColumn(2));planes.Add(held);
        }
        // A coplanar drag advances in the first-contact material coordinates.
        // Re-querying a deforming prepared cap with an unchanged world plane
        // otherwise stalls the incision as soon as that cap moves away.
        D Map(D p)
        {
            var delta=p-held.WorldOrigin;
            var material=held.RestOrigin+held.MapX*delta.X+held.MapY*delta.Y+held.MapZ*delta.Z;
            return material-held.RestNormal*D.Dot(material-held.RestPoint,held.RestNormal);
        }
        var mapped=new Triangle[region.Length];
        for(int i=0;i<region.Length;i++){var r=region[i];mapped[i]=new(Map(r.A),Map(r.B),Map(r.C));}
        return CutPlane(ns,ref ts,held.RestPoint,held.RestNormal,mapped);
    }
    private static int CutPlane(List<Node> ns,ref List<Tet> ts,D point,D normal,Triangle[] finiteRegion)
    {
        // Refinement and separation are distinct operations. Refining only hit
        // cells leaves hanging face vertices, allowing a volume-valid hinge tear.
        // Every crossing cell now shares the same edge intersection and the same
        // face triangulation, including cells outside the finite knife sweep.
        var result=new List<Tet>(ts.Count); var edges=new Dictionary<(int,int),int>();
        Span<double> signed=stackalloc double[4];
        double Distance(int id)=>D.Dot(ns[id].Rest-point,normal);
        int Intersection(int u,int v)
        {
            double du=Distance(u),dv=Distance(v);
            if(Math.Abs(du)<=PlaneEpsilon) return u;
            if(Math.Abs(dv)<=PlaneEpsilon) return v;
            var key=(Math.Min(u,v),Math.Max(u,v)); if(edges.TryGetValue(key,out int found)) return found;
            double alpha=du/(du-dv); int id=ns.Count; ns.Add(Node.Interpolate(ns[u],ns[v],alpha)); edges[key]=id; return id;
        }
        foreach(var t in ts)
        {
            int positive=0,negative=0;
            for(int i=0;i<4;i++){signed[i]=Distance(t.V[i]);if(signed[i]>PlaneEpsilon)positive++;if(signed[i]< -PlaneEpsilon)negative++;}
            if(positive==0||negative==0) { result.Add(t); continue; }
            for(int sideIndex=0;sideIndex<2;sideIndex++)
            {
                int side=sideIndex==0?1:-1;
                var polygons=new List<(List<int> Vertices,byte Tag)>();
                for(int f=0;f<4;f++)
                {
                    var input=FaceVertices(t.V,f); var output=new List<int>();
                    for(int i=0;i<3;i++)
                    {
                        int u=i==0?input.A:i==1?input.B:input.C,v=i==0?input.B:i==1?input.C:input.A; double du=Distance(u)*side,dv=Distance(v)*side;
                        bool inside=du>= -PlaneEpsilon,next=dv>= -PlaneEpsilon;
                        if(inside) AddUnique(output,u);
                        if(inside!=next) AddUnique(output,Intersection(u,v));
                    }
                    if(output.Count>=3) polygons.Add((output,t.Tags[f]));
                }
                var cap=new List<int>();
                for(int i=0;i<4;i++)
                {
                    if(Math.Abs(signed[i])<=PlaneEpsilon) AddUnique(cap,t.V[i]);
                    for(int j=i+1;j<4;j++) if(signed[i]*signed[j]<0 && Math.Abs(signed[i])>PlaneEpsilon && Math.Abs(signed[j])>PlaneEpsilon) AddUnique(cap,Intersection(t.V[i],t.V[j]));
                }
                if(cap.Count<3) throw new CutException("CUT_CAP_DEGENERATE");
                D center=default; foreach(int id in cap) center+=ns[id].Rest; center/=cap.Count;
                var axis=Math.Abs(normal.X)<.8?new D(1,0,0):new D(0,1,0); var uAxis=D.Cross(normal,axis).Normalized; var vAxis=D.Cross(normal,uAxis);
                cap=cap.OrderBy(id=>Math.Atan2(D.Dot(ns[id].Rest-center,vAxis),D.Dot(ns[id].Rest-center,uAxis))).ToList(); polygons.Add((cap,0));
                var unique=polygons.SelectMany(p=>p.Vertices).Distinct().ToArray(); var centroid=new Node(default);
                foreach(int id in unique) { centroid.P+=ns[id].P; centroid.Rest+=ns[id].Rest; centroid.Velocity+=ns[id].Velocity; }
                centroid.P/=unique.Length; centroid.Rest/=unique.Length; centroid.Velocity/=unique.Length; centroid.Old=centroid.P;
                int centerId=ns.Count; ns.Add(centroid);
                foreach(var polygon in polygons)
                {
                    int start=polygon.Vertices.IndexOf(polygon.Vertices.Min()); var p=polygon.Vertices;
                    for(int k=1;k<p.Count-1;k++)
                    {
                        int i0=p[start],i1=p[(start+k)%p.Count],i2=p[(start+k+1)%p.Count];
                        result.Add(MakeTet([centerId,i0,i1,i2],[polygon.Tag,0,0,0],ns));
                    }
                }
            }
            if(result.Count>MaximumTets||ns.Count>MaximumNodes) throw new CutException("CUT_TOPOLOGY_BUDGET");
        }
        // A finite interior patch needs a face-center: its three old corners can
        // all be crack-tip nodes connected through surrounding uncut faces.
        // Both incident tets receive the same face-center and subdivision.
        var faces=FaceAdjacency(result);var selected=new List<FaceIncidence>();
        foreach(var pair in faces.Values) if(pair.Count==2&&pair.IsUncut)
        {
            var ids=FaceVertices(pair.First.Tet.V,pair.First.Face);
            if(!(Math.Abs(Distance(ids.A))<=PlaneEpsilon&&Math.Abs(Distance(ids.B))<=PlaneEpsilon&&Math.Abs(Distance(ids.C))<=PlaneEpsilon))continue;
            if(!PairTouchesRegion(finiteRegion,pair,ns))continue;
            selected.Add(pair);
        }
        if(selected.Count==0)return 0;
        var replaced=new HashSet<Tet>();var additions=new List<Tet>();var fanNodes=new HashSet<int>();
        Span<int> faceIds=stackalloc int[3];
        foreach(var pair in selected)
        {
            var face=FaceVertices(pair.First.Tet.V,pair.First.Face);faceIds[0]=face.A;faceIds[1]=face.B;faceIds[2]=face.C;var center=new Node(default);
            foreach(int id in faceIds){center.Rest+=ns[id].Rest/3;center.P+=ns[id].P/3;center.Old+=ns[id].Old/3;center.Velocity+=ns[id].Velocity/3;fanNodes.Add(id);}
            int centerId=ns.Count;ns.Add(center);fanNodes.Add(centerId);
            for(int incident=0;incident<2;incident++)
            {
                var entry=incident==0?pair.First:pair.Second;
                var t=entry.Tet;replaced.Add(t);int opposite=t.V[entry.Face];
                for(int edge=0;edge<3;edge++)
                {
                    int a=faceIds[edge],b=faceIds[(edge+1)%3],missing=faceIds[(edge+2)%3];
                    int oldFace=Array.IndexOf(t.V,missing);
                    additions.Add(MakeTet([opposite,centerId,a,b],[2,t.Tags[oldFace],0,0],ns));
                }
            }
        }
        result.RemoveAll(t=>replaced.Contains(t));result.AddRange(additions);
        if(result.Count>MaximumTets||ns.Count>MaximumNodes)throw new CutException("CUT_TOPOLOGY_BUDGET");
        // Duplicate a plane node only between incident-tet fans disconnected by
        // the selected cut faces. Uncut fan paths keep genuine partial attachment.
        SplitNodeFans(ns,result,fanNodes);
        // Two cut faces can meet along an edge whose endpoints both remain
        // crack-tip nodes. Its midpoint must split between the two sides too.
        // Bisect that edge in its entire tetrahedral star before splitting the
        // new node fan, so no hidden hanging face is introduced by this repair.
        for(int repair=0;repair<4;repair++)
        {
            var bad=BoundaryEdges(result).Where(x=>x.Value>2).Select(x=>x.Key).ToArray();
            if(bad.Length==0)break;
            foreach(var (a,b) in bad)
            {
                int midpoint=ns.Count;ns.Add(Node.Interpolate(ns[a],ns[b],.5));
                var refined=new List<Tet>(result.Count);
                foreach(var t in result)
                {
                    int ia=Array.IndexOf(t.V,a),ib=Array.IndexOf(t.V,b);
                    if(ia<0||ib<0){refined.Add(t);continue;}
                    var va=(int[])t.V.Clone();var vb=(int[])t.V.Clone();va[ib]=midpoint;vb[ia]=midpoint;
                    var ta=(byte[])t.Tags.Clone();var tb=(byte[])t.Tags.Clone();ta[ia]=0;tb[ib]=0;
                    refined.Add(MakeTet(va,ta,ns));refined.Add(MakeTet(vb,tb,ns));
                }
                result=refined;SplitNodeFans(ns,result,[midpoint]);
                if(result.Count>MaximumTets||ns.Count>MaximumNodes)throw new CutException("CUT_TOPOLOGY_BUDGET");
            }
        }
        ts=result;return selected.Count*2;
    }
    private static void SplitNodeFans(List<Node> ns,List<Tet> result,IEnumerable<int> candidates)
    {
        var fanNodes=candidates.ToHashSet();
        var tetIds=new Dictionary<Tet,int>(result.Count);for(int i=0;i<result.Count;i++)tetIds.Add(result[i],i);
        var incident=new Dictionary<int,List<int>>();var links=new Dictionary<int,List<(int,int)>>();
        foreach(int id in fanNodes){incident[id]=[];links[id]=[];}
        for(int i=0;i<result.Count;i++)foreach(int id in result[i].V)if(incident.TryGetValue(id,out var list))list.Add(i);
        foreach(var pair in FaceAdjacency(result).Values)if(pair.Count==2&&pair.IsUncut)
        {
            var face=FaceVertices(pair.First.Tet.V,pair.First.Face);
            AddLink(face.A);AddLink(face.B);AddLink(face.C);
            void AddLink(int id){if(links.TryGetValue(id,out var list))list.Add((tetIds[pair.First.Tet],tetIds[pair.Second.Tet]));}
        }
        // Tet indices already form a dense parent domain. Reuse these arrays
        // across node fans while preserving union calls and GroupBy's original
        // first-root / incident-tet order; no numerical operation changes.
        var parent=new int[result.Count];var groupIndex=new int[result.Count];var groupStamp=new int[result.Count];
        var heads=new int[result.Count];var tails=new int[result.Count];var next=new int[result.Count];int stamp=0;
        int Find(int i){while(parent[i]!=i){parent[i]=parent[parent[i]];i=parent[i];}return i;}
        foreach(int id in fanNodes)
        {
            foreach(int tet in incident[id])parent[tet]=tet;
            foreach(var (a,b) in links[id])parent[Find(b)]=Find(a);
            int groups=0;stamp++;
            foreach(int tet in incident[id])
            {
                int root=Find(tet);next[tet]=-1;
                if(groupStamp[root]!=stamp)
                {groupStamp[root]=stamp;groupIndex[root]=groups;heads[groups]=tet;tails[groups]=tet;groups++;}
                else
                {int group=groupIndex[root];next[tails[group]]=tet;tails[group]=tet;}
            }
            for(int group=1;group<groups;group++)
            {
                int duplicate=ns.Count;ns.Add(ns[id].Copy());
                for(int tet=heads[group];tet>=0;tet=next[tet])for(int v=0;v<4;v++)if(result[tet].V[v]==id)result[tet].V[v]=duplicate;
            }
        }
    }
    private static Dictionary<(int A,int B),int> BoundaryEdges(List<Tet> ts)
    {
        var edges=new Dictionary<(int,int),int>();
        foreach(var t in ts)for(int f=0;f<4;f++)if(t.Tags[f]!=0)
        {
            var ids=FaceVertices(t.V,f);
            AddEdge(ids.A,ids.B);AddEdge(ids.B,ids.C);AddEdge(ids.C,ids.A);
        }
        return edges;
        void AddEdge(int a,int b){if(a>b)(a,b)=(b,a);edges[(a,b)]=edges.GetValueOrDefault((a,b))+1;}
    }
    private static Dictionary<FaceKey,FaceIncidence> FaceAdjacency(List<Tet> ts)
    {
        var faces=new Dictionary<FaceKey,FaceIncidence>(ts.Count*2);
        foreach(var t in ts)for(int f=0;f<4;f++)
        {
            var key=FaceKeyOf(t.V,f);
            // Updating an existing value retains Dictionary's first-insertion
            // order. Only the first two entries are read; overflow still counts
            // toward the same nonmanifold topology rejection.
            ref var entries=ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(faces,key,out _);
            entries.Add(t,f);
        }
        return faces;
    }
    private static bool PairTouchesRegion(Triangle[] region,FaceIncidence pair,List<Node> ns)
    {
        foreach(var triangle in region)
            if(TriangleTouchesTet(triangle,pair.First.Tet,ns,true)||TriangleTouchesTet(triangle,pair.Second.Tet,ns,true))return true;
        return false;
    }
    private static void AddUnique(List<int> list,int id) { if(!list.Contains(id)) list.Add(id); }
    private static bool TriangleTouchesTet(Triangle triangle,Tet t,List<Node> ns,bool material=false)
    {
        D Position(int id)=>material?ns[id].Rest:ns[id].P;
        // With I inside vertices in a closed N-vertex loop, output count is
        // I+transitions <= floor(3N/2), even with redundant epsilon vertices.
        // Four clips bound 3->4->6->9->13. Preserve the old arithmetic order.
        Span<D> polygon=stackalloc D[16],next=stackalloc D[16];int count=3;
        polygon[0]=triangle.A;polygon[1]=triangle.B;polygon[2]=triangle.C;
        for(int f=0;f<4 && count>=3;f++)
        {
            var ids=FaceVertices(t.V,f); var a=Position(ids.A); var normal=D.Cross(Position(ids.B)-a,Position(ids.C)-a);
            if(normal.Squared<1e-20) throw new CutException("CUT_CURRENT_TET_DEGENERATE");
            if(D.Dot(normal,Position(t.V[f])-a)>0) normal=-normal; normal=normal.Normalized;
            int nextCount=0;
            for(int i=0;i<count;i++)
            {
                var u=polygon[i]; var v=polygon[(i+1)%count]; double du=D.Dot(u-a,normal),dv=D.Dot(v-a,normal);
                bool inside=du<=PlaneEpsilon,other=dv<=PlaneEpsilon;
                if(inside) next[nextCount++]=u;
                if(inside!=other) next[nextCount++]=u+(v-u)*(du/(du-dv));
            }
            var previous=polygon;polygon=next;next=previous;count=nextCount;
        }
        if(count<3) return false;
        D area=default; for(int i=1;i<count-1;i++) area+=D.Cross(polygon[i]-polygon[0],polygon[i+1]-polygon[0]);
        return area.Squared>1e-16;
    }

    private static Tet MakeTet(int[] ids,byte[] tags,List<Node> ns)
    {
        // Every caller transfers fresh arrays; ownership stays in this tet.
        var v=ids; var flags=tags;
        var a=ns[v[1]].Rest-ns[v[0]].Rest; var b=ns[v[2]].Rest-ns[v[0]].Rest; var c=ns[v[3]].Rest-ns[v[0]].Rest;
        double determinant=D.Dot(a,D.Cross(b,c));
        if(Math.Abs(determinant)/6<MinimumRestVolume) throw new CutException("CUT_TINY_ELEMENT");
        if(determinant<0) { (v[2],v[3])=(v[3],v[2]); (flags[2],flags[3])=(flags[3],flags[2]); (b,c)=(c,b); determinant=-determinant; }
        var r0=D.Cross(b,c)/determinant; var r1=D.Cross(c,a)/determinant; var r2=D.Cross(a,b)/determinant;
        double[,] inverse={{r0.X,r0.Y,r0.Z},{r1.X,r1.Y,r1.Z},{r2.X,r2.Y,r2.Z}};
        var restEdges=new double[12];int edge=0;
        for(int i=0;i<4;i++)for(int j=i+1;j<4;j++)
        {double squared=(ns[v[i]].Rest-ns[v[j]].Rest).Squared;restEdges[edge]=squared;restEdges[edge+6]=Math.Sqrt(squared);edge++;}
        return new(v,flags,determinant/6,inverse,restEdges);
    }
    private static int[] Face(int[] v,int opposite)=>opposite switch
    { 0=>[v[1],v[2],v[3]],1=>[v[0],v[3],v[2]],2=>[v[0],v[1],v[3]],_=>[v[0],v[2],v[1]] };
    private static (int A,int B,int C) FaceVertices(int[] v,int opposite)=>opposite switch
    {0=>(v[1],v[2],v[3]),1=>(v[0],v[3],v[2]),2=>(v[0],v[1],v[3]),_=>(v[0],v[2],v[1])};
    private static FaceKey FaceKeyOf(int[] v,int opposite)
    {var ids=FaceVertices(v,opposite);return FaceKey.Of(ids.A,ids.B,ids.C);}
    private static void Compact(List<Node> ns,List<Tet> ts)
    {
        var used=new bool[ns.Count];foreach(var t in ts)foreach(int id in t.V)used[id]=true;
        var map=new int[ns.Count]; var compact=new List<Node>(ns.Count);
        for(int id=0;id<used.Length;id++)if(used[id]) { map[id]=compact.Count; compact.Add(ns[id]); }
        foreach(var t in ts) for(int i=0;i<4;i++) t.V[i]=map[t.V[i]];
        ns.Clear(); ns.AddRange(compact);
    }
    private static void RebuildMass(List<Node> ns,List<Tet> ts)
    { foreach(var n in ns) n.Mass=0; foreach(var t in ts) foreach(int id in t.V) ns[id].Mass+=t.Volume*Density/4; }
    private static bool Admissible(List<Node> ns,List<Tet> ts)
    {
        if(ns.Any(n=>!n.P.Finite||!n.Velocity.Finite))return false;
        foreach(var t in ts)
        {
            var a=ns[t.V[0]].P;var b=ns[t.V[1]].P-a;var c=ns[t.V[2]].P-a;var d=ns[t.V[3]].P-a;
            double ratio=D.Dot(b,D.Cross(c,d))/(6*t.Volume);if(!double.IsFinite(ratio)||ratio<.2||ratio>4)return false;
            int edge=0;
            for(int i=0;i<4;i++)for(int j=i+1;j<4;j++)
            {double stretch=(ns[t.V[i]].P-ns[t.V[j]].P).Squared/t.RestEdges[edge++];if(!double.IsFinite(stretch)||stretch>9)return false;}
        }
        return true;
    }

    public SurfaceData ExportSurface()
    {
        // Public exports remain independent snapshots. Only the synchronous
        // sample renderer borrows the model's private reusable working arrays.
        var surface=UpdateSurface();
        return new(surface.Positions.ToArray(),surface.Normals.ToArray(),surface.Indices.ToArray(),surface.CutIndices.ToArray())
            {RestPositions=surface.RestPositions.ToArray()};
    }
    public SoftMeatDiagnostics Inspect()
    {
        PrepareInspectionTopology();
        bool finite=nodes.All(n=>n.P.Finite&&n.Velocity.Finite&&n.Rest.Finite&&double.IsFinite(n.Mass)); double ratio=double.PositiveInfinity,strain=0;
        foreach(var t in tets)
        {
            var a=nodes[t.V[0]].P; var b=nodes[t.V[1]].P-a; var c=nodes[t.V[2]].P-a; var d=nodes[t.V[3]].P-a;
            ratio=Math.Min(ratio,D.Dot(b,D.Cross(c,d))/(6*t.Volume));
            int edge=6;
            for(int i=0;i<4;i++) for(int j=i+1;j<4;j++)
            { double rest=t.RestEdges[edge++]; strain=Math.Max(strain,Math.Abs((nodes[t.V[i]].P-nodes[t.V[j]].P).Length/rest-1)); }
        }
        return new(finite,inspectionRestVolume,inspectionTotalMass,ratio,strain,inspectionOuterTriangles,inspectionCutTriangles);
    }
    private long inspectionTopologyRevision=-1;
    private double inspectionRestVolume,inspectionTotalMass;
    private int inspectionOuterTriangles,inspectionCutTriangles;
    private void PrepareInspectionTopology()
    {
        if(inspectionTopologyRevision==TopologyRevision)return;
        inspectionRestVolume=tets.Sum(t=>t.Volume);inspectionTotalMass=nodes.Sum(n=>n.Mass);
        int outer=0,cut=0;
        foreach(var t in tets){outer+=t.Tags.Count(x=>x==1);cut+=t.Tags.Count(x=>x==2);}
        inspectionOuterTriangles=outer;inspectionCutTriangles=cut;inspectionTopologyRevision=TopologyRevision;
    }
    public SoftMeatTopologyDiagnostics InspectTopology()
    {
        if(topologyDiagnosticsRevision!=TopologyRevision)
        {topologyDiagnostics=Topology(tets);topologyDiagnosticsRevision=TopologyRevision;}
        return topologyDiagnostics;
    }
    private static SoftMeatTopologyDiagnostics Topology(List<Tet> ts)
    {
        int unmatched=0,nonManifold=0,boundaryMismatch=0;
        var boundaryEdges=new Dictionary<(int,int),int>();
        foreach(var pair in FaceAdjacency(ts).Values)
        {
            if(pair.Count>2)nonManifold++;
            if(pair.Count==1&&pair.First.Tet.Tags[pair.First.Face]==0)unmatched++;
            if(pair.Count==2&&!pair.IsUncut)boundaryMismatch++;
            if(pair.Count==1&&pair.First.Tet.Tags[pair.First.Face]!=0)
            {
                var ids=FaceVertices(pair.First.Tet.V,pair.First.Face);
                AddEdge(ids.A,ids.B);AddEdge(ids.B,ids.C);AddEdge(ids.C,ids.A);
            }
        }
        int badEdges=0;foreach(int count in boundaryEdges.Values)if(count!=2)badEdges++;
        return new(unmatched==0&&nonManifold==0&&boundaryMismatch==0&&badEdges==0,unmatched,nonManifold,boundaryMismatch,badEdges);
        void AddEdge(int a,int b){if(a>b)(a,b)=(b,a);boundaryEdges[(a,b)]=boundaryEdges.GetValueOrDefault((a,b))+1;}
    }
    public string StateFingerprint()
    {
        using var stream=new MemoryStream(); using var w=new BinaryWriter(stream);
        w.Write(TopologyRevision); w.Write(cuts); w.Write(nodes.Count);
        foreach(var n in nodes) foreach(double v in new[]{n.P.X,n.P.Y,n.P.Z,n.Old.X,n.Old.Y,n.Old.Z,n.Rest.X,n.Rest.Y,n.Rest.Z,n.Velocity.X,n.Velocity.Y,n.Velocity.Z,n.Mass}) w.Write(v);
        w.Write(tets.Count); foreach(var t in tets) { foreach(int id in t.V) w.Write(id); w.Write(t.Tags); foreach(double lambda in t.Lambda) w.Write(lambda); }
        w.Write(grab is not null); if(grab is { } g) { foreach(int id in g.Ids) w.Write(id); foreach(double weight in g.Weights) w.Write(weight); w.Write(g.Target.X); w.Write(g.Target.Y); w.Write(g.Target.Z); }
        w.Write(AppliedSteps);w.Write(RejectedSteps);w.Write(materialPlanes.Count);
        w.Write(IsSliceMode);w.Write(SliceThickness);w.Write(strainModulus);w.Write(volumeModulus);w.Write(damping);w.Write(bladePushApplied);
        foreach(var p in materialPlanes)foreach(double v in new[]{p.WorldNormal.X,p.WorldNormal.Y,p.WorldNormal.Z,p.WorldOffset,p.RestPoint.X,p.RestPoint.Y,p.RestPoint.Z,p.RestNormal.X,p.RestNormal.Y,p.RestNormal.Z,p.WorldOrigin.X,p.WorldOrigin.Y,p.WorldOrigin.Z,p.RestOrigin.X,p.RestOrigin.Y,p.RestOrigin.Z,p.MapX.X,p.MapX.Y,p.MapX.Z,p.MapY.X,p.MapY.Y,p.MapY.Z,p.MapZ.X,p.MapZ.Y,p.MapZ.Z})w.Write(v);
        w.Flush(); return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stream.ToArray()));
    }
    private int Components()
    {ComponentLabels();return componentCount;}
    private int[] ComponentLabels()
    {
        if(componentRevision==TopologyRevision)return componentLabels;
        var parent=new int[nodes.Count];for(int i=0;i<parent.Length;i++)parent[i]=i;
        int Find(int x) { while(parent[x]!=x) { parent[x]=parent[parent[x]]; x=parent[x]; } return x; }
        foreach(var t in tets) for(int i=1;i<4;i++) { int a=Find(t.V[0]),b=Find(t.V[i]); parent[b]=a; }
        componentLabels=new int[nodes.Count];var roots=new HashSet<int>();
        for(int i=0;i<componentLabels.Length;i++){int root=Find(i);componentLabels[i]=root;roots.Add(root);}
        componentCount=roots.Count;componentRevision=TopologyRevision;return componentLabels;
    }
    private static bool TryCommand(Vector3 value,out D result)
    {
        result=default; if(!float.IsFinite(value.X)||!float.IsFinite(value.Y)||!float.IsFinite(value.Z)||Math.Abs(value.X)>16||Math.Abs(value.Y)>16||Math.Abs(value.Z)>16) return false;
        double Q(float x)=>Math.Round(x*100000,MidpointRounding.ToEven)/100000;
        result=new(Q(value.X),Q(value.Y),Q(value.Z)); return true;
    }
    private static bool RayTriangle(D origin,D direction,D a,D b,D c,out double distance,out double u,out double v)
    {
        distance=u=v=0; var e1=b-a; var e2=c-a; var p=D.Cross(direction,e2); double det=D.Dot(e1,p); if(Math.Abs(det)<1e-12) return false;
        var t=origin-a; u=D.Dot(t,p)/det; if(u<0||u>1) return false; var q=D.Cross(t,e1); v=D.Dot(direction,q)/det;
        if(v<0||u+v>1) return false; distance=D.Dot(e2,q)/det; return distance>=0;
    }
    private readonly record struct Triangle(D A,D B,D C);
    private sealed record MaterialPlane(D WorldNormal,double WorldOffset,D RestPoint,D RestNormal,
        D WorldOrigin,D RestOrigin,D MapX,D MapY,D MapZ);
    private readonly record struct FaceKey(int A,int B,int C)
    { public static FaceKey Of(int a,int b,int c) { if(a>b)(a,b)=(b,a); if(b>c)(b,c)=(c,b); if(a>b)(a,b)=(b,a); return new(a,b,c); } }
    private struct FaceIncidence
    {
        public (Tet Tet,int Face) First,Second;
        public int Count;
        public readonly bool IsUncut=>First.Tet.Tags[First.Face]==0&&Second.Tet.Tags[Second.Face]==0;
        public void Add(Tet tet,int face)
        {if(Count==0)First=(tet,face);else if(Count==1)Second=(tet,face);Count++;}
    }
    private sealed class CutException(string message):Exception(message);
    private sealed class Grab(int[] ids,double[] weights,D target)
    { public int[] Ids=ids; public double[] Weights=weights; public D Target=target; }
    private sealed class Node(D rest)
    {
        public D Rest=rest,P=rest,Old=rest,Velocity; public double Mass;
        public Node Copy()=>new(Rest){P=P,Old=Old,Velocity=Velocity,Mass=Mass};
        public static Node Interpolate(Node a,Node b,double t)=>new(a.Rest+(b.Rest-a.Rest)*t)
        { P=a.P+(b.P-a.P)*t,Old=a.Old+(b.Old-a.Old)*t,Velocity=a.Velocity+(b.Velocity-a.Velocity)*t };
    }
    private sealed class Tet(int[] vertices,byte[] tags,double volume,double[,] inverse,double[] restEdges)
    {
        public int[] V=vertices; public byte[] Tags=tags; public double Volume=volume; public readonly double[,] Inv=inverse; public double[] Lambda=new double[7];
        public readonly double[] RestEdges=restEdges;
        public Tet Copy()=>new((int[])V.Clone(),(byte[])Tags.Clone(),Volume,Inv,RestEdges);
    }
    private readonly record struct D(double X,double Y,double Z)
    {
        public bool Finite=>double.IsFinite(X)&&double.IsFinite(Y)&&double.IsFinite(Z);
        public double Squared=>X*X+Y*Y+Z*Z; public double Length=>Math.Sqrt(Squared); public D Normalized=>this/Length;
        public Vector3 Float=>new((float)X,(float)Y,(float)Z);
        [MethodImpl(MethodImplOptions.AggressiveInlining)] public static D operator +(D a,D b)=>new(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
        [MethodImpl(MethodImplOptions.AggressiveInlining)] public static D operator -(D a,D b)=>new(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
        [MethodImpl(MethodImplOptions.AggressiveInlining)] public static D operator -(D a)=>new(-a.X,-a.Y,-a.Z);
        [MethodImpl(MethodImplOptions.AggressiveInlining)] public static D operator *(D a,double b)=>new(a.X*b,a.Y*b,a.Z*b);
        [MethodImpl(MethodImplOptions.AggressiveInlining)] public static D operator /(D a,double b)=>new(a.X/b,a.Y/b,a.Z/b);
        [MethodImpl(MethodImplOptions.AggressiveInlining)] public static double Dot(D a,D b)=>a.X*b.X+a.Y*b.Y+a.Z*b.Z;
        [MethodImpl(MethodImplOptions.AggressiveInlining)] public static D Cross(D a,D b)=>new(a.Y*b.Z-a.Z*b.Y,a.Z*b.X-a.X*b.Z,a.X*b.Y-a.Y*b.X);
        public static D Min(D a,D b)=>new(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Min(a.Z,b.Z));
        public static D Max(D a,D b)=>new(Math.Max(a.X,b.X),Math.Max(a.Y,b.Y),Math.Max(a.Z,b.Z));
    }
}
