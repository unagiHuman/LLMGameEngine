using System.Numerics;
using Engine.Physics;

internal static partial class Program
{
    private const long ShapeSweepH = S / 256;
    private static string ShapeSweepText(ShapeSweepHit? hit) => hit is not { } h ? "miss" :
        string.Join(',',h.BodyA,h.BodyB,h.ChildA,h.ChildB,h.FeatureId,h.FractionRaw,h.LowerFractionRaw,h.StartedOverlap,h.ProximityBand)+":"+V(h.Point)+":"+V(h.Normal);
    private static ShapeSweepHit ShapeSweepRequired(string name,ShapeSweepHit? hit)
    {
        Check(name+"-hit",hit.HasValue);
        var h=hit!.Value;
        Check(name+"-bounds",h.FractionRaw>=0&&h.FractionRaw<=S&&h.LowerFractionRaw>=0&&h.LowerFractionRaw<=h.FractionRaw&&h.FractionRaw-h.LowerFractionRaw<=4096);
        Check(name+"-numeric-proximity-classification",h.ProximityBand);
        Check(name+"-unit",BigInteger.Abs(DotOracle(h.Normal,h.Normal)-S)<=8);
        Payload.Add("shape-sweep\t"+name+"\t"+ShapeSweepText(h));
        return h;
    }
    private static void ShapeSweepRejected(string name,string code,Action action)
    {
        string actual="none";try{action();}catch(RigidBodyException ex){actual=ex.Code;}
        Check(name,actual==code);Payload.Add("shape-sweep-reject\t"+name+"\t"+actual);
    }

    // Independent Q128 normalized-Euler motion and polynomial frame. These
    // operations do not call production PoseAt, Quaternion/Matrix or support.
    private static (HVec Position,HVec[] Axes) ShapeSweepMotionOracle(ContactBody body,long duration,long fraction,PhysicsVector3 omega)
    {
        BigInteger time=HPRound((BigInteger)duration*fraction*HP,(BigInteger)S*S);
        var q=body.State.Orientation;
        BigInteger x=(BigInteger)q.XRaw*HP/S,y=(BigInteger)q.YRaw*HP/S,z=(BigInteger)q.ZRaw*HP/S,w=(BigInteger)q.WRaw*HP/S;
        var o=H(omega);var half=time/2;
        BigInteger dx=HPRound(o.X*w+o.Y*z-o.Z*y,HP),dy=HPRound(-o.X*z+o.Y*w+o.Z*x,HP),dz=HPRound(o.X*y-o.Y*x+o.Z*w,HP),dw=-HPRound(o.X*x+o.Y*y+o.Z*z,HP);
        x+=HPRound(dx*half,HP);y+=HPRound(dy*half,HP);z+=HPRound(dz*half,HP);w+=HPRound(dw*half,HP);
        var norm=HPSqrt(x*x+y*y+z*z+w*w);x=HPRound(x*HP,norm);y=HPRound(y*HP,norm);z=HPRound(z*HP,norm);w=HPRound(w*HP,norm);
        BigInteger P(BigInteger n)=>HPRound(n,HP);
        HVec[] axes=[new(HP-2*P(y*y+z*z),2*P(x*y+z*w),2*P(x*z-y*w)),new(2*P(x*y-z*w),HP-2*P(x*x+z*z),2*P(y*z+x*w)),new(2*P(x*z+y*w),2*P(y*z-x*w),HP-2*P(x*x+y*y))];
        return(H(body.State.Position)+H(body.State.Velocity)*time,axes);
    }
    private static BigInteger ShapeSweepFloorGapOracle(ContactBody body,long duration,long fraction,PhysicsVector3 omega)
    {
        var pose=ShapeSweepMotionOracle(body,duration,fraction,omega);var d=body.State.Definition.Dimensions;
        BigInteger radius=body.State.Definition.Shape switch
        {
            RigidShape.Sphere=>(BigInteger)d.XRaw*HP/S,
            RigidShape.Capsule=>(BigInteger)d.XRaw*HP/S+HPRound(BigInteger.Abs(pose.Axes[1].Y)*d.YRaw,S),
            _=>HPRound(BigInteger.Abs(pose.Axes[0].Y)*d.XRaw+BigInteger.Abs(pose.Axes[1].Y)*d.YRaw+BigInteger.Abs(pose.Axes[2].Y)*d.ZRaw,S)
        };
        return pose.Position.Y-radius;
    }
    private static void ShapeSweepFloorOracleCheck(string name,ContactBody body,ShapeSweepHit hit,PhysicsVector3 omega)
    {
        var gap=ShapeSweepFloorGapOracle(body,ShapeSweepH,hit.FractionRaw,omega);
        Check(name+"-independent-distance-band",BigInteger.Abs(gap)*S<=4096*HP);
        Check(name+"-shared-witness-floor",BigInteger.Abs((BigInteger)hit.Point.YRaw)<=4096);
        Payload.Add("shape-sweep-oracle\t"+name+"\t"+HPRound(gap*S,HP));
    }

