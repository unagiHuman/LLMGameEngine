using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Physics;

internal static partial class Program
{
    private static string ShapeContacts(IEnumerable<RigidContact> contacts) => string.Join(';',contacts.Select(c => c.ChildA+","+c.ChildB+":"+C(c)));
    private static void ShapeRejected(string name, Action action)
    {
        bool rejected=false; try { action(); } catch(RigidBodyException) { rejected=true; } Check(name,rejected);
    }
    private static ContactBody ShapeBody(uint id, RigidGeometry geometry, PhysicsVector3 position=default, long mass=2*S,
        PhysicsQuaternion? q=null, PhysicsVector3 velocity=default, PhysicsVector3 momentum=default, bool isStatic=false)
        => RigidShapeMassProperties.CreateBody(id,mass,geometry,position,velocity,q,momentum,isStatic);
    private static PhysicsMatrix3 ShapeMatrix(long[] e) => new(e[0],e[1],e[2],e[3],e[4],e[5],e[6],e[7],e[8]);
    private static void MatrixNear(string name, PhysicsMatrix3 actual, PhysicsMatrix3 expected, long budget)
    {
        var a=Elements(actual);var b=Elements(expected);
        Payload.Add("shape-inertia\t"+name+"\t"+M(actual));
        for(int i=0;i<9;i++) Check(name+"-"+i,BigInteger.Abs((BigInteger)a[i]-b[i])<=budget);
    }
    private static void ShapeMassSuite()
    {
        var capsule=RigidGeometry.Capsule(S,S);var cb=ShapeBody(1,capsule,mass:5*S);
        MatrixNear("capsule-r1-h1-m5",RigidShapeMassProperties.BodyInertia(cb),PhysicsMatrix3.Diagonal(QuantizeRational((BigInteger)121*S,20),QuantizeRational((BigInteger)23*S,10),QuantizeRational((BigInteger)121*S,20)),2048);
        foreach(long radius in new[]{S/8,S/2,S,4*S}) foreach(long half in new[]{0L,S/4,S,4*S})
        {
            var g=RigidGeometry.Capsule(radius,half);
            // Independent partition integration: cylinder plus shifted hemisphere pair.
            BigInteger r=radius,h=half,volumeCylinder=6*h,volumeCaps=4*r,total=volumeCylinder+volumeCaps;
            long iy=QuantizeRational(30*h*r*r+16*r*r*r,10*total*S);
            long ix=QuantizeRational(6*h*(15*r*r+20*h*h)+4*r*(24*r*r+45*r*h+60*h*h),60*total*S);
            MatrixNear("capsule-integral-"+radius+"-"+half,g.UnitInertia,PhysicsMatrix3.Diagonal(ix,iy,ix),2048);
            MatrixNear("capsule-inverse-"+radius+"-"+half,MatrixProductOracle(g.UnitInertia,g.UnitInverseInertia),PhysicsMatrix3.Identity,4096);
            if(half==0) MatrixNear("capsule-zero-sphere-"+radius,g.UnitInertia,RigidGeometry.Sphere(radius).UnitInertia,0);
        }
        var sphere=RigidGeometry.Sphere(S);
        var input=new[]{new RigidShapeChild(7,sphere,new(S,S,0),PhysicsQuaternion.Identity,S),new RigidShapeChild(uint.MaxValue,sphere,new(-S,-S,0),PhysicsQuaternion.Identity,S)};
        var compound=RigidGeometry.Compound(input);var body=ShapeBody(1,compound);
        var central=new PhysicsMatrix3(QuantizeRational(14*(BigInteger)S,5),-2*S,0,-2*S,QuantizeRational(14*(BigInteger)S,5),0,0,0,QuantizeRational(24*(BigInteger)S,5));
        MatrixNear("compound-parallel-axis-negative-offdiagonal",RigidShapeMassProperties.BodyInertia(body),central,2048);
        MatrixNear("compound-full-inverse",MatrixProductOracle(RigidShapeMassProperties.BodyInertia(body),RigidShapeMassProperties.BodyInverseInertia(body)),PhysicsMatrix3.Identity,4096);
        var unequal=RigidGeometry.Compound([new(1,sphere,new(2*S,0,0),PhysicsQuaternion.Identity,S),new(2,sphere,new(-S,0,0),PhysicsQuaternion.Identity,2*S)]);
        MatrixNear("compound-unequal-weights",RigidShapeMassProperties.BodyInertia(ShapeBody(1,unequal,mass:3*S)),PhysicsMatrix3.Diagonal(QuantizeRational(6*(BigInteger)S,5),QuantizeRational(36*(BigInteger)S,5),QuantizeRational(36*(BigInteger)S,5)),2048);
        var large=RigidGeometry.Compound([new(1,RigidGeometry.Sphere(4*S),new(8*S,8*S,0),PhysicsQuaternion.Identity,S),new(2,RigidGeometry.Sphere(4*S),new(-8*S,-8*S,0),PhysicsQuaternion.Identity,S)]);
        foreach(long mass in new[]{S,R("1.1"),R("15.9"),16*S})
        {
            var b=ShapeBody(1,large,mass:mass);
            MatrixNear("compound-mass-inverse-rne-"+mass,MatrixProductOracle(RigidShapeMassProperties.BodyInertia(b),RigidShapeMassProperties.BodyInverseInertia(b)),PhysicsMatrix3.Identity,4096);
        }
        input[0]=input[0] with { Id=99 }; var copy=compound.Children;copy[0]=copy[0] with { WeightRaw=8*S };
        Check("compound-author-array-owned",compound.Children[0].Id==7&&compound.Children[0].WeightRaw==S);
        Check("compound-value-equality",compound.Equals(RigidGeometry.Compound(compound.Children.Reverse())));
        // Analytic inverse of the golden 2x2 block: [[35/48,25/48],[25/48,35/48]].
        var omegaBody=body with { State=body.State with { AngularMomentum=new(S,S/2,S/4) } };
        var expected=new PhysicsVector3(QuantizeRational(95*(BigInteger)S,96),QuantizeRational(85*(BigInteger)S,96),QuantizeRational(5*(BigInteger)S,96));
        var omega=RigidContactSolver.AngularVelocity(omegaBody);Payload.Add("shape-omega\tcompound-full\t"+V(omega));
        Check("compound-offdiagonal-omega",LengthOracle(omega-expected)<=8192);
        var orientation=FixtureQuaternion(.2,.3,.1,.9);var oriented=omegaBody with {State=omegaBody.State with {Orientation=orientation}};
        var rotation=MatrixOracle(orientation);var inv=RigidShapeMassProperties.BodyInverseInertia(body);
        var omegaReference=MatrixVectorOracle(rotation,MatrixVectorOracle(inv,MatrixVectorOracle(rotation.Transpose(),oriented.State.AngularMomentum)));
        Check("compound-world-rotation-omega",LengthOracle(RigidContactSolver.AngularVelocity(oriented)-omegaReference)<=8192);
        // One rotated anisotropic child changes the off-diagonal, not just diagonal entries.
        var box=RigidGeometry.Box(new(S/2,S,S/4));var rotated=RigidGeometry.Compound([new(1,box,default,orientation,S)]);
        MatrixNear("compound-child-rotated-tensor",rotated.UnitInertia,MatrixProductOracle(MatrixProductOracle(rotation,box.UnitInertia),rotation.Transpose()),2048);
        var wall=ShapeBody(2,RigidGeometry.Sphere(S),new(5*S,0,0),isStatic:true);
        var moving=body with {State=body.State with {Velocity=new(S,0,0)}};
        var contact=new RigidContact(1,2,1,new(0,S,0),PhysicsVector3.UnitX,0,7,0);
        var impact=RigidContactSolver.ResolveImpact(moving,wall,contact,0);
        // k=1/2 + Iinv_zz = 1/2 +5/24=17/24; J=24/17.
        long j=QuantizeRational(24*(BigInteger)S,17);
        Check("compound-analytic-angular-impulse",Math.Abs(impact.ImpulseRaw-j)<=8192&&Math.Abs(impact.BodyA.State.AngularMomentum.ZRaw-j)<=8192);
        Check("compound-geometry-retained-on-impulse",ReferenceEquals(body.Geometry,impact.BodyA.Geometry));
        ShapeRejected("shape-unit-tensor-nonpositive",()=>RigidShapeMassProperties.Inverse(PhysicsMatrix3.Zero));
        ShapeRejected("shape-capsule-radius-reject",()=>RigidGeometry.Capsule(S/8-1,S));
        ShapeRejected("shape-capsule-negative-segment",()=>RigidGeometry.Capsule(S,-1));
        ShapeRejected("shape-compound-com-reject",()=>RigidGeometry.Compound([new(1,sphere,new(S,0,0),PhysicsQuaternion.Identity,S)]));
        ShapeRejected("shape-compound-id-reject",()=>RigidGeometry.Compound([new(0,sphere,default,PhysicsQuaternion.Identity,S)]));
        ShapeRejected("shape-compound-duplicate-id",()=>RigidGeometry.Compound([new(1,sphere,default,PhysicsQuaternion.Identity,S),new(1,sphere,default,PhysicsQuaternion.Identity,S)]));
        ShapeRejected("shape-compound-weight-reject",()=>RigidGeometry.Compound([new(1,sphere,default,PhysicsQuaternion.Identity,0)]));
        ShapeRejected("shape-compound-nesting-reject",()=>RigidGeometry.Compound([new(1,compound,default,PhysicsQuaternion.Identity,S)]));
        ShapeRejected("shape-compound-count-reject",()=>RigidGeometry.Compound(Enumerable.Range(1,9).Select(i=>new RigidShapeChild((uint)i,sphere,default,PhysicsQuaternion.Identity,S))));
        ShapeRejected("shape-mismatched-definition",()=>new RigidDynamicsWorld([body with { State=body.State with {Definition=body.State.Definition with {Shape=RigidShape.Box}} }]));
        ShapeRejected("shape-v0-step-explicit-reject",()=>new RigidContactWorld([cb]).Step());
        ShapeRejected("shape-v0-save-explicit-reject",()=>new RigidContactWorld([cb]).Save());
        ShapeRejected("shape-ccd-static-body-explicit-reject",()=>new RigidDynamicsWorld([cb,ShapeBody(2,capsule,new(0,4*S,0)) with{IsStatic=true}],joints:[new(1,JointKind.BallSocket,1,2,new(0,2*S,0),new(0,-2*S,0),default,default,default,default)],continuousBodies:[2]));
        // Disabled root pairs must be removed before expanding 8x8 child pairs/counting.
        var duplicate=RigidGeometry.Compound(Enumerable.Range(1,8).Select(i=>new RigidShapeChild((uint)i,RigidGeometry.Box(new(S/8,S/8,S/8)),default,PhysicsQuaternion.Identity,S)));
        var chainBodies=Enumerable.Range(0,64).Select(i=>ShapeBody((uint)i+1,duplicate,new(i*S/4,0,0))).ToArray();
        var chainJoints=Enumerable.Range(0,63).Select(i=>new JointDefinition((uint)i+1,JointKind.BallSocket,(uint)i+1,(uint)i+2,new(S/8,0,0),new(-S/8,0,0),default,default,default,default)).ToArray();
        var chain=new RigidDynamicsWorld(chainBodies,joints:chainJoints);
        Check("compound-connected-filter-before-contact-cap",chain.Contacts.Length==0);_=chain.Step();Check("compound-connected-chain-step",chain.Tick==1);
        var crowded=new RigidDynamicsWorld(chainBodies);var crowdedBefore=crowded.Save();ShapeRejected("compound-active-contact-cap",()=>crowded.Step());Check("compound-contact-cap-keeps-all-state",crowdedBefore.AsSpan().SequenceEqual(crowded.Save()));
        var warmBody=RigidGeometry.Sphere(S/8);
        var warmJoint=new JointDefinition(1,JointKind.BallSocket,1,2,new(0,-S/8,0),new(0,S/8,0),default,default,default,default);
        var warmWorld=new RigidDynamicsWorld([ShapeBody(1,warmBody,new(0,S/4,0),S,isStatic:true),ShapeBody(2,warmBody,mass:S)],settings:new(default,0,0,true),joints:[warmJoint]);
        var warmSnapshot=warmWorld.Save();
        BinaryPrimitives.WriteInt64LittleEndian(warmSnapshot.AsSpan(109+2*178+194+4),S);
        SHA256.HashData(warmSnapshot.AsSpan(0,warmSnapshot.Length-32)).CopyTo(warmSnapshot.AsSpan(warmSnapshot.Length-32));
        var warmCandidate=RigidDynamicsWorld.Load(warmSnapshot);var warmReplay=RigidDynamicsWorld.Load(warmSnapshot);var warmResult=warmCandidate.Step();var warmAgain=warmReplay.Step();
        Check("shape-unsafe-joint-warm-cold-fallback",warmResult.DiscardedJointWarmStartCount==1&&warmCandidate.Bodies.All(b=>b.State.Velocity==default&&b.State.AngularMomentum==default));
        Check("shape-unsafe-warm-complete-replay",warmCandidate.Save().AsSpan().SequenceEqual(warmReplay.Save())&&warmResult.DiscardedJointWarmStartCount==warmAgain.DiscardedJointWarmStartCount);
        Check("shape-unsafe-warm-canonical-load",warmCandidate.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(warmCandidate.Save()).Save()));
        var hinge=warmJoint with {Kind=JointKind.Hinge,LocalAxisA=PhysicsVector3.UnitY,LocalAxisB=PhysicsVector3.UnitY,LocalReferenceA=PhysicsVector3.UnitX,LocalReferenceB=PhysicsVector3.UnitX};
        var ha=warmWorld.Bodies[0];var hb=warmWorld.Bodies[1] with {State=warmWorld.Bodies[1].State with {Velocity=new(32*S,0,0)}};var hs=new JointState(1,default,default,0,0);
        RigidJointSolver.SolveVelocity(hinge,ref ha,ref hb,ref hs,S/256);
        Check("shape-hinge-atomic-rows-analytic",Math.Abs(hb.State.Velocity.XRaw-QuantizeRational(160*(BigInteger)S,7))<=8192&&LengthOracle(RigidContactSolver.AngularVelocity(hb))<=8192);
        Check("shape-hinge-atomic-accumulators",Math.Abs(hs.LinearImpulse.XRaw-QuantizeRational(-64*(BigInteger)S,7))<=8192&&Math.Abs(hs.AlignmentImpulse.ZRaw-QuantizeRational(-8*(BigInteger)S,7))<=8192);
        var ba=warmWorld.Bodies[0];var bb=warmWorld.Bodies[1] with {State=warmWorld.Bodies[1].State with {Velocity=new(32*S,0,0)}};var bs=new JointState(1,default,default,0,0);
        // J11b: both the standalone ball solve and a whole world sweep limit
        // solver momentum, while the original authored 32 m/s input is legal.
        var limitedWorld = new RigidDynamicsWorld([ba,bb],joints:[warmJoint]);
        var replay = RigidDynamicsWorld.Load(limitedWorld.Save());
        var fixedEndpoint = ba;
        RigidJointSolver.SolveVelocity(warmJoint,ref ba,ref bb,ref bs,S/256);
        var limitedSpeed = RigidContactSolver.AngularVelocity(bb).LengthRaw();
        Check("shape-ball-final-omega-limited", limitedSpeed <= 16*S && limitedSpeed >= 16*S-256);
        Check("shape-ball-ref-complete", ba == fixedEndpoint && bs.LinearImpulse != default && bb.State.AngularMomentum != default);
        limitedWorld.Step(); replay.Step();
        var clamps = limitedWorld.LastStatistics;
        Check("shape-world-final-omega-limited", limitedWorld.Tick == 1 && clamps.AngularClampedBodyCount == 1 &&
            clamps.AngularClampCount > 0 && clamps.MaximumPreClampAngularSpeedRaw > 16*S &&
            limitedWorld.Bodies.All(b => RigidContactSolver.AngularVelocity(b).LengthRaw() <= 16*S));
        Check("shape-world-final-omega-replayed", limitedWorld.Save().AsSpan().SequenceEqual(replay.Save()) &&
            clamps == replay.LastStatistics && RigidDynamicsWorld.Load(replay.Save()).LastStatistics == default);
        var contactWorld=new RigidDynamicsWorld([ShapeBody(1,RigidGeometry.Sphere(S/2),new(-S/2,0,0),S),ShapeBody(2,warmBody,new(S/8,0,0),S)],settings:new(default,0,S,true));
        var emptyContact=contactWorld.Save();var contactSnapshot=new byte[emptyContact.Length+128];emptyContact.AsSpan(0,emptyContact.Length-32).CopyTo(contactSnapshot);
        BinaryPrimitives.WriteUInt32LittleEndian(contactSnapshot.AsSpan(105),1);int cOffset=emptyContact.Length-32;
        using(var cStream=new MemoryStream(contactSnapshot,true))using(var cWriter=new BinaryWriter(cStream)){cStream.Position=cOffset;cWriter.Write(1u);cWriter.Write(2u);cWriter.Write(1UL<<56);
            foreach(long raw in new[]{S/2,0L,0L,-S/8,0L,0L,S,0L,0L,S,0L,S,0L})cWriter.Write(raw);cWriter.Write(0u);cWriter.Write(0u);}
        SHA256.HashData(contactSnapshot.AsSpan(0,contactSnapshot.Length-32)).CopyTo(contactSnapshot.AsSpan(contactSnapshot.Length-32));
        var contactCandidate=RigidDynamicsWorld.Load(contactSnapshot);var contactResult=contactCandidate.Step();
        Check("shape-unsafe-contact-warm-cold-fallback",contactResult.DiscardedContactWarmStartCount==1&&contactCandidate.Bodies.All(b=>b.State.Velocity==default&&b.State.AngularMomentum==default));
        Check("shape-contact-warm-pair-atomic",contactCandidate.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(contactCandidate.Save()).Save()));
        var horizontal=FixtureQuaternion(0,0,Math.Sin(Math.PI/4),Math.Cos(Math.PI/4));
        var blockWorld=new RigidDynamicsWorld([ShapeBody(1,RigidGeometry.Capsule(S/4,S/2),new(0,S/4-S/128,0),S,horizontal)],[new(100,PhysicsVector3.UnitY,0)]);
        _=blockWorld.Step();var blockBody=blockWorld.Bodies[0];
        var blockQ=blockBody.State.Orientation;
        Check("shape-block2-horizontal-floor-analytic",Math.Abs(blockBody.State.Position.YRaw-S/4)<=128&&Math.Abs(blockQ.XRaw-horizontal.XRaw)<=128&&Math.Abs(blockQ.YRaw-horizontal.YRaw)<=128&&Math.Abs(blockQ.ZRaw-horizontal.ZRaw)<=128&&Math.Abs(blockQ.WRaw-horizontal.WRaw)<=128&&blockBody.State.AngularMomentum==default&&blockBody.State.Velocity==default);
        Check("shape-block2-floor-witnesses",blockWorld.Contacts.Length==2&&blockWorld.Contacts.All(c=>c.PenetrationRaw<=128));
        var thinWorld=new RigidDynamicsWorld([ShapeBody(1,RigidGeometry.Capsule(S/2,1),new(0,S/2-S/128,0),S,horizontal)],[new(100,PhysicsVector3.UnitY,0)]);
        _=thinWorld.Step();var thinBody=thinWorld.Bodies[0];
        Check("shape-block2-singular-single-witness",Math.Abs(thinBody.State.Position.YRaw-S/2)<=128&&FloorGapOracle(thinBody)>=-128&&thinBody.State.Velocity==default&&thinBody.State.AngularMomentum==default);
        Check("shape-block2-singular-canonical-load",thinWorld.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(thinWorld.Save()).Save()));
        var projectionJoint=new JointDefinition(1,JointKind.BallSocket,1,2,new(0,-S/2,0),new(0,S/2,0),default,default,default,default);
        var projectionWorld=new RigidDynamicsWorld([ShapeBody(1,RigidGeometry.Sphere(S),new(0,2*S,0),S),ShapeBody(2,RigidGeometry.Sphere(S),new(0,S-S/128,0),S)],
            [new(100,PhysicsVector3.UnitY,0)],joints:[projectionJoint]);
        _=projectionWorld.Step();var projected=projectionWorld.Bodies;
        Check("shape-joint-nullspace-floor-analytic",Math.Abs(projected[0].State.Position.YRaw-2*S)<=128&&Math.Abs(projected[1].State.Position.YRaw-S)<=128&&projectionWorld.JointDiagnostics[0].AnchorErrorRaw<=128);
        Check("shape-joint-nullspace-preserves-v-L",projected.All(b=>b.State.Velocity==default&&b.State.AngularMomentum==default));
        var rankWorld=new RigidDynamicsWorld([ShapeBody(1,RigidGeometry.Sphere(S),new(0,2*S,0),S),ShapeBody(2,RigidGeometry.Sphere(S),new(0,S-S/128,0),S)],
            [new(100,PhysicsVector3.UnitY,0)],joints:[projectionJoint,projectionJoint with{Id=2}]);
        _=rankWorld.Step();
        Check("shape-joint-rank-fallback-budgets",rankWorld.Contacts.All(c=>c.PenetrationRaw<=S/2048)&&rankWorld.JointDiagnostics.All(j=>j.AnchorErrorRaw<=S/1024));
        Check("shape-joint-rank-fallback-load",rankWorld.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(rankWorld.Save()).Save()));
    }
    private static RigidDynamicsWorld Ragdoll(bool reverse=false, long height=2*S)
    {
        var childQ=FixtureQuaternion(0,0,Math.Sin(.12),Math.Cos(.12));
        var torso=RigidGeometry.Compound([new(7,RigidGeometry.Box(new(R("0.3"),S/4,S/5)),new(S/20,S/4,0),childQ,S),new(uint.MaxValue,RigidGeometry.Box(new(R("0.3"),S/4,S/5)),new(-S/20,-S/4,0),childQ,S)]);
        var limb=RigidGeometry.Capsule(S/8,R("0.325"));var armQ=FixtureQuaternion(0,0,Math.Sin(Math.PI/4),Math.Cos(Math.PI/4));
        var rootQ=FixtureQuaternion(0,0,Math.Sin(.4),Math.Cos(.4));var origin=new PhysicsVector3(0,height,0);
        PhysicsVector3 Pose(long x,long y)=>origin+MatrixVectorOracle(MatrixOracle(rootQ),new(x,y,0));
        var bodies=new[]{ShapeBody(1,torso,origin,4*S,rootQ,velocity:new(S/4,0,0)),ShapeBody(2,RigidGeometry.Sphere(S/5),Pose(0,R("0.8")),S,rootQ),
            ShapeBody(3,limb,Pose(-R("0.75"),S/4),S,(rootQ*armQ).Canonicalize()),ShapeBody(4,limb,Pose(R("0.75"),S/4),S,(rootQ*armQ).Canonicalize()),
            ShapeBody(5,limb,Pose(-R("0.18"),-R("0.95")),S,rootQ),ShapeBody(6,limb,Pose(R("0.18"),-R("0.95")),S,rootQ)};
        JointDefinition Ball(uint id,uint b,PhysicsVector3 aAnchor,PhysicsVector3 bAnchor)=>new(id,JointKind.BallSocket,1,b,aAnchor,bAnchor,default,default,default,default);
        JointDefinition Hip(uint id,uint b,long x)=>new(id,JointKind.Hinge,1,b,new(x,-S/2,0),new(0,R("0.45"),0),PhysicsVector3.UnitZ,PhysicsVector3.UnitZ,PhysicsVector3.UnitX,PhysicsVector3.UnitX,-S/2,S/2,LimitEnabled:true);
        var joints=new[]{Ball(1,2,new(0,R("0.55"),0),new(0,-S/4,0)),Ball(2,3,new(-R("0.3"),S/4,0),new(0,-R("0.45"),0)),Ball(3,4,new(R("0.3"),S/4,0),new(0,R("0.45"),0)),Hip(4,5,-R("0.18")),Hip(5,6,R("0.18"))};
        return new(reverse?bodies.Reverse():bodies,[new(100,PhysicsVector3.UnitY,0)],new(new(0,-8*S,0),0,S/2,true),reverse?joints.Reverse():joints);
    }
    private static void RecordShape(string label,RigidDynamicsWorld w,DynamicsStepResult step)
    {
        var bytes=w.Save();
        Payload.Add("shape-world\t"+label+"\t"+w.Tick+"\t"+Convert.ToHexStringLower(SHA256.HashData(bytes))+"\t"+Convert.ToBase64String(bytes)+"\t"+step.WarmContactCount+":"+step.DiscardedJointWarmStartCount+":"+step.DiscardedContactWarmStartCount+"\t"+string.Join(';',step.Events.Select(e=>e.Substep+":"+ShapeContacts([e.Contact])+":"+e.NormalImpulseRaw+":"+V(e.TangentImpulse)))+"\t"+string.Join(';',w.JointStates.Select(j=>j.JointId+":"+V(j.LinearImpulse)+":"+V(j.AlignmentImpulse)+":"+j.LimitImpulseRaw+":"+j.MotorImpulseRaw)));
    }
    private static DynamicsStepResult ShapeResumeInput(RigidDynamicsWorld world)
    {
        // Deterministic external input depends only on restored authoritative Tick.
        int sign=world.Tick%16<8?1:-1;var step=world.Step([new(1,new(sign*S/64,0,0),default)]);RecordShape("shape-resume",world,step);return step;
    }
    private static long FloorGapOracle(ContactBody body)
    {
        long Primitive(RigidGeometry g,PhysicsVector3 p,PhysicsQuaternion q)
        {
            var matrix=Elements(MatrixOracle(q));var d=g.Dimensions;
            long radius=g.ShapeKind switch
            {
                RigidGeometryKind.Sphere=>d.XRaw,
                RigidGeometryKind.Capsule=>checked(d.XRaw+Quantize(BigInteger.Abs(matrix[4])*d.YRaw)),
                _=>Quantize(BigInteger.Abs(matrix[3])*d.XRaw+BigInteger.Abs(matrix[4])*d.YRaw+BigInteger.Abs(matrix[5])*d.ZRaw)
            };
            return checked(p.YRaw-radius);
        }
        var geometry=body.Geometry!;var state=body.State;
        if(geometry.ShapeKind!=RigidGeometryKind.Compound)return Primitive(geometry,state.Position,state.Orientation);
        return geometry.Children.Min(c=>Primitive(c.Geometry,state.Position+MatrixVectorOracle(MatrixOracle(state.Orientation),c.LocalPosition),SignedCanonical(NormalizeOracle(HamiltonOracle(state.Orientation,c.LocalOrientation)))));
    }
    private static void ShapeDynamicsSuite(string output)
    {
        ShapeMassSuite(); CapsuleCollisionSuite();
        // Rotated inside OBB golden uses independent polynomial rotation, not distance-kernel code.
        var insideQ=FixtureQuaternion(0,0,.6,.8);var insideCap=ShapeBody(1,RigidGeometry.Capsule(S/4,S/2),q:insideQ);var insideBox=ShapeBody(2,RigidGeometry.Box(new(S,2*S,S)),q:insideQ);
        var inside=RigidShapeCollision.Between(insideCap,insideBox);var insideR=MatrixOracle(insideQ);
        Check("capsule-rotated-inside-face-golden",inside.Length==2&&inside.All(c=>Near(c.Normal,MatrixVectorOracle(insideR,PhysicsVector3.UnitX),4096)&&Math.Abs(c.PenetrationRaw-5*S/4)<=4096));
        var expectedInside=new[]{MatrixVectorOracle(insideR,new(-3*S/8,-S/2,0)),MatrixVectorOracle(insideR,new(-3*S/8,S/2,0))};
        Check("capsule-rotated-inside-witness-golden",expectedInside.All(p=>inside.Any(c=>Near(c.Point,p,4096))));Payload.Add("capsule-geometry\trotated-inside-golden\t"+ShapeContacts(inside));
        long maxDepth=0,maxAnchor=0,maxAxis=0,warmCount=0,minFloorGap=long.MaxValue;int contactEvents=0,childEvents=0,selfEvents=0;
        var doll=Ragdoll();var reversed=Ragdoll(true);
        Check("ragdoll-authoring-order",doll.Save().AsSpan().SequenceEqual(reversed.Save()));
        byte[]? checkpoint=null;
        for(int tick=0;tick<512;tick++)
        {
            var result=doll.Step();if(tick<16){_=reversed.Step();Check("ragdoll-order-step-"+tick,doll.Save().AsSpan().SequenceEqual(reversed.Save()));}
            RecordShape("ragdoll",doll,result);warmCount+=result.WarmContactCount;contactEvents+=result.Events.Length;childEvents+=result.Events.Count(e=>e.Contact.ChildA!=0||e.Contact.ChildB!=0);selfEvents+=result.Events.Count(e=>e.Contact.BodyA<=6&&e.Contact.BodyB<=6);
            Check("ragdoll-all-geometry-retained-"+tick,doll.Bodies.All(b=>b.Geometry is not null));
            Check("ragdoll-contact-budget-"+tick,doll.Contacts.All(c=>c.PenetrationRaw<=S/2048));
            foreach(var b in doll.Bodies){long gap=FloorGapOracle(b);minFloorGap=Math.Min(minFloorGap,gap);Check("ragdoll-independent-plane-budget-"+tick+"-"+b.State.Definition.Id,gap>=-S/2048);}
            foreach(var c in doll.Contacts) maxDepth=Math.Max(maxDepth,c.PenetrationRaw);
            foreach(var j in doll.JointDiagnostics){maxAnchor=Math.Max(maxAnchor,j.AnchorErrorRaw);maxAxis=Math.Max(maxAxis,j.AxisErrorRaw);Check("ragdoll-joint-budget-"+tick+"-"+j.JointId,j.AnchorErrorRaw<=S/1024&&j.AxisErrorRaw<=S/1024);}
            var save=doll.Save();Check("ragdoll-full-self-load-"+tick,save.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(save).Save()));
            if(checkpoint is null&&tick>=96&&doll.ContactCache.Any(p=>p.NormalImpulseRaw>0&&(p.ChildA!=0||p.ChildB!=0))&&doll.JointStates.Any(j=>j.LinearImpulse!=default))checkpoint=save;
        }
        Check("ragdoll-fell-and-contacted",contactEvents>0&&childEvents>0&&doll.Bodies[0].State.Position.YRaw<2*S);
        Check("ragdoll-warm-active",warmCount>0);Check("ragdoll-nonzero-cache-checkpoint",checkpoint is not null);Check("ragdoll-nonneighbor-self-collision",selfEvents>0);
        Payload.Add("shape-metrics\tragdoll\tdepth="+maxDepth+"\tanchor="+maxAnchor+"\taxis="+maxAxis+"\tfloorGap="+minFloorGap+"\twarm="+warmCount+"\tevents="+contactEvents+"\tchildEvents="+childEvents+"\tselfEvents="+selfEvents);
        File.WriteAllBytes(Path.Combine(output,"shapes-resume-snapshot.bin"),checkpoint!);
        var resume=RigidDynamicsWorld.Load(checkpoint!);var replay=RigidDynamicsWorld.Load(checkpoint!);int start=Payload.Count;
        for(int i=0;i<128;i++){var expected=ShapeResumeInput(resume);var result=replay.Step([new(1,new((replay.Tick%16<8?1:-1)*S/64,0,0),default)]);Check("shape-same-process-replay-"+i,resume.Save().AsSpan().SequenceEqual(replay.Save()));Check("shape-same-process-events-"+i,expected.Events.SequenceEqual(result.Events)&&expected.WarmContactCount==result.WarmContactCount&&expected.ContinuousImpactCount==result.ContinuousImpactCount&&expected.DiscardedJointWarmStartCount==result.DiscardedJointWarmStartCount&&expected.DiscardedContactWarmStartCount==result.DiscardedContactWarmStartCount);}
        File.WriteAllText(Path.Combine(output,"shapes-resume-expected.tsv"),string.Join('\n',Payload.Skip(start))+"\n",new UTF8Encoding(false));File.WriteAllBytes(Path.Combine(output,"shapes-resume-final.bin"),resume.Save());
        void Mutate(string name,Action<byte[]> mutation,bool rehash=true){var bytes=(byte[])checkpoint!.Clone();mutation(bytes);if(rehash)SHA256.HashData(bytes.AsSpan(0,bytes.Length-32)).CopyTo(bytes.AsSpan(bytes.Length-32));ShapeRejected(name,()=>RigidDynamicsWorld.Load(bytes));}
        Mutate("shape-snapshot-hash",b=>b[50]^=1,false);Mutate("shape-snapshot-version",b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8),3));
        Mutate("shape-snapshot-count",b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(93),65));
        Mutate("shape-snapshot-body-order",b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(109),0));
        Mutate("shape-snapshot-root-q-overflow",b=>BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(197),long.MaxValue));
        // First body: 144 byte state + static flag + geometry flag; root geometry header32, child entries96.
        Mutate("shape-snapshot-child-id",b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(287),0));
        Mutate("shape-snapshot-child-weight",b=>BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(375),0));
        Mutate("shape-snapshot-child-offset-com",b=>BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(319),8*S));
        Mutate("shape-snapshot-child-cache-id",b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(b.Length-40),123456));
        ShapeRejected("shape-snapshot-truncate",()=>RigidDynamicsWorld.Load(checkpoint!.AsSpan(0,checkpoint!.Length-1)));
        var restore=RigidDynamicsWorld.Load(checkpoint!);var before=restore.Save();
        ShapeRejected("shape-restore-foreign-topology",()=>restore.Restore(new RigidDynamicsWorld([ShapeBody(1,RigidGeometry.Capsule(S,S))]).Save()));Check("shape-restore-reject-retains-all",before.AsSpan().SequenceEqual(restore.Save()));
        ShapeRejected("shape-tick-input-failure",()=>restore.Step([new(1,new(129*S,0,0),default)]));Check("shape-tick-failure-retains-all",before.AsSpan().SequenceEqual(restore.Save()));
        var late=new RigidDynamicsWorld([ShapeBody(1,RigidGeometry.Capsule(S,S),new(1024*S,0,0),velocity:new(S,0,0))]);var lateBefore=late.Save();
        ShapeRejected("shape-late-drift-failure",()=>late.Step());Check("shape-late-failure-retains-all",lateBefore.AsSpan().SequenceEqual(late.Save()));
        // Separate resting newshape fixtures exercise two-point capsule and all Compound children on a floor.
        foreach(bool compound in new[]{false,true})
        {
            var g=compound?RigidGeometry.Compound([new(7,RigidGeometry.Sphere(S/4),new(-S/2,0,0),PhysicsQuaternion.Identity,S),new(uint.MaxValue,RigidGeometry.Capsule(S/4,0),new(S/2,0,0),PhysicsQuaternion.Identity,S)]):RigidGeometry.Capsule(S/4,S/2);
            var q=compound?PhysicsQuaternion.Identity:FixtureQuaternion(0,0,Math.Sin(Math.PI/4),Math.Cos(Math.PI/4));
            var world=new RigidDynamicsWorld([ShapeBody(1,g,new(0,S/4,0),q:q,velocity:new(S/8,0,0))],[new(10,PhysicsVector3.UnitY,0)],new(new(0,-8*S,0),0,S/2,true));
            for(int i=0;i<256;i++){var step=world.Step();RecordShape("rest-"+compound,world,step);Check("shape-rest-depth-"+compound+"-"+i,world.Contacts.All(c=>c.PenetrationRaw<=S/2048));Check("shape-rest-independent-plane-"+compound+"-"+i,FloorGapOracle(world.Bodies[0])>=-S/2048);}
            Check("shape-rest-speed-"+compound,LengthOracle(world.Bodies[0].State.Velocity)<=S/128);
            if(compound)Check("compound-child-cache-distinct",world.ContactCache.Any(p=>p.ChildA==7)&&world.ContactCache.Any(p=>p.ChildA==uint.MaxValue));
        }
    }
}
