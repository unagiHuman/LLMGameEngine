using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Physics;

internal static partial class Program
{
    private static RigidDynamicsWorld ActivityFixture(bool reverse=false)
    {
        var bodies=new[]{ShapeBody(1,RigidGeometry.Sphere(S/4),new(0,S/4,0)),ShapeBody(2,RigidGeometry.Capsule(S/4,0),new(S/2,S/4,0)),ShapeBody(3,RigidGeometry.Box(new(S/4,S/4,S/4)),new(3*S,S/4,0))};
        var joint=new JointDefinition(7,JointKind.BallSocket,1,2,new(S/4,0,0),new(-S/4,0,0),default,default,default,default);
        return new(reverse?bodies.Reverse():bodies,[new(100,PhysicsVector3.UnitY,0)],new(new(0,-8*S,0),0,S/2,true),[joint],sleep:new(QuietTicks:16));
    }
    private static DynamicsStepResult ActivityResumeInput(RigidDynamicsWorld world)
    {
        var result=world.Tick==24 ? world.Step(impulses:[new(1,new(0,S/4,0),default)]) : world.Step();
        RecordActivity("resume",world,result); return result;
    }
    private static void RecordActivity(string name,RigidDynamicsWorld world,DynamicsStepResult result)
    {
        Payload.Add("activity\t"+name+"\t"+world.Tick+"\t"+Convert.ToHexStringLower(SHA256.HashData(world.Save()))+"\t"+string.Join(';',world.SleepStates.Select(s=>$"{s.BodyId},{s.IslandId},{s.QuietTicks},{s.IsSleeping}"))+"\t"+string.Join(';',result.Events.Select(e=>$"{e.Substep},{C(e.Contact)},{e.NormalImpulseRaw},{V(e.TangentImpulse)},{e.Continuous},{e.ProximityBand}")));
    }
    private static void ActivitySuite(string output)
    {
        var world=ActivityFixture();var reverse=ActivityFixture(true);
        Check("island-static-floor-does-not-bridge",world.Islands.Length==2&&world.Islands[0].BodyIds.SequenceEqual(new uint[]{1,2})&&world.Islands[1].Id==3);
        var owned=world.Islands;owned[0].BodyIds[0]=99;var sleepCopy=world.SleepStates;sleepCopy[0]=default;
        Check("activity-public-copies-owned",world.Islands[0].Id==1&&world.SleepStates[0].BodyId==1);
        for(int i=0;i<20;i++)
        {
            var step=world.Step();var reordered=reverse.Step();RecordActivity("settle",world,step);
            Check("activity-author-order-"+i,world.Save().AsSpan().SequenceEqual(reverse.Save())&&step.Events.SequenceEqual(reordered.Events));
            Check("activity-contact-budget-"+i,world.Contacts.All(c=>c.PenetrationRaw<=S/2048));
        }
        Check("activity-whole-island-sleep",world.SleepStates.All(s=>s.IsSleeping)&&world.Bodies.All(b=>b.State.Velocity==default&&b.State.AngularMomentum==default));
        Check("activity-sleep-clears-accumulators",world.ContactCache.Length==0&&world.JointStates.All(j=>j.LinearImpulse==default&&j.AlignmentImpulse==default));
        var poses=world.Bodies;for(int i=0;i<4;i++)_=world.Step();Check("activity-sleep-holds-gravity",poses.SequenceEqual(world.Bodies));
        var checkpoint=world.Save();Check("activity-v3-full-save",checkpoint.AsSpan(0,8).SequenceEqual("PHYACT03"u8)&&checkpoint.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(checkpoint).Save()));
        ShapeRejected("activity-after-wake-impulse-failure",()=>world.Step(impulses:[new(1,new(32*S,0,0),new(0,16*S,0))]));
        Check("activity-after-wake-failure-retains-full-state",checkpoint.AsSpan().SequenceEqual(world.Save()));
        File.WriteAllBytes(Path.Combine(output,"activity-resume-snapshot.bin"),checkpoint);
        int start=Payload.Count;var replay=RigidDynamicsWorld.Load(checkpoint);
        for(int i=0;i<128;i++)
        {
            var result=ActivityResumeInput(world);var other=world.Tick-1==24?replay.Step(impulses:[new(1,new(0,S/4,0),default)]):replay.Step();
            Check("activity-replay-"+i,world.Save().AsSpan().SequenceEqual(replay.Save())&&result.Events.SequenceEqual(other.Events));
            if(i==0)Check("activity-input-wakes-linked-component-only",!world.SleepStates[0].IsSleeping&&!world.SleepStates[1].IsSleeping&&world.SleepStates[2].IsSleeping);
        }
        File.WriteAllText(Path.Combine(output,"activity-resume-expected.tsv"),string.Join('\n',Payload.Skip(start))+"\n",new UTF8Encoding(false));File.WriteAllBytes(Path.Combine(output,"activity-resume-final.bin"),world.Save());
        var before=world.Save();ShapeRejected("activity-input-rejection",()=>world.Step(impulses:[new(1,new(33*S,0,0),default)]));Check("activity-failure-retains-sleep-and-all-state",before.AsSpan().SequenceEqual(world.Save()));
        ShapeRejected("activity-restore-settings-reject",()=>world.Restore(new RigidDynamicsWorld(world.Bodies,world.Planes,world.Settings,world.Joints,sleep:new(QuietTicks:15)).Save()));Check("activity-restore-failure-atomic",before.AsSpan().SequenceEqual(world.Save()));
        void Mutate(string name,Action<byte[]> mutation,bool rehash=true){var b=(byte[])checkpoint.Clone();mutation(b);if(rehash)SHA256.HashData(b.AsSpan(0,b.Length-32)).CopyTo(b.AsSpan(b.Length-32));ShapeRejected(name,()=>RigidDynamicsWorld.Load(b));}
        int nested=BinaryPrimitives.ReadInt32LittleEndian(checkpoint.AsSpan(44)), sleepOffset=52+nested;
        Mutate("activity-snapshot-hash",b=>b[60]^=1,false);Mutate("activity-snapshot-version",b=>b[8]=4);
        Mutate("activity-snapshot-sleep-flag",b=>b[sleepOffset]=2);
        Mutate("activity-snapshot-counter",b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(sleepOffset+25+8),17));
        Mutate("activity-snapshot-island",b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(sleepOffset+25+4),3));
        Mutate("activity-snapshot-settings",b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(sleepOffset+17),0));
        var warm=ActivityFixture();_=warm.Step();var malformed=warm.Save();int warmLength=BinaryPrimitives.ReadInt32LittleEndian(malformed.AsSpan(44));
        Check("activity-snapshot-warm-negative-setup",warm.ContactCache.Length>0);
        BinaryPrimitives.WriteInt64LittleEndian(malformed.AsSpan(52+44),16);
        for(int i=0;i<3;i++){malformed.AsSpan(52+109+178*i+64,24).Clear();malformed.AsSpan(52+109+178*i+120,24).Clear();int state=52+warmLength+25+13*i;BinaryPrimitives.WriteUInt32LittleEndian(malformed.AsSpan(state+8),16);malformed[state+12]=1;}
        SHA256.HashData(malformed.AsSpan(52,warmLength-32)).CopyTo(malformed.AsSpan(52+warmLength-32));
        Check("activity-inner-warm-payload-valid",RigidDynamicsWorld.Load(malformed.AsSpan(52,warmLength)).ContactCache.Length>0);
        SHA256.HashData(malformed.AsSpan(0,malformed.Length-32)).CopyTo(malformed.AsSpan(malformed.Length-32));
        bool accumulatorRejected=false;try{_=RigidDynamicsWorld.Load(malformed);}catch(RigidBodyException e){accumulatorRejected=e.Code=="ACTIVITY_SLEEP_ACCUMULATOR";}Check("activity-sleeping-warm-payload-rejected",accumulatorRejected);
        ShapeRejected("activity-snapshot-truncated",()=>RigidDynamicsWorld.Load(checkpoint.AsSpan(0,checkpoint.Length-1)));
        ShapeRejected("activity-settings-rejected",()=>new RigidDynamicsWorld(world.Bodies,sleep:new(QuietTicks:0)));
        var forced=RigidDynamicsWorld.Load(checkpoint);_=forced.Step([new(1,new(S/4,0,0),default)]);Check("activity-force-wakes-component",!forced.SleepStates[0].IsSleeping&&!forced.SleepStates[1].IsSleeping&&forced.SleepStates[2].IsSleeping);
        var torqued=RigidDynamicsWorld.Load(checkpoint);_=torqued.Step([new(3,default,new(0,0,S/4))]);Check("activity-torque-wakes-island",torqued.SleepStates[0].IsSleeping&&!torqued.SleepStates[2].IsSleeping);
        var mb=new[]{ShapeBody(1,RigidGeometry.Sphere(S/4),new(0,S,0),isStatic:true),ShapeBody(2,RigidGeometry.Sphere(S/4),new(0,S,0))};
        var motor=new JointDefinition(1,JointKind.Hinge,1,2,default,default,PhysicsVector3.UnitZ,PhysicsVector3.UnitZ,PhysicsVector3.UnitX,PhysicsVector3.UnitX,MotorSpeedRaw:0,MaximumMotorTorqueRaw:S,MotorEnabled:true);
        var motorWorld=new RigidDynamicsWorld(mb,joints:[motor],sleep:new(QuietTicks:2));for(int i=0;i<8;i++)_=motorWorld.Step();Check("activity-active-motor-prevents-sleep",motorWorld.SleepStates[1].QuietTicks==0&&!motorWorld.SleepStates[1].IsSleeping);
        var merge=new RigidDynamicsWorld([ShapeBody(1,RigidGeometry.Sphere(S/4)),ShapeBody(2,RigidGeometry.Sphere(S/4),new(S,0,0))],sleep:new(QuietTicks:2));_=merge.Step();_=merge.Step();
        _=merge.Step(impulses:[new(1,new(8*S,0,0),default)]);for(int i=0;i<8;i++)_=merge.Step();Check("activity-contact-merges-and-wakes",merge.Islands.Length==1&&merge.SleepStates.All(s=>!s.IsSleeping));
        _=merge.Step(impulses:[new(1,new(-4*S,0,0),default),new(2,new(4*S,0,0),default)]);Check("activity-separation-splits-islands",merge.Islands.Length==2&&merge.SleepStates.Select(s=>s.IslandId).SequenceEqual(new uint[]{1,2}));
        // Adding an unrelated island cannot change the solved state of a joint island.
        var combined=ActivityFixture();var isolated=new RigidDynamicsWorld(combined.Bodies.Take(2),combined.Planes,combined.Settings,combined.Joints,sleep:combined.SleepConfiguration);
        for(int i=0;i<32;i++){_=combined.Step();_=isolated.Step();Check("activity-island-independence-"+i,combined.Bodies.Take(2).SequenceEqual(isolated.Bodies)&&combined.SleepStates.Take(2).SequenceEqual(isolated.SleepStates)&&combined.JointStates.SequenceEqual(isolated.JointStates));}
        // A resting sleeping body must wake on impact from an awake CCD shape.
        var capsule=RigidGeometry.Capsule(S/8,S/4);var shooter=ShapeBody(1,capsule,new(-S/2,S,0));var target=ShapeBody(2,RigidGeometry.Box(new(S/8,S/2,S/2)),new(0,S,0));
        var ccd=new RigidDynamicsWorld([shooter,target],settings:new(default,0,0,true),continuousBodies:[1],sleep:new(QuietTicks:2));
        _=ccd.Step();_=ccd.Step();Check("activity-ccd-sleep-setup",ccd.SleepStates.All(s=>s.IsSleeping));
        var shot=ccd.Step(impulses:[new(1,new(32*S,0,0),default)]);RecordActivity("ccd-wake",ccd,shot);
        Check("activity-ccd-prevents-newshape-tunnel",shot.ContinuousImpactCount>0&&ccd.Bodies[0].State.Position.XRaw<ccd.Bodies[1].State.Position.XRaw);
        Check("activity-ccd-wakes-target",!ccd.SleepStates[1].IsSleeping&&ccd.Bodies[1].State.Velocity.XRaw>0);
        Check("activity-ccd-full-save",ccd.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(ccd.Save()).Save()));
        // Lab's fixed off-centre impulse used to leave a predictive Hinge
        // accumulator invalid after position projection. Do not weaken the
        // limit validator or change v/L when refreshing that warm cache.
        var authored=Ragdoll();var doll=new RigidDynamicsWorld(authored.Bodies,authored.Planes,authored.Settings,authored.Joints,sleep:new());
        for(int i=0;i<96;i++)
        {
            var step=i==0?doll.Step(impulses:[new(1,new(S/2,S/4,0),new(0,S/8,0))]):doll.Step();RecordActivity("ragdoll-impulse-limit-cache",doll,step);
            Check("activity-ragdoll-limitcache-full-save-"+i,doll.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(doll.Save()).Save()));
            Check("activity-ragdoll-limitcache-budgets-"+i,doll.Contacts.All(c=>c.PenetrationRaw<=S/2048)&&doll.JointDiagnostics.All(j=>j.AnchorErrorRaw<=S/1024&&j.AxisErrorRaw<=S/1024));
        }
    }
}
