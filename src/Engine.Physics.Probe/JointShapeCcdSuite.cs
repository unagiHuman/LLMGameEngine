using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Physics;

internal static partial class Program
{
    // Frozen before running: existing public residuals/omega16; independent
    // analytic velocity/impulse/energy goldens allow 4096 raw rounding units.
    private const long JointCcdOracleBudget = 4096;

    private static RigidDynamicsWorld JointCcdParallel(bool plane=false,bool reverse=false,int count=2)
    {
        var q=FixtureQuaternion(0,0,1,1);var geometry=RigidGeometry.Capsule(S/4,S/2);
        var bodies=Enumerable.Range(1,count).Select(i=>ShapeBody((uint)i,geometry,
            new(plane?7*S/8:-S,S+(i-1)*S,0),2*S,q,velocity:new(plane?-16*S:16*S,0,0))).ToList();
        var joints=Enumerable.Range(1,count-1).Select(i=>new JointDefinition((uint)i,JointKind.BallSocket,(uint)i,(uint)(i+1),
            q.Conjugate().Rotate(new(0,S/2,0)),q.Conjugate().Rotate(new(0,-S/2,0)),default,default,default,default)).ToArray();
        if(!plane)bodies.Add(ShapeBody(100,RigidGeometry.Box(new(S/8,(count+1)*S/2,S)),new(0,(count+1)*S/2,0),isStatic:true));
        return new(reverse?bodies.AsEnumerable().Reverse():bodies,plane?[new(100,PhysicsVector3.UnitX,0)]:[],
            new(default,0,0,true),reverse?joints.Reverse():joints,[1]);
    }

    private static RigidDynamicsWorld JointCcdSerial(bool reverse=false,int count=2,long mass=S,long speed=24*S,bool duplicate=false)
    {
        var geometry=RigidGeometry.Sphere(S/8);
        var bodies=Enumerable.Range(1,count).Select(i=>ShapeBody((uint)i,geometry,new(-i*S/2,S,0),mass,
            velocity:new(speed,0,0))).ToList();
        bodies.Add(ShapeBody(100,RigidGeometry.Box(new(S/8,2*S,S)),new(0,S,0),isStatic:true));
        // Body1 is the leading endpoint at -1/2. Every later endpoint is 1/2 behind.
        var joints=Enumerable.Range(1,count-1).Select(i=>new JointDefinition((uint)i,JointKind.BallSocket,(uint)i,(uint)(i+1),
            new(-S/4,0,0),new(S/4,0,0),default,default,default,default)).ToList();
        if(duplicate)joints.Add(joints[0] with{Id=(uint)count});
        return new(reverse?bodies.AsEnumerable().Reverse():bodies,settings:new(default,S,0,true),
            joints:reverse?joints.AsEnumerable().Reverse():joints,continuousBodies:[1]);
    }

    private static RigidDynamicsWorld JointCcdHinge(bool motor,bool plane,bool limit,bool reverse=false)
    {
        var geometry=RigidGeometry.Capsule(S/8,S/2);var position=new PhysicsVector3(plane?R("0.4"):2*S,S,0);
        var q=plane?FixtureQuaternion(0,0,1,4):PhysicsQuaternion.Identity;
        var moving=ShapeBody(2,geometry,position,2*S,q);
        long iz=JointCcdInertiaZ(moving);
        if(plane)moving=moving with{State=moving.State with{AngularMomentum=new(0,0,4*iz)}};
        var bodies=new[]{ShapeBody(1,RigidGeometry.Sphere(S/8),position,isStatic:true),moving};
        var joint=new JointDefinition(9,JointKind.Hinge,1,2,default,default,
            PhysicsVector3.UnitZ,PhysicsVector3.UnitZ,PhysicsVector3.UnitX,PhysicsVector3.UnitX,
            plane?-3*S/4:-S/2,plane?3*S/4:S/2,4*S,S,LimitEnabled:limit,MotorEnabled:motor);
        return new(reverse?bodies.Reverse():bodies,plane?[new(100,PhysicsVector3.UnitX,0)]:[],new(default,0,0,true),[joint],[2]);
    }

