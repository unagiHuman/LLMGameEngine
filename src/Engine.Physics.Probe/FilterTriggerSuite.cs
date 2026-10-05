using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Physics;

internal static partial class Program
{
    private static void FilterRecord(string name,RigidDynamicsWorld world,DynamicsStepResult result)
    {
        var bytes=world.Save();
        Payload.Add("filter-trigger\t"+name+"\t"+world.Tick+"\t"+Convert.ToHexStringLower(SHA256.HashData(bytes))+"\t"+Convert.ToBase64String(bytes)+"\t"+
            string.Join(';',result.TriggerEvents.Select(e=>$"{e.Tick},{e.Pair.ColliderA},{e.Pair.ColliderB},{(uint)e.Kind}"))+"\t"+
            string.Join(';',result.Events.Select(e=>$"{e.Substep},{ShapeContacts([e.Contact])},{e.NormalImpulseRaw},{V(e.TangentImpulse)},{e.Continuous},{e.ProximityBand}")));
    }
    private static void FilterReject(string name,RigidDynamicsWorld world,Action action,string? code=null)
    {
        var before=world.Save();string observed="none";
        try{action();}catch(RigidBodyException e){observed=e.Code;}
        Check(name+"-reject",observed!="none"&&(code is null||code==observed));
        Check(name+"-atomic",before.AsSpan().SequenceEqual(world.Save()));
        Payload.Add("filter-reject\t"+name+"\t"+observed+"\t"+Convert.ToHexStringLower(SHA256.HashData(before)));
    }
    private static RigidDynamicsWorld FilterResumeFixture(bool reverse=false)
    {
        var sphere=RigidGeometry.Sphere(S/8);
        ContactBody[] bodies=[ShapeBody(1,sphere,new(-3*S/4,S/8,0),velocity:new(S,0,0)),
            ShapeBody(2,sphere,new(4*S,S,0)),ShapeBody(3,sphere,new(3*S,2*S,0),isStatic:true),ShapeBody(4,sphere,new(3*S,2*S,0)),
            ShapeBody(100,RigidGeometry.Box(new(S/4,S,S)),new(0,S,0),isStatic:true),ShapeBody(5,sphere,new(1024*S,S,0))];
        var joint=new JointDefinition(7,JointKind.Hinge,3,4,default,default,PhysicsVector3.UnitY,PhysicsVector3.UnitY,PhysicsVector3.UnitX,PhysicsVector3.UnitX,
            MotorSpeedRaw:S/8,MaximumMotorTorqueRaw:S/8,MotorEnabled:true);
        ColliderCollisionFilter[] filters=[new(100,1,uint.MaxValue,true),new(200,1,uint.MaxValue,true)];
        return new(reverse?bodies.Reverse():bodies,settings:new(default,0,0,true),joints:[joint],continuousBodies:[1],sleep:new(QuietTicks:8),
            meshes:[new(200,MeshFloor(),default)],collision:new(reverse?filters.Reverse():filters));
    }
    private static DynamicsStepResult FilterResumeInput(RigidDynamicsWorld world)
    {
        var result=FilterAdvance(world);
        FilterRecord("resume",world,result);return result;
    }
    private static DynamicsStepResult FilterAdvance(RigidDynamicsWorld world) => world.Step(
        wrenches:[new(4,default,new(0,-S/8,0))],impulses:world.Tick==64?[new(2,new(S/4,0,0),default)]:null);
    private static void FilterTriggerSuite(string output)
    {
        FilterBypassSuite();TriggerBoundarySuite();
        var world=FilterResumeFixture();var reversed=FilterResumeFixture(true);
        for(int i=0;i<40;i++)
        {
            var a=FilterAdvance(world);var b=FilterAdvance(reversed);Check("filter-order-"+i,world.Save().AsSpan().SequenceEqual(reversed.Save())&&a.TriggerEvents.SequenceEqual(b.TriggerEvents));
        }
        Check("filter-resume-nonzero-state",world.TriggerPairs.Contains(new(1,100))&&world.TriggerPairs.Contains(new(1,200))&&world.JointStates.Any(j=>j.MotorImpulseRaw!=0)&&world.SleepStates.Any(s=>s.IsSleeping));
        var checkpoint=world.Save();File.WriteAllBytes(Path.Combine(output,"filter-trigger-resume-snapshot.bin"),checkpoint);
        FilterReject("trigger-nonzero-state-late-failure",world,()=>world.Step(wrenches:[new(4,default,new(0,-S/8,0))],impulses:[new(5,new(2*S,0,0),default)]),"DYNAMICS_BOUNDS");
        var copy=RigidDynamicsWorld.Load(checkpoint);Check("filter-resume-canonical",copy.Save().AsSpan().SequenceEqual(checkpoint));
        int start=Payload.Count;bool exit=false,stay=false;
        for(int i=0;i<128;i++)
        {
            var a=FilterResumeInput(world);var b=FilterAdvance(copy);
            exit|=a.TriggerEvents.Any(e=>e.Pair==new TriggerPair(1,100)&&e.Kind==TriggerEventKind.Exit);
            stay|=a.TriggerEvents.Any(e=>e.Pair==new TriggerPair(1,100)&&e.Kind==TriggerEventKind.Stay);
            Check("filter-replay-"+i,world.Save().AsSpan().SequenceEqual(copy.Save())&&a.TriggerEvents.SequenceEqual(b.TriggerEvents)&&a.Events.SequenceEqual(b.Events));
        }
        Check("trigger-suffix-stay-exit",stay&&exit);
        File.WriteAllText(Path.Combine(output,"filter-trigger-resume-expected.tsv"),string.Join('\n',Payload.Skip(start))+"\n",new UTF8Encoding(false));
        File.WriteAllBytes(Path.Combine(output,"filter-trigger-resume-final.bin"),world.Save());
        FilterReject("trigger-invalid-impulse",world,()=>world.Step(impulses:[new(1,new(33*S,0,0),default)]),"DYNAMICS_BOUNDS");
        FilterSnapshotSuite(world,checkpoint);
    }
    private static void FilterBypassSuite()
    {
        for(int mode=0;mode<3;mode++)for(int kind=0;kind<8;kind++)
        {
            bool trigger=mode==0;var filters=new[]{new ColliderCollisionFilter(100,mode==2?2u:1u,mode==2?2u:uint.MaxValue,trigger)};
            var disabled=mode==1?new[]{new DisabledCollisionPair(100,1)}:[];
            var config=new RigidCollisionConfiguration(filters,disabled);
            bool legacy=kind<3,mesh=kind==5||kind==7,plane=kind==0||kind==4;
            var geometry=kind==6||kind==7?RigidGeometry.Capsule(S/8,S/4):RigidGeometry.Sphere(S/8);
            ContactBody mover=legacy?new(new(new(1,RigidShape.Sphere,S,new(S/8,0,0)),new(S/4,0,0),new(-32*S,0,0),PhysicsQuaternion.Identity,default)):
                ShapeBody(1,geometry,new(S/4,0,0),velocity:new(-32*S,0,0));
            var bodies=new List<ContactBody>{mover};RigidPlane[] planes=plane?[new(100,PhysicsVector3.UnitX,0)]:[];
            RigidStaticMeshCollider[] meshes=mesh?[new(100,MeshCcdWall(),default)]:[];
            if(!mesh&&!plane)bodies.Add(legacy?new(new(new(100,kind==1?RigidShape.Sphere:RigidShape.Box,S,kind==1?new(S/8,0,0):new(S/8,S,S)),default,default,PhysicsQuaternion.Identity,default),true):
                ShapeBody(100,RigidGeometry.Box(new(S/8,S,S)),default,isStatic:true));
            var world=new RigidDynamicsWorld(bodies,planes,continuousBodies:[1],sleep:new(QuietTicks:2),meshes:meshes,collision:config);
            var step=world.Step();string name=$"filter-bypass-{mode}-{kind}";
            Check(name+"-free-analytic",world.Bodies[0].State.Position==new PhysicsVector3(-S/4,0,0)&&world.Bodies[0].State.Velocity==mover.State.Velocity&&world.Bodies[0].State.AngularMomentum==default);
            Check(name+"-no-physical",step.Events.Length==0&&step.ContinuousImpactCount==0&&world.Contacts.Length==0&&world.ContactCache.Length==0);
            Check(name+"-snapshot",world.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(world.Save()).Save()));FilterRecord(name,world,step);
        }
        var mutual=new RigidCollisionConfiguration([new(1,1,2),new(100,2,1)]);
        var positive=new RigidDynamicsWorld([ShapeBody(1,RigidGeometry.Sphere(S/8),new(S/4,0,0),velocity:new(-32*S,0,0))],
            [new(100,PhysicsVector3.UnitX,0)],continuousBodies:[1],collision:mutual);
        Check("filter-mutual-mask-positive-control",positive.Step().ContinuousImpactCount>0);
        var rotating=ShapeBody(1,RigidGeometry.Capsule(S/8,S/2),new(0,5*S/8,0));
        rotating=rotating with { State=rotating.State with { AngularMomentum=new(0,0,JointCcdInertiaZ(rotating)) } };
        var strictMesh=new RigidStaticMeshCollider(100,MeshFloor(),default);
        var solid=new RigidDynamicsWorld([rotating],continuousBodies:[1],meshes:[strictMesh]);
        FilterReject("filter-unsupported-solid-control",solid,()=>solid.Step(),"SHAPE_SWEEP_INITIAL_ROTATION_PROXIMITY");
        for(int mode=0;mode<2;mode++)
        {
            var c=mode==0?new RigidCollisionConfiguration([new(100,1,0)]):new(disabledPairs:[new(1,100)]);
            var bypass=new RigidDynamicsWorld([rotating],continuousBodies:[1],meshes:[strictMesh],collision:c);var step=bypass.Step();
            Check("filter-unsupported-mesh-bypass-"+mode,step.Events.Length==0&&step.ContinuousImpactCount==0&&bypass.Bodies[0].State.AngularMomentum==rotating.State.AngularMomentum&&bypass.Bodies[0].State.Orientation!=rotating.State.Orientation);
            FilterRecord("unsupported-mesh-bypass-"+mode,bypass,step);
        }
        var jointWorld=FilterResumeFixture();for(int i=0;i<12;i++)FilterAdvance(jointWorld);
        Check("filter-joint-remains-physical",jointWorld.JointDiagnostics.All(j=>j.AnchorErrorRaw<=S/1024)&&jointWorld.JointStates.Any(j=>j.MotorImpulseRaw!=0));
        var owned=new[]{new ColliderCollisionFilter(1,1,uint.MaxValue,true)};var configuration=new RigidCollisionConfiguration(owned);
        owned[0]=new(1,2,0);var exposed=configuration.Filters;exposed[0]=new(1,4,0);
        Check("filter-authoring-and-public-ownership",configuration.Filters[0]==new ColliderCollisionFilter(1,1,uint.MaxValue,true));
        FilterReject("filter-zero-layer",jointWorld,()=>{_=new RigidCollisionConfiguration([new(1,0,0)]);},"FILTER_METADATA");
        FilterReject("filter-multiple-layer",jointWorld,()=>{_=new RigidCollisionConfiguration([new(1,3,0)]);},"FILTER_METADATA");
        FilterReject("filter-duplicate-metadata",jointWorld,()=>{_=new RigidCollisionConfiguration([new(1,1,0),new(1,1,0)]);},"FILTER_METADATA");
        FilterReject("filter-duplicate-pair",jointWorld,()=>{_=new RigidCollisionConfiguration(disabledPairs:[new(1,100),new(100,1)]);},"FILTER_PAIR");
        FilterReject("filter-unknown-id",jointWorld,()=>{_=new RigidDynamicsWorld(jointWorld.Bodies,collision:new([new(999,1,0)]));},"FILTER_UNKNOWN_ID");
    }
    private static void TriggerBoundarySuite()
    {
        var g=RigidGeometry.Sphere(S/8);var trigger=ShapeBody(100,RigidGeometry.Box(new(S/4,S,S)),default,isStatic:true);
        foreach(long gap in new[]{-S/8,0L,1L})
        {
            var b=ShapeBody(1,g,new(3*S/8+gap,0,0));var w=new RigidDynamicsWorld([b,trigger],collision:new([new(100,1,uint.MaxValue,true)]));
            Check("trigger-tick0-empty-"+gap,w.TriggerPairs.Length==0);
            var step=w.Step();Check("trigger-exact-boundary-"+gap,step.TriggerEvents.Length==(gap<=0?1:0));
            if(gap<=0)Check("trigger-stay-boundary-"+gap,w.Step().TriggerEvents.Single().Kind==TriggerEventKind.Stay);
        }
        var compound=RigidGeometry.Compound([new(9,g,new(0,S/4,0),PhysicsQuaternion.Identity,S),new(27,g,new(0,-S/4,0),PhysicsQuaternion.Identity,S)]);
        var deep=new RigidDynamicsWorld([ShapeBody(1,compound,default,isStatic:true),trigger],sleep:new(QuietTicks:2),collision:new([new(100,1,uint.MaxValue,true)]));
        Check("trigger-static-compound-root-dedup",deep.Step().TriggerEvents.SequenceEqual(new[]{new TriggerEvent(1,new(1,100),TriggerEventKind.Enter)}));
        // The off-centre chord is shorter than the 1/2m Tick displacement;
        // both endpoints are outside, although the continuous path overlaps.
        var fast=new RigidDynamicsWorld([ShapeBody(1,g,new(-S/4,S/8,0),velocity:new(32*S,0,0)),ShapeBody(100,g,default,isStatic:true)],continuousBodies:[1],collision:new([new(100,1,uint.MaxValue,true)]));
        var pass=fast.Step();Check("trigger-fast-pass-is-tick-sampled",pass.TriggerEvents.Length==0&&fast.TriggerPairs.Length==0&&pass.ContinuousImpactCount==0);
        var asleep=new RigidDynamicsWorld([ShapeBody(1,g,default),ShapeBody(2,g,default),trigger],sleep:new(QuietTicks:2),collision:new([new(100,1,uint.MaxValue,true)], [new(1,2)]));
        asleep.Step();asleep.Step();Check("trigger-static-does-not-bridge-islands",asleep.Islands.Length==2&&asleep.SleepStates.Where(s=>s.BodyId!=100).All(s=>s.IsSleeping));
        var awake=asleep.Step(impulses:[new(1,new(S/8,0,0),default)]);Check("trigger-does-not-wake-neighbour",asleep.SleepStates.Single(s=>s.BodyId==2).IsSleeping&&awake.TriggerEvents.Any(e=>e.Kind==TriggerEventKind.Stay));
        var meshSleep=new RigidDynamicsWorld([ShapeBody(1,RigidGeometry.Capsule(S/4,S/2),new(0,-S/8,0))],continuousBodies:[1],sleep:new(QuietTicks:2),
            meshes:[new(200,MeshFloor(),default)],collision:new([new(200,1,uint.MaxValue,true)]));
        var meshEnter=meshSleep.Step();meshSleep.Step();
        Check("trigger-deep-capsule-mesh-exact",meshEnter.TriggerEvents.Single().Kind==TriggerEventKind.Enter&&meshSleep.TriggerPairs.SequenceEqual(new[]{new TriggerPair(1,200)}));
        Check("trigger-mesh-does-not-block-sleep",meshSleep.SleepStates.Single().IsSleeping&&meshSleep.Contacts.Length==0&&meshSleep.ContactCache.Length==0);
        Check("trigger-deep-mesh-sleep-self-save",meshSleep.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(meshSleep.Save()).Save()));
        var late=new RigidDynamicsWorld([ShapeBody(1,g,new(1024*S,0,0),velocity:new(S,0,0)),ShapeBody(2,g,default),trigger],collision:new([new(100,1,uint.MaxValue,true)]));
        FilterReject("trigger-late-drift-failure",late,()=>late.Step(),"DYNAMICS_BOUNDS");
    }
    private static void FilterSnapshotSuite(RigidDynamicsWorld world,byte[] checkpoint)
    {
        void Mutate(string name,Action<byte[]> mutate,string? code=null)
        {var b=(byte[])checkpoint.Clone();mutate(b);SHA256.HashData(b.AsSpan(0,b.Length-32)).CopyTo(b,b.Length-32);FilterReject(name,world,()=>world.Restore(b),code);}
        Mutate("filter-snapshot-count",b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(44),97),"DYNAMICS_SNAPSHOT_COUNT");
        Mutate("filter-snapshot-flag",b=>b[72]=2,"DYNAMICS_SNAPSHOT_FLAG");
        Mutate("filter-snapshot-layer",b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(64),3),"FILTER_METADATA");
        Mutate("filter-snapshot-owner",b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(60),99),"FILTER_UNKNOWN_ID");
        int nf=BinaryPrimitives.ReadInt32LittleEndian(checkpoint.AsSpan(44)),nd=BinaryPrimitives.ReadInt32LittleEndian(checkpoint.AsSpan(48));
        int pairOffset=60+13*nf+8*nd;
        Mutate("trigger-snapshot-active-owner",b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(pairOffset+4),99),"TRIGGER_SNAPSHOT_STATE");
        var foreign=new RigidDynamicsWorld(world.Bodies,world.Planes,world.Settings,world.Joints,world.ContinuousBodies,world.SleepConfiguration,world.Meshes, new(world.CollisionConfiguration!.Filters, [new(1,100)]));
        FilterReject("filter-restore-topology",world,()=>world.Restore(foreign.Save()),"DYNAMICS_SNAPSHOT_TOPOLOGY");
        var supported=new RigidDynamicsWorld([ShapeBody(1,RigidGeometry.Sphere(S/8),new(0,S/8,0))],[new(100,PhysicsVector3.UnitY,0)],new(new(0,-8*S,0),0,0,true),collision:new([new(1,1,uint.MaxValue)]));
        supported.Step();Check("filter-cache-corruption-fixture",supported.ContactCache.Length>0);
        var bytes=supported.Save();bytes[72]=1;SHA256.HashData(bytes.AsSpan(0,bytes.Length-32)).CopyTo(bytes,bytes.Length-32);
        FilterReject("trigger-rehashed-physical-cache",supported,()=>supported.Restore(bytes));
    }
}