    private static void ShapeCcdSuite()
    {
        var floor=new RigidPlane(100,PhysicsVector3.UnitY,0);
        RigidGeometry[] shapes=[RigidGeometry.Sphere(S/8),RigidGeometry.Box(new(S/4,S/8,S/4)),RigidGeometry.Capsule(S/8,S/4)];
        foreach(var geometry in shapes)
        {
            long extent=geometry.ShapeKind==RigidGeometryKind.Capsule?3*S/8:S/8;
            var b=ShapeBody(1,geometry,new(0,extent+S/32,0),velocity:new(0,-16*S,0));
            var before=b;string name="linear-plane-"+geometry.ShapeKind;
            var hit=ShapeSweepRequired(name,RigidShapeSweep.AgainstPlane(b,floor,ShapeSweepH));
            Check(name+"-analytic-fraction",Math.Abs(hit.FractionRaw-S/2)<=4096);
            Check(name+"-body-plane-order",hit.BodyA==1&&hit.BodyB==100&&hit.ChildA==0&&hit.ChildB==0&&hit.Normal==-PhysicsVector3.UnitY);
            Check(name+"-input-owned",before==b);ShapeSweepFloorOracleCheck(name,b,hit,default);
            Check(name+"-away-miss",RigidShapeSweep.AgainstPlane(b with{State=b.State with{Velocity=new(0,16*S,0)}},floor,ShapeSweepH) is null);
        }
        var sphere=RigidGeometry.Sphere(S/8);var a=ShapeBody(1,sphere,velocity:new(16*S,0,0));var bSphere=ShapeBody(2,sphere,new(5*S/16,0,0),velocity:new(-16*S,0,0));
        var pair=ShapeSweepRequired("relative-spheres",RigidShapeSweep.Between(a,bSphere,ShapeSweepH));
        Check("shape-sweep-relative-analytic",Math.Abs(pair.FractionRaw-S/2)<=4096&&Near(pair.Point,new(5*S/32,0,0),4096));
        var reverse=ShapeSweepRequired("relative-spheres-reversed",RigidShapeSweep.Between(bSphere,a,ShapeSweepH));
        Check("shape-sweep-argument-normal-order",pair.BodyA==reverse.BodyB&&pair.BodyB==reverse.BodyA&&pair.Normal==-reverse.Normal&&Near(pair.Point,reverse.Point,4096));
        foreach(var firstGeometry in shapes)foreach(var secondGeometry in shapes)
        {
            long x1=firstGeometry.Dimensions.XRaw,x2=secondGeometry.Dimensions.XRaw;
            var first=ShapeBody(1,firstGeometry,velocity:new(16*S,0,0));var second=ShapeBody(2,secondGeometry,new(x1+x2+S/16,0,0),velocity:new(-16*S,0,0));
            string name="primitive-pair-"+firstGeometry.ShapeKind+"-"+secondGeometry.ShapeKind;
            var hit=ShapeSweepRequired(name,RigidShapeSweep.Between(first,second,ShapeSweepH));
            Check(name+"-analytic-space",BigInteger.Abs((BigInteger)hit.FractionRaw-S/2)*(S/8)<=4096*(BigInteger)S);
        }
        var caps=RigidGeometry.Capsule(S/8,S/4);
        RigidGeometry[] targets=[sphere,RigidGeometry.Box(new(S/8,S/2,S/2)),caps];
        foreach(var targetGeometry in targets)
        {
            var moving=ShapeBody(1,caps,new(-5*S/16,0,0),velocity:new(32*S,0,0));var target=ShapeBody(2,targetGeometry,isStatic:true);
            var hit=ShapeSweepRequired("capsule-target-"+targetGeometry.ShapeKind,RigidShapeSweep.Between(moving,target,ShapeSweepH));
            Check("capsule-target-analytic-space-"+targetGeometry.ShapeKind,BigInteger.Abs((BigInteger)hit.FractionRaw-S/2)*(S/8)<=4096*(BigInteger)S);
            var independentPosition=new PhysicsVector3(-5*S/16+checked((long)HPRound((BigInteger)32*S*ShapeSweepH*hit.FractionRaw,(BigInteger)S*S)),0,0);
            var evaluated=moving with{State=moving.State with{Position=independentPosition}};
            var oracle=targetGeometry.ShapeKind==RigidGeometryKind.Box?CapsuleBoxOracle(evaluated,target):CapsulePairOracle(evaluated,target);
            Check("capsule-target-distance-band-"+targetGeometry.ShapeKind,BigInteger.Abs(oracle.Gap)*S<=4096*HP);
        }
        // Rounded AABB corner expansion is not a capsule/sphere contact.
        var corner=ShapeBody(1,RigidGeometry.Capsule(S/4,0),new(-17*S/64,21*S/64,21*S/64),velocity:new(32*S,0,0));
        var cornerBox=ShapeBody(2,RigidGeometry.Box(new(S/8,S/8,S/8)),isStatic:true);
        Check("shape-sweep-expanded-box-corner-miss",RigidShapeSweep.Between(corner,cornerBox,ShapeSweepH) is null);
        // Preserved Lab failure: a rounded capsule endpoint almost touches a
        // tall box face. A centre-direction GJK simplex exhausted64 iterations.
        var nearFace=ShapeBody(1,RigidGeometry.Capsule(S/4,S/2),new(-3_751_256_597,6_466_113_238,0),4*S,new(0,0,3_155_832_315,2_913_325_672),velocity:new(24*S,0,0));
        var tall=ShapeBody(2,RigidGeometry.Box(new(S/8,2*S,S)),new(0,2*S,0),isStatic:true);
        var faceGap=CapsuleBoxOracle(nearFace,tall).Gap;
        Check("shape-sweep-curved-face-independent-separated",faceGap*S>4096*HP);
        Check("shape-sweep-curved-face-zero-duration-miss",RigidShapeSweep.Between(nearFace,tall,0) is null);
        var faceHit=ShapeSweepRequired("shape-curved-face-convergence-regression",RigidShapeSweep.Between(nearFace,tall,ShapeSweepH));
        var facePosition=nearFace.State.Position+new PhysicsVector3(checked((long)HPRound((BigInteger)24*S*ShapeSweepH*faceHit.FractionRaw,(BigInteger)S*S)),0,0);
        Check("shape-sweep-curved-face-independent-band",BigInteger.Abs(CapsuleBoxOracle(nearFace with{State=nearFace.State with{Position=facePosition}},tall).Gap)*S<=4096*HP);
        // Mixed legacy dimensions5..8 stay valid and never enter new factories.
        var legacy=new ContactBody(GBody(2,RigidShape.Box,new(5*S,S,S)),true);
        var mixed=ShapeBody(1,caps,new(-5*S-S/8-S/32,0,0),velocity:new(16*S,0,0));
        _=ShapeSweepRequired("mixed-legacy-large-box",RigidShapeSweep.Between(mixed,legacy,ShapeSweepH));

        // Pure rotation of a box must not use only its endpoint AABBs or ignore
        // rotation. Independent Q128 motion checks the returned geometric band.
        var q=FixtureQuaternion(0,0,.1,1);var boxGeometry=RigidGeometry.Box(new(S/4,S/4,S/4));
        long inertia=checked((long)HPRound((BigInteger)S,12));
        var rotating=ShapeBody(1,boxGeometry,q:q,momentum:new(0,0,8*inertia));
        long support=checked((long)HPRound(-ShapeSweepFloorGapOracle(rotating,ShapeSweepH,0,default)*S,HP));
        rotating=rotating with{State=rotating.State with{Position=new(0,support+S/1024,0)}};
        var rotHit=ShapeSweepRequired("rotating-box-plane",RigidShapeSweep.AgainstPlane(rotating,floor,ShapeSweepH));
        ShapeSweepFloorOracleCheck("rotating-box-plane",rotating,rotHit,new(0,0,8*S));
        Check("rotating-box-interior-time",rotHit.FractionRaw>0&&rotHit.FractionRaw<S);
        var pose=RigidShapeSweep.PoseAt(rotating,ShapeSweepH,rotHit.FractionRaw);var hpPose=ShapeSweepMotionOracle(rotating,ShapeSweepH,rotHit.FractionRaw,new(0,0,8*S));
        var actualAxes=HFrame(pose.State.Orientation);
        for(int i=0;i<3;i++)Check("shape-sweep-independent-euler-frame-"+i,BigInteger.Abs(actualAxes[i].X-hpPose.Axes[i].X)*S<=1024*HP&&BigInteger.Abs(actualAxes[i].Y-hpPose.Axes[i].Y)*S<=1024*HP&&BigInteger.Abs(actualAxes[i].Z-hpPose.Axes[i].Z)*S<=1024*HP);
        var overlapping=rotating with{State=rotating.State with{Position=new(0,support,0),AngularMomentum=new(0,0,-8*inertia)}};
        ShapeSweepRejected("shape-sweep-uncertified-rotating-near","SHAPE_SWEEP_INITIAL_ROTATION_PROXIMITY",()=>RigidShapeSweep.AgainstPlane(overlapping,floor,ShapeSweepH));
        var exiting=overlapping with{State=overlapping.State with{Velocity=new(0,16*S,0)}};
        Check("shape-sweep-certified-rotation-exit",RigidShapeSweep.AgainstPlane(exiting,floor,ShapeSweepH) is null);
        var tooDeep=exiting with{State=exiting.State with{Position=new(0,support-4096,0)}};
        ShapeSweepRejected("shape-sweep-exit-depth-gate","SHAPE_SWEEP_INITIAL_ROTATION_PROXIMITY",()=>RigidShapeSweep.AgainstPlane(tooDeep,floor,ShapeSweepH));

        var compound=RigidGeometry.Compound([new(2,sphere,new(-S/2,0,0),PhysicsQuaternion.Identity,S),new(1,sphere,new(S/2,0,0),PhysicsQuaternion.Identity,S)]);
        var compoundBody=ShapeBody(1,compound,new(0,5*S/32,0),velocity:new(0,-16*S,0));
        var candidates=RigidShapeSweep.AgainstPlaneCandidates(compoundBody,floor,ShapeSweepH);
        Check("shape-sweep-compound-all-children",candidates.Length==2&&candidates[0].ChildA==1&&candidates[1].ChildA==2&&candidates[0].FractionRaw==candidates[1].FractionRaw);
        Check("shape-sweep-compound-stable-min",RigidShapeSweep.AgainstPlane(compoundBody,floor,ShapeSweepH)==candidates[0]);
        Payload.Add("shape-sweep\tcompound-candidates\t"+string.Join(';',candidates.Select(h=>ShapeSweepText(h))));
        var hidden=RigidGeometry.Compound([new(1,sphere,new(S/4+1000,0,0),PhysicsQuaternion.Identity,5*S/4),new(2,sphere,new(-5*S/16-1250,0,0),PhysicsQuaternion.Identity,S)]);
        var hiddenBody=ShapeBody(1,hidden,velocity:new(32*S,0,0));var hiddenTarget=ShapeBody(2,sphere,isStatic:true);
        var visible=RigidShapeSweep.BetweenCandidates(hiddenBody,hiddenTarget,ShapeSweepH);
        Check("shape-sweep-separating-child-cannot-hide-future",visible.Any(h=>h.ChildA==2&&h.FractionRaw>0));
        var duplicated=RigidGeometry.Compound(Enumerable.Range(1,8).Select(i=>new RigidShapeChild((uint)i,sphere,default,PhysicsQuaternion.Identity,S)));
        var many=RigidShapeSweep.BetweenCandidates(ShapeBody(1,duplicated),ShapeBody(2,duplicated),0);
        Check("shape-sweep-all64-leaf-pairs",many.Length==64&&many.Select(h=>(h.ChildA,h.ChildB)).Distinct().Count()==64);

        foreach(long gap in new[]{100L,3072L})
        {
            var near=ShapeBody(1,sphere,new(0,S/8+gap,0));var hit=ShapeSweepRequired("shape-plane-certified-inner-band-"+gap,RigidShapeSweep.AgainstPlane(near,floor,0));
            Check("shape-plane-band-start-"+gap,hit.FractionRaw==0&&!hit.StartedOverlap);
        }
        Check("shape-plane-outside-band-miss",RigidShapeSweep.AgainstPlane(ShapeBody(1,sphere,new(0,S/8+4097,0)),floor,0) is null);
        var degenerate=ShapeBody(1,RigidGeometry.Capsule(S/8,0));var degenerateTarget=ShapeBody(2,sphere,new(S/4+1000,0,0));
        var degenerateHit=ShapeSweepRequired("shape-capsule-zero-segment-band",RigidShapeSweep.Between(degenerate,degenerateTarget,0));
        Check("shape-zero-segment-shared-witness",Near(degenerateHit.Point,new(S/8+500,0,0),4096)&&degenerateHit.Normal==PhysicsVector3.UnitX);
        // Exact sphere gap is positive (~0.272raw); rounded support points
        // coincide. Either finite-feature or hull classification remains a
        // proximity candidate and cannot be reported as certified physical TOI.
        var large=RigidGeometry.Sphere(4*S);var roundHit=ShapeSweepRequired("shape-rounded-support-counterexample",RigidShapeSweep.Between(ShapeBody(1,large),ShapeBody(2,large,new(24_296_004_000,24_296_004_000,0)),0));
        Check("shape-rounded-support-not-physical-overlap",2*(BigInteger)24_296_004_000*24_296_004_000>(BigInteger)(8*S)*(8*S)&&roundHit.ProximityBand);
        ShapeSweepRejected("shape-sweep-negative-duration","SHAPE_SWEEP_DURATION",()=>RigidShapeSweep.Between(a,bSphere,-1));
        ShapeSweepRejected("shape-sweep-too-long-duration","SHAPE_SWEEP_DURATION",()=>RigidShapeSweep.AgainstPlane(a,floor,ShapeSweepH+1));
        ShapeSweepRejected("shape-sweep-duplicate-id","SHAPE_SWEEP_ID",()=>RigidShapeSweep.Between(a,a,ShapeSweepH));
        ShapeSweepRejected("shape-sweep-invalid-fraction","SHAPE_SWEEP_FRACTION",()=>RigidShapeSweep.PoseAt(a,ShapeSweepH,S+1));
        var badNorm=a with{State=a.State with{Orientation=new(0,0,0,S+5)}};
        ShapeSweepRejected("shape-sweep-strict-unit-profile","SHAPE_SWEEP_UNIT_INPUT",()=>RigidShapeSweep.Between(badNorm,bSphere,ShapeSweepH));

        ShapeCcdWorldFixtures(floor,caps,boxGeometry);
    }
    private static void ShapeCcdWorldFixtures(RigidPlane floor,RigidGeometry caps,RigidGeometry boxGeometry)
    {
        var shooter=ShapeBody(1,caps,new(-5*S/16,0,0),velocity:new(32*S,0,0));var target=ShapeBody(2,RigidGeometry.Box(new(S/8,S/2,S/2)),isStatic:true);
        var world=new RigidDynamicsWorld([shooter,target],settings:new(default,S,0,true),continuousBodies:[1]);var replay=RigidDynamicsWorld.Load(world.Save());
        var result=world.Step();var repeated=replay.Step();
        Check("shape-ccd-world-linear-impact",result.ContinuousImpactCount>0&&result.Events.Any(e=>e.Continuous&&e.ProximityBand)&&world.Bodies[0].State.Velocity.XRaw<0);
        Check("shape-ccd-flat-side-centred-witness",result.Events.Where(e=>e.Continuous).All(e=>Math.Abs(e.Contact.Point.YRaw)<=4096)&&world.Bodies[0].State.AngularMomentum==default);
        Check("shape-ccd-world-all-state-replay",world.Save().AsSpan().SequenceEqual(replay.Save())&&result.Events.SequenceEqual(repeated.Events));
        Payload.Add("shape-sweep-world\tlinear\t"+Convert.ToHexString(world.Save())+"\t"+string.Join(';',result.Events.Select(e=>ShapeContacts([e.Contact])+":"+e.NormalImpulseRaw+":"+e.ProximityBand)));
        // A slightly tilted capsule has a small off-centre lever. Restitution1
        // gives enough COM separation to certify the post-impact spinning path.
        var tilted=ShapeBody(1,RigidGeometry.Capsule(S/8,R("0.325")),q:FixtureQuaternion(0,0,.025,1),velocity:new(0,-8*S,0));
        long support=checked((long)HPRound(-ShapeSweepFloorGapOracle(tilted,ShapeSweepH,0,default)*S,HP));
        tilted=tilted with{State=tilted.State with{Position=new(0,support+S/64,0)}};
        var spinWorld=new RigidDynamicsWorld([tilted],[floor],new(default,S,0,true),continuousBodies:[1]);var spinReplay=RigidDynamicsWorld.Load(spinWorld.Save());
        var spin=spinWorld.Step();var repeatedSpin=spinReplay.Step();
        Check("shape-ccd-world-angular-impulse-success",spin.ContinuousImpactCount>0&&spinWorld.Bodies[0].State.AngularMomentum!=default&&spinWorld.Bodies[0].State.Velocity.YRaw>0);
        Check("shape-ccd-world-angular-all-state",spinWorld.Save().AsSpan().SequenceEqual(spinReplay.Save())&&spin.Events.SequenceEqual(repeatedSpin.Events));
        Payload.Add("shape-sweep-world\tangular\t"+Convert.ToHexString(spinWorld.Save())+"\t"+string.Join(';',spin.Events.Select(e=>ShapeContacts([e.Contact])+":"+e.NormalImpulseRaw+":"+e.ProximityBand)));
        var weak=ShapeBody(1,boxGeometry,q:FixtureQuaternion(0,0,.1,1),momentum:new(0,0,-2*S/3));
        long extent=checked((long)HPRound(-ShapeSweepFloorGapOracle(weak,ShapeSweepH,0,default)*S,HP));weak=weak with{State=weak.State with{Position=new(0,extent,0)}};
        var rejected=new RigidDynamicsWorld([weak],[floor],new(default,S,0,true),continuousBodies:[1]);var before=rejected.Save();
        ShapeSweepRejected("shape-ccd-world-rejection","SHAPE_SWEEP_INITIAL_ROTATION_PROXIMITY",()=>rejected.Step());
        Check("shape-ccd-world-reject-retains-all",before.AsSpan().SequenceEqual(rejected.Save()));
    }
}