    // Analytic cylinder+hemisphere integral, independently quantized to the
    // frozen raw unit tensor and then mass. No production inertia function.
    private static long JointCcdInertiaZ(ContactBody b)
    {
        var geometry=b.Geometry!;BigInteger r=geometry.Dimensions.XRaw,h=geometry.ShapeKind==RigidGeometryKind.Capsule?geometry.Dimensions.YRaw:0;
        var total=6*h+4*r;
        long unit=QuantizeRational(6*h*(15*r*r+20*h*h)+4*r*(24*r*r+45*r*h+60*h*h),60*total*S);
        return QuantizeRational((BigInteger)unit*b.State.Definition.MassRaw,S);
    }
    private static BigInteger JointCcdEnergyRaw(RigidDynamicsWorld world)
    {
        BigInteger result=0;
        foreach(var b in world.Bodies.Where(b=>!b.IsStatic))
        {
            var v=b.State.Velocity;var l=b.State.AngularMomentum;
            Check("joint-ccd-planar-energy-frame",b.State.Orientation.XRaw==0&&b.State.Orientation.YRaw==0&&l.XRaw==0&&l.YRaw==0);
            result+=HPRound((BigInteger)b.State.Definition.MassRaw*((BigInteger)v.XRaw*v.XRaw+(BigInteger)v.YRaw*v.YRaw+(BigInteger)v.ZRaw*v.ZRaw),2*(BigInteger)S*S);
            result+=HPRound((BigInteger)l.ZRaw*l.ZRaw,2*(BigInteger)JointCcdInertiaZ(b));
        }
        return result;
    }
    private static PhysicsVector3 JointCcdMomentum(RigidDynamicsWorld world)
    {
        BigInteger x=0,y=0,z=0;
        foreach(var b in world.Bodies.Where(b=>!b.IsStatic)){long m=b.State.Definition.MassRaw;x+=(BigInteger)m*b.State.Velocity.XRaw;y+=(BigInteger)m*b.State.Velocity.YRaw;z+=(BigInteger)m*b.State.Velocity.ZRaw;}
        return new(checked((long)HPRound(x,S)),checked((long)HPRound(y,S)),checked((long)HPRound(z,S)));
    }
    private static void JointCcdBudgets(string name,RigidDynamicsWorld w)
    {
        Check(name+"-contact-residual",w.Contacts.All(c=>c.PenetrationRaw<=S/2048));
        var definitions=w.Joints.ToDictionary(j=>j.Id);
        Check(name+"-joint-residual",w.JointDiagnostics.All(d=>d.AnchorErrorRaw<=S/1024&&d.AxisErrorRaw<=S/1024
            &&RigidJointSolver.LimitViolationRaw(definitions[d.JointId],d.AngleRaw)<=S/512));
        Check(name+"-angular-bound",w.Bodies.Where(b=>!b.IsStatic).All(b=>RigidContactSolver.AngularVelocity(b).LengthRaw()<=16*S));
        Check(name+"-snapshot-canonical",w.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(w.Save()).Save()));
    }
    private static void JointCcdRecord(string name,RigidDynamicsWorld world,DynamicsStepResult step)
    {
        var bytes=world.Save();Payload.Add("joint-shape-ccd\t"+name+"\t"+world.Tick+"\t"+Convert.ToHexStringLower(SHA256.HashData(bytes))+"\t"+Convert.ToBase64String(bytes)
            +"\t"+step.ContinuousImpactCount+"\t"+string.Join(';',step.Events.Select(e=>$"{e.Substep},{ShapeContacts([e.Contact])},{e.NormalImpulseRaw},{V(e.TangentImpulse)},{e.Continuous},{e.ProximityBand}")));
    }
    private static void JointCcdReject(string name,string code,RigidDynamicsWorld world,Action<RigidDynamicsWorld> operation)
    {
        var before=world.Save();string actual="none";try{operation(world);}catch(RigidBodyException e){actual=e.Code;}
        Check(name+"-code",actual==code);Check(name+"-all-state-atomic",before.AsSpan().SequenceEqual(world.Save()));Payload.Add("joint-shape-ccd-reject\t"+name+"\t"+actual);
    }
    private static void JointCcdSnapshotRejected(string name,string code,RigidDynamicsWorld receiver,byte[] bytes)
    {
        string actual="none";try{_=RigidDynamicsWorld.Load(bytes);}catch(RigidBodyException e){actual=e.Code;}
        Check(name+"-load-code",actual==code);
        JointCcdReject(name+"-restore",code,receiver,w=>w.Restore(bytes));
        Payload.Add("joint-shape-ccd-snapshot-reject\t"+name+"\t"+actual+"\t"+Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }
    private static void JointCcdSnapshotBoundary()
    {
        var source=JointCcdParallel();var checkpoint=source.Save();
        var activity=new RigidDynamicsWorld(source.Bodies,source.Planes,source.Settings,continuousBodies:source.ContinuousBodies);
        var activityBytes=activity.Save();
        Check("joint-ccd-snapshot-fixture-profile",checkpoint.AsSpan(0,8).SequenceEqual("PHYCCD04"u8)
            &&activityBytes.AsSpan(0,8).SequenceEqual("PHYACT03"u8));
        int nestedLength=BinaryPrimitives.ReadInt32LittleEndian(checkpoint.AsSpan(44));
        int count=BinaryPrimitives.ReadInt32LittleEndian(checkpoint.AsSpan(48));int ccdOffset=52+nestedLength,sleepOffset=ccdOffset+4*count;
        Check("joint-ccd-snapshot-fixture-layout",count==1&&checkpoint.AsSpan(52,8).SequenceEqual("PHYSHAP2"u8)
            &&sleepOffset==checkpoint.Length-33&&checkpoint[sleepOffset]==0);
        static byte[] Rehashed(byte[] bytes)
        {
            SHA256.HashData(bytes.AsSpan(0,bytes.Length-32)).CopyTo(bytes,bytes.Length-32);return bytes;
        }
        void Mutate(string name,string code,Action<byte[]> change,bool rehash=true)
        {
            var bytes=(byte[])checkpoint.Clone();change(bytes);if(rehash)Rehashed(bytes);
            JointCcdSnapshotRejected("joint-ccd-snapshot-"+name,code,source,bytes);
        }
        Mutate("hash","ACTIVITY_SNAPSHOT_HASH",b=>b[52]^=1,false);
        Mutate("fingerprint-rehashed","ACTIVITY_SNAPSHOT_FORMAT",b=>b[12]^=1);
        Mutate("version-rehashed","ACTIVITY_SNAPSHOT_FORMAT",b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8),5));
        Mutate("nested-hash-rehashed","SHAPE_SNAPSHOT_HASH",b=>b[52+nestedLength-1]^=1);
        Mutate("nested-length-bound","DYNAMICS_SNAPSHOT_COUNT",b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(44),uint.MaxValue));
        Mutate("ccd-count-bound","DYNAMICS_SNAPSHOT_COUNT",b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(48),65));
        Mutate("ccd-zero-id","ACTIVITY_SNAPSHOT_ORDER",b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(ccdOffset),0));
        Mutate("ccd-static-id","DYNAMICS_CCD_BODY",b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(ccdOffset),100));
        Mutate("sleep-flag","DYNAMICS_SNAPSHOT_FLAG",b=>b[sleepOffset]=2);
        JointCcdSnapshotRejected("joint-ccd-snapshot-min-length","ACTIVITY_SNAPSHOT_LENGTH",source,checkpoint.AsSpan(0,84).ToArray());
        JointCcdSnapshotRejected("joint-ccd-snapshot-truncated","ACTIVITY_SNAPSHOT_HASH",source,checkpoint.AsSpan(0,checkpoint.Length-1).ToArray());
        byte[] extra=[..checkpoint.AsSpan(0,checkpoint.Length-32),(byte)0,..new byte[32]];
        JointCcdSnapshotRejected("joint-ccd-snapshot-extra-byte","ACTIVITY_SNAPSHOT_FORMAT",source,Rehashed(extra));
        // Copy a complete valid alternate header, including its correct version
        // and fingerprint. These fail profile semantics after parsing the body,
        // rather than being rejected only as an unknown magic or fingerprint.
        var wrongActivity=(byte[])checkpoint.Clone();activityBytes.AsSpan(0,44).CopyTo(wrongActivity);
        JointCcdSnapshotRejected("joint-ccd-snapshot-activity-header","ACTIVITY_SNAPSHOT_PROFILE",source,Rehashed(wrongActivity));
        var wrongJoint=(byte[])activityBytes.Clone();checkpoint.AsSpan(0,44).CopyTo(wrongJoint);
        JointCcdSnapshotRejected("joint-ccd-snapshot-joint-header","ACTIVITY_SNAPSHOT_PROFILE",source,Rehashed(wrongJoint));
        foreach(var nested in new[]{checkpoint,activityBytes})
        {
            var header=checkpoint.AsSpan(0,52).ToArray();BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(44),nested.Length);
            var suffix=checkpoint.AsSpan(52+nestedLength,checkpoint.Length-32-52-nestedLength).ToArray();
            byte[] payload=[..header,..nested,..suffix];byte[] recursive=[..payload,..SHA256.HashData(payload)];
            JointCcdSnapshotRejected("joint-ccd-snapshot-recursive-"+Encoding.ASCII.GetString(nested,0,8),"ACTIVITY_SNAPSHOT_NESTED",source,recursive);
        }

        RigidDynamicsWorld Candidate(IEnumerable<ContactBody>? bodies=null,IEnumerable<JointDefinition>? joints=null,
            IEnumerable<uint>? continuous=null,DynamicsSettings? settings=null,SleepSettings? sleep=null)
            =>new(bodies??source.Bodies,source.Planes,settings??source.Settings,joints??source.Joints,continuous??source.ContinuousBodies,sleep);
        void Foreign(string name,RigidDynamicsWorld candidate)
        {
            var bytes=candidate.Save();Check(name+"-candidate-canonical",bytes.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(bytes).Save()));
            JointCcdReject(name,"DYNAMICS_SNAPSHOT_TOPOLOGY",source,w=>w.Restore(bytes));
        }
        Foreign("joint-ccd-restore-joint-id",Candidate(joints:[source.Joints[0] with{Id=99}]));
        Foreign("joint-ccd-restore-joint-anchor",Candidate(joints:[source.Joints[0] with{LocalAnchorA=source.Joints[0].LocalAnchorA+new PhysicsVector3(S/16,0,0)}]));
        Foreign("joint-ccd-restore-authored-ccd",Candidate(continuous:[2]));
        var bodies=source.Bodies;int wall=Array.FindIndex(bodies,b=>b.State.Definition.Id==100);
        bodies[wall]=bodies[wall] with{State=bodies[wall].State with{Position=bodies[wall].State.Position+new PhysicsVector3(S/8,0,0)}};
        Foreign("joint-ccd-restore-static-position",Candidate(bodies:bodies));
        bodies=source.Bodies;bodies[wall]=bodies[wall] with{State=bodies[wall].State with{Orientation=FixtureQuaternion(0,0,1,4)}};
        Foreign("joint-ccd-restore-static-orientation",Candidate(bodies:bodies));
        bodies=source.Bodies;bodies[wall]=bodies[wall] with{IsStatic=false};Foreign("joint-ccd-restore-static-flag",Candidate(bodies:bodies));
        bodies=source.Bodies;var first=bodies[0];bodies[0]=ShapeBody(1,first.Geometry!,first.State.Position,3*S,first.State.Orientation,first.State.Velocity,first.State.AngularMomentum);
        Foreign("joint-ccd-restore-mass",Candidate(bodies:bodies));
        bodies=source.Bodies;bodies[0]=ShapeBody(1,RigidGeometry.Capsule(S/4,S/4),first.State.Position,2*S,first.State.Orientation,first.State.Velocity,first.State.AngularMomentum);
        Foreign("joint-ccd-restore-shape",Candidate(bodies:bodies));
        Foreign("joint-ccd-restore-settings",Candidate(settings:source.Settings with{RestitutionRaw=S/4,FrictionRaw=S/2,WarmStart=false}));
        Foreign("joint-ccd-restore-sleep-settings",Candidate(sleep:new(QuietTicks:3)));
    }
    private static DynamicsStepResult JointCcdResumeInput(RigidDynamicsWorld world)
    {
        var result=world.Tick==8?world.Step(impulses:[new(1,new(-S/2,0,0),default)]):world.Step();
        JointCcdRecord("resume",world,result);return result;
    }

    private static void JointShapeCcdSuite(string output)
    {
        JointCcdSnapshotBoundary();
        foreach(bool plane in new[]{false,true})foreach(int count in new[]{2,4})
        {
            string name=$"joint-capsule-{(plane?"plane":"box")}-{count}";var world=JointCcdParallel(plane,count:count);var reverse=JointCcdParallel(plane,true,count);
            var initialMomentum=JointCcdMomentum(world);var initialEnergy=JointCcdEnergyRaw(world);long impulse=0;int impacts=0;var applied=PhysicsVector3.Zero;
            Check(name+"-only-first-authorized-ccd",world.ContinuousBodies.SequenceEqual(new uint[]{1}));
            Check(name+"-new-profile",world.Save().AsSpan(0,8).SequenceEqual("PHYCCD04"u8));
            for(int tick=0;tick<4;tick++)
            {
                var step=world.Step();var other=reverse.Step();JointCcdRecord(name,world,step);JointCcdBudgets(name+"-"+tick,world);
                Check(name+"-order-"+tick,world.Save().AsSpan().SequenceEqual(reverse.Save())&&step.Events.SequenceEqual(other.Events));
                impacts+=step.ContinuousImpactCount;
                foreach(var e in step.Events.Where(e=>e.Continuous)){impulse=checked(impulse+e.NormalImpulseRaw);applied-=e.Contact.Normal*Engine.Core.Numerics.Prototypes.Fix64.FromRaw(e.NormalImpulseRaw)+e.TangentImpulse;}
            }
            Check(name+"-simultaneous-propagated-contacts",impacts==count);
            Check(name+"-analytic-stop",world.Bodies.Where(b=>!b.IsStatic).All(b=>Near(b.State.Velocity,default,JointCcdOracleBudget)&&Near(b.State.AngularMomentum,default,JointCcdOracleBudget)));
            Check(name+"-analytic-impulse",BigInteger.Abs((BigInteger)impulse-32*(BigInteger)count*S)<=JointCcdOracleBudget);
            Check(name+"-external-momentum-ledger",Near(JointCcdMomentum(world)-initialMomentum,applied,JointCcdOracleBudget));
            Check(name+"-inelastic-energy",JointCcdEnergyRaw(world)<=initialEnergy+JointCcdOracleBudget&&JointCcdEnergyRaw(world)<=JointCcdOracleBudget);
        }

        // One contact must reflect the full joint-connected mass. Resolving a
        // free pair then averaging its result with one Joint row yields zero
        // velocity here, destroys all elastic energy, and is not an oracle.
        var elastic=JointCcdSerial();var elasticReverse=JointCcdSerial(true);var originalEnergy=JointCcdEnergyRaw(elastic);var originalMomentum=JointCcdMomentum(elastic);
        long elasticImpulse=0;int elasticHits=0;
        for(int tick=0;tick<4;tick++)
        {
            var step=elastic.Step();var other=elasticReverse.Step();JointCcdRecord("single-contact-elastic",elastic,step);JointCcdBudgets("single-contact-elastic-"+tick,elastic);
            Check("single-contact-elastic-order-"+tick,elastic.Save().AsSpan().SequenceEqual(elasticReverse.Save())&&step.Events.SequenceEqual(other.Events));
            foreach(var e in step.Events.Where(e=>e.Continuous)){elasticImpulse+=e.NormalImpulseRaw;elasticHits++;Check("single-contact-leading-body",e.Contact.BodyA==1&&e.Contact.BodyB==100);}
        }
        Check("single-contact-elastic-complete-component",elastic.Bodies.Where(b=>!b.IsStatic).All(b=>Near(b.State.Velocity,new(-24*S,0,0),JointCcdOracleBudget)&&Near(b.State.AngularMomentum,default,JointCcdOracleBudget)));
        Check("single-contact-elastic-impulse",elasticHits==1&&BigInteger.Abs((BigInteger)elasticImpulse-96*S)<=JointCcdOracleBudget);
        Check("single-contact-elastic-energy",BigInteger.Abs(JointCcdEnergyRaw(elastic)-originalEnergy)<=JointCcdOracleBudget);
        Check("single-contact-elastic-momentum",Near(JointCcdMomentum(elastic)-originalMomentum,new(-96*S,0,0),JointCcdOracleBudget));

        var checkpoint=elastic.Save();File.WriteAllBytes(Path.Combine(output,"joint-ccd-resume-snapshot.bin"),checkpoint);int start=Payload.Count;var loaded=RigidDynamicsWorld.Load(checkpoint);
        for(int tick=0;tick<128;tick++)
        {
            var step=JointCcdResumeInput(elastic);var other=loaded.Tick==8?loaded.Step(impulses:[new(1,new(-S/2,0,0),default)]):loaded.Step();
            Check("joint-ccd-replay-"+tick,elastic.Save().AsSpan().SequenceEqual(loaded.Save())&&step.Events.SequenceEqual(other.Events));JointCcdBudgets("joint-ccd-replay-"+tick,elastic);
        }
        File.WriteAllText(Path.Combine(output,"joint-ccd-resume-expected.tsv"),string.Join('\n',Payload.Skip(start))+"\n",new UTF8Encoding(false));File.WriteAllBytes(Path.Combine(output,"joint-ccd-resume-final.bin"),elastic.Save());

        // Adjacent authored bodies overlap. Connected pair filtering must apply
        // to CCD as well as discrete contacts; those roots are not impact targets.
        var filtered=JointCcdParallel();var close=filtered.Bodies;close[1]=close[1] with{State=close[1].State with{Position=new(-S,R("1.25"),0)}};
        var closeJoint=filtered.Joints[0] with{LocalAnchorA=close[0].State.Orientation.Conjugate().Rotate(new(0,S/8,0)),LocalAnchorB=close[1].State.Orientation.Conjugate().Rotate(new(0,-S/8,0))};
        filtered=new(close,settings:filtered.Settings,joints:[closeJoint],continuousBodies:[1]);
        var filteredStep=filtered.Step();JointCcdRecord("connected-overlap-filter",filtered,filteredStep);
        Check("joint-ccd-connected-overlap-not-contact",filtered.Contacts.All(c=>c.BodyA!=1||c.BodyB!=2)&&filteredStep.Events.All(e=>e.Contact.BodyA!=1||e.Contact.BodyB!=2));

        foreach(bool motor in new[]{false,true})
        {
            var hinge=JointCcdHinge(motor,true,true);var reverse=JointCcdHinge(motor,true,true,true);int hits=0;long previous=hinge.Bodies.Single(b=>b.State.Definition.Id==2).State.AngularMomentum.ZRaw;
            for(int tick=0;tick<16;tick++)
            {
                var result=hinge.Step();var other=reverse.Step();JointCcdRecord("hinge-plane-"+motor,hinge,result);JointCcdBudgets("hinge-plane-"+motor+"-"+tick,hinge);
                Check("hinge-ccd-author-order-"+motor+"-"+tick,hinge.Save().AsSpan().SequenceEqual(reverse.Save())&&result.Events.SequenceEqual(other.Events));
                var body=hinge.Bodies.Single(b=>b.State.Definition.Id==2);BigInteger contactTorque=0,error=JointCcdOracleBudget;
                foreach(var e in result.Events)
                {
                    hits+=e.Continuous?1:0;var j=-(e.Contact.Normal*Engine.Core.Numerics.Prototypes.Fix64.FromRaw(e.NormalImpulseRaw)+e.TangentImpulse);
                    // The static hinge anchor is the dynamic body's COM. Its
                    // allowed point residual gives a conservative ledger error.
                    var r=e.Contact.Point-new PhysicsVector3(R("0.4"),S,0);contactTorque+=HPRound((BigInteger)r.XRaw*j.YRaw-(BigInteger)r.YRaw*j.XRaw,S);
                    error+=HPRound(((BigInteger)Math.Abs(j.XRaw)+Math.Abs(j.YRaw))*S/1024,S);
                }
                Check("hinge-ccd-contact-motor-ledger-"+motor+"-"+tick,BigInteger.Abs((BigInteger)body.State.AngularMomentum.ZRaw-previous-contactTorque)<=(motor?S/64:0)+error);
                Check("hinge-ccd-no-active-limit-"+motor+"-"+tick,hinge.JointStates[0].LimitImpulseRaw==0);
                Check("hinge-ccd-motor-substep-cap-"+motor+"-"+tick,Math.Abs(hinge.JointStates[0].MotorImpulseRaw)<=(motor?S/256:0)+64);previous=body.State.AngularMomentum.ZRaw;
            }
            Check("hinge-ccd-angular-impact-"+motor,hits>0);
        }
        foreach(bool limit in new[]{false,true})
        {
            var hinge=JointCcdHinge(true,false,limit);long previous=0;
            for(int tick=0;tick<64;tick++)
            {
                var step=hinge.Step();JointCcdRecord("hinge-motor-limit-"+limit,hinge,step);JointCcdBudgets("hinge-motor-limit-"+limit+"-"+tick,hinge);
                var body=hinge.Bodies.Single(b=>b.State.Definition.Id==2);
                if(!limit)Check("hinge-free-motor-torque-ledger-"+tick,BigInteger.Abs((BigInteger)body.State.AngularMomentum.ZRaw-previous)<=S/64+JointCcdOracleBudget);
                Check("hinge-motor-cap-"+limit+"-"+tick,Math.Abs(hinge.JointStates[0].MotorImpulseRaw)<=S/256+64);previous=body.State.AngularMomentum.ZRaw;
            }
            Check("hinge-limit-motor-advanced-"+limit,Math.Abs(hinge.JointDiagnostics[0].AngleRaw)>S/4);
        }

        JointCcdSleepWake();
        JointCcdReject("joint-ccd-invalid-input-atomic","DYNAMICS_BOUNDS",JointCcdParallel(),w=>w.Step(impulses:[new(1,new(33*S,0,0),default)]));
        // A valid-range impulse can fail after waking/applying, without losing
        // body, constraint, activity or contact cache State.
        var wakeFailure=JointCcdSleepingTarget();_=wakeFailure.Step();_=wakeFailure.Step();var wakeBefore=wakeFailure.Save();
        ShapeRejected("joint-ccd-wake-angular-failure",()=>wakeFailure.Step(impulses:[new(1,new(32*S,0,0),new(0,16*S,0))]));Check("joint-ccd-wake-angular-all-state",wakeBefore.AsSpan().SequenceEqual(wakeFailure.Save()));
        JointCcdReject("joint-ccd-row-count-atomic","JOINT_CCD_METRIC",JointCcdSerial(count:12,speed:16*S),w=>w.Step());
        JointCcdReject("joint-ccd-rank-atomic","JOINT_CCD_METRIC",JointCcdSerial(duplicate:true),w=>w.Step());
        JointCcdReject("joint-ccd-512ns-atomic","DYNAMICS_IMPULSE_BOUNDS",JointCcdSerial(mass:16*S,speed:16*S),w=>w.Step());
        JointCcdTangentBound();
        JointCcdEndpointLimitVelocity();
        var late=JointCcdParallel();var lateBodies=late.Bodies.Where(b=>!b.IsStatic).Select(b=>b with{State=b.State with{Position=new(1024*S,b.State.Position.YRaw,0)}}).ToArray();
        late=new(lateBodies,settings:late.Settings,joints:late.Joints,continuousBodies:[1]);
        JointCcdReject("joint-ccd-late-position-bound-atomic","DYNAMICS_BOUNDS",late,w=>w.Step());
        JointCcdPositionPath();
        var legacy1=new ContactBody(GBody(1,RigidShape.Sphere,new(S/8,0,0),new(-S/2,S,0),mass:S));
        var legacy2=new ContactBody(GBody(2,RigidShape.Sphere,new(S/8,0,0),new(-S,S,0),mass:S));
        var legacyJoint=new JointDefinition(1,JointKind.BallSocket,1,2,new(-S/4,0,0),new(S/4,0,0),default,default,default,default);
        ShapeSweepRejected("joint-ccd-legacy-profile-stays-rejected","DYNAMICS_CCD_JOINT",()=>new RigidDynamicsWorld([legacy1,legacy2],joints:[legacyJoint],continuousBodies:[1]));
    }

    private static RigidDynamicsWorld JointCcdSleepingTarget()
    {
        var sphere=RigidGeometry.Capsule(S/4,0);
        var bodies=new[]{ShapeBody(1,sphere,new(-S,S,0),S),ShapeBody(2,sphere,new(0,S,0),2*S),ShapeBody(3,sphere,new(0,3*S/2,0),2*S)};
        var joint=new JointDefinition(1,JointKind.BallSocket,2,3,new(0,S/4,0),new(0,-S/4,0),default,default,default,default);
        return new(bodies,joints:[joint],continuousBodies:[1],sleep:new(QuietTicks:2));
    }
    private static void JointCcdTangentBound()
    {
        var sphere=RigidGeometry.Sphere(S/8);
        var bodies=Enumerable.Range(1,7).Select(i=>ShapeBody((uint)i,sphere,new(0,0,-S/8-S/128-(i-1)*S/2),16*S,
            velocity:new(20*S,0,3*S))).ToArray();
        var joints=Enumerable.Range(1,6).Select(i=>new JointDefinition((uint)i,JointKind.Hinge,(uint)i,(uint)(i+1),
            new(0,0,-S/4),new(0,0,S/4),PhysicsVector3.UnitZ,PhysicsVector3.UnitZ,PhysicsVector3.UnitX,PhysicsVector3.UnitX)).ToArray();
        var world=new RigidDynamicsWorld(bodies,[new(100,-PhysicsVector3.UnitZ,0)],new(default,0,2*S,true),joints,[1]);
        // The hinges constrain this translation/rotation to one rigid group.
        // Its COM is 1.5 m behind the leading COM, and contact is 1/8 m ahead.
        // Normal J=112*3=336 Ns. The independent tangential effective mass is
        // (1/M+a^2/I)^-1, using I=sum(I_sphere+m*offset^2), a=13/8 m.
        long totalMass=112*S,arm=13*S/8;BigInteger inertia=7*(BigInteger)JointCcdInertiaZ(bodies[0]);
        for(int i=0;i<7;i++){long offset=(i-3)*S/2;inertia+=HPRound(16*(BigInteger)S*offset*offset,(BigInteger)S*S);}
        BigInteger normal=336*(BigInteger)S;
        BigInteger tangent=HPRound(20*(BigInteger)S*totalMass*inertia*S,inertia*S*S+(BigInteger)totalMass*arm*arm);
        Check("joint-ccd-tangent-bound-independent-normal",normal<=512*(BigInteger)S);
        Check("joint-ccd-tangent-bound-independent-metric",tangent>512*(BigInteger)S&&tangent<2*normal);
        Check("joint-ccd-tangent-bound-30-rows",joints.Length*5==30);
        JointCcdReject("joint-ccd-tangent-512ns-atomic","DYNAMICS_BOUNDS",world,w=>w.Step());
    }
    private static void JointCcdEndpointLimitVelocity()
    {
        var center=new PhysicsVector3(0,S,0);long radius=S/8,halfSegment=S/2;
        var anchor=ShapeBody(1,RigidGeometry.Sphere(radius),center,isStatic:true);
        var capsule=ShapeBody(2,RigidGeometry.Capsule(radius,halfSegment),center,2*S);
        var incoming=ShapeBody(3,RigidGeometry.Sphere(radius),new(17*S/64,3*S/2,0),S,velocity:new(-4*S,0,0));
        var hinge=new JointDefinition(1,JointKind.Hinge,1,2,default,default,PhysicsVector3.UnitZ,PhysicsVector3.UnitZ,
            PhysicsVector3.UnitX,PhysicsVector3.UnitX,-S,0,LimitEnabled:true);
        var world=new RigidDynamicsWorld([anchor,capsule,incoming],settings:new(default,0,0,true),joints:[hinge],continuousBodies:[3]);
        // Identity pose: the capsule segment's upper endpoint is y=1.5.
        // Sphere-to-segment distance is therefore the literal horizontal gap.
        // x=17/64 and radii sum=1/4 make first true contact at t=1/256,
        // the first substep endpoint; existing proximity rounding may be earlier.
        long gap=incoming.State.Position.XRaw-2*radius,substep=S/256,speed=4*S;
        Check("joint-ccd-endpoint-limit-independent-segment",incoming.State.Position.YRaw==center.YRaw+halfSegment);
        Check("joint-ccd-endpoint-limit-independent-time",gap>0&&(BigInteger)gap*S==(BigInteger)speed*substep);
        Check("joint-ccd-endpoint-limit-independent-before",(BigInteger)gap*S-(BigInteger)speed*(substep-1)==speed);
        // Unit contact impulse on the capsule is -X, applied at (1/8,1.5,0).
        // r x J has +Z torque, forbidden by the hinge's upper angle zero.
        long leverX=radius,leverY=halfSegment,impulseX=-S,impulseY=0;
        BigInteger torqueZ=(BigInteger)leverX*impulseY-(BigInteger)leverY*impulseX;
        Check("joint-ccd-endpoint-limit-independent-lever-sign",torqueZ>0&&hinge.UpperAngleRaw==0&&capsule.State.AngularMomentum==default);
        Payload.Add("joint-shape-ccd-endpoint-oracle\t"+gap+"\t"+substep+"\t"+torqueZ);
        JointCcdReject("joint-ccd-endpoint-limit-velocity-atomic","JOINT_CCD_LIMIT_VELOCITY",world,w=>w.Step());
    }
    private static void JointCcdSleepWake()
    {
        var world=JointCcdSleepingTarget();_=world.Step();_=world.Step();Check("joint-ccd-sleep-setup",world.SleepStates.All(s=>s.IsSleeping));
        var restored=RigidDynamicsWorld.Load(world.Save());int hits=0;
        for(int tick=0;tick<4;tick++)
        {
            var step=tick==0?world.Step(impulses:[new(1,new(16*S,0,0),default)]):world.Step();var other=tick==0?restored.Step(impulses:[new(1,new(16*S,0,0),default)]):restored.Step();
            hits+=step.ContinuousImpactCount;JointCcdRecord("sleep-target-wake",world,step);JointCcdBudgets("sleep-target-wake-"+tick,world);
            Check("joint-ccd-sleep-replay-"+tick,world.Save().AsSpan().SequenceEqual(restored.Save())&&step.Events.SequenceEqual(other.Events));
        }
        Check("joint-ccd-awake-hits-sleeping-target",hits>0);
        Check("joint-ccd-wakes-target-joint-component",world.SleepStates.Where(s=>s.BodyId is 2 or 3).All(s=>!s.IsSleeping)&&world.Bodies.Single(b=>b.State.Definition.Id==3).State.Velocity.XRaw>0);
    }
    private static void JointCcdPositionPath()
    {
        var sphere=RigidGeometry.Sphere(S/8);var geometry=RigidGeometry.Compound([
            new(1,sphere,new(7*S,0,0),PhysicsQuaternion.Identity,S),new(2,sphere,new(-7*S,0,0),PhysicsQuaternion.Identity,S)]);
        var moving=ShapeBody(2,geometry);var anchor=ShapeBody(1,sphere,isStatic:true);
        // Independent literal centre on theta=.125 rad; start/end are clear,
        // but a joint pose correction towards .25 crosses this thin obstacle.
        var wallPosition=new PhysicsVector3(R("6.945383671"),R("0.872723134"),0);
        var wall=ShapeBody(3,RigidGeometry.Box(new(S/8,S/8,S/8)),wallPosition,isStatic:true);
        var joint=new JointDefinition(1,JointKind.Hinge,1,2,default,default,PhysicsVector3.UnitZ,PhysicsVector3.UnitZ,
            PhysicsVector3.UnitX,PhysicsVector3.UnitX,S/4,S/4,LimitEnabled:true);
        var world=new RigidDynamicsWorld([anchor,moving,wall],joints:[joint],continuousBodies:[2]);
        Check("joint-ccd-thinwall-start-clear",world.Contacts.Length==0);
        bool IndependentOverlap(long angle)
        {
            var sc=HPSinCos(HPRound((BigInteger)angle*HP,S));var center=H(wallPosition);BigInteger half=HP/8,radius=HP/8;
            foreach(int sign in new[]{-1,1})
            {
                BigInteger dx=BigInteger.Max(0,BigInteger.Abs(sign*7*sc.W-center.X)-half),dy=BigInteger.Max(0,BigInteger.Abs(sign*7*sc.Z-center.Y)-half);
                if(dx*dx+dy*dy<=radius*radius)return true;
            }
            return false;
        }
        Check("joint-ccd-thinwall-independent-start-clear",!IndependentOverlap(0));
        Check("joint-ccd-thinwall-independent-end-clear",!IndependentOverlap(S/4));
        Check("joint-ccd-thinwall-midarc-witness",IndependentOverlap(S/8));
        JointCcdReject("joint-ccd-position-path-atomic","JOINT_CCD_POSITION_PATH",world,w=>w.Step());
    }
}
