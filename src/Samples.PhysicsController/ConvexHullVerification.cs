using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsController;

internal static class ConvexHullVerification
{
    private const long S=Fix64.Scale;
    private static readonly List<string> checks=[];
    private static void Check(bool condition,string name)
    {if(!condition)throw new InvalidOperationException(name);checks.Add(name);}
    private static bool Refused(Action action)
    {try{action();return false;}catch(Exception e)when(e is RigidBodyException or EcsException or ArgumentException){return true;}}
    private static PhysicsVector3[] CubeVertices(long half=S/4)=>Enumerable.Range(0,8)
        .Select(i=>new PhysicsVector3((i&1)==0?-half:half,(i&2)==0?-half:half,(i&4)==0?-half:half)).ToArray();
    private static RigidGeometry Cube()=>RigidGeometry.ConvexHull(RigidConvexHull.Cook(CubeVertices()));
    private static ContactBody B(uint id,RigidGeometry geometry,PhysicsVector3 position=default,bool isStatic=false)
        =>RigidShapeMassProperties.CreateBody(id,S,geometry,position,isStatic:isStatic);
    private static Fix64 F(long value)=>Fix64.FromRaw(value);
    public static int Run(string[] args)
    {
        string output=args.SkipWhile(a=>a!="--output").Skip(1).First();
        if(Path.Exists(output))throw new ArgumentException("new output required");Directory.CreateDirectory(output);
        string? failure=null;
        try
        {
            if(args.Contains("--resume-convex-hull",StringComparer.Ordinal))
            {
                string saved=args.SkipWhile(a=>a!="--resume-convex-hull").Skip(1).First();
                string expected=args.SkipWhile(a=>a!="--expected").Skip(1).First();
                var bytes=File.ReadAllBytes(saved);var resumed=RigidDynamicsWorld.Load(bytes);
                Check(resumed.Save().AsSpan().SequenceEqual(bytes),"separate-process-hull-warm-canonical-load");
                for(int i=0;i<8;i++)resumed.Step();
                Check(resumed.Save().AsSpan().SequenceEqual(File.ReadAllBytes(expected)),"separate-process-eight-tick-hull-resume-exact");
            }
            else{Cook();ContactsAndQueries();Persistence(output);OwnedSession(output);}
        }
        catch(Exception e){failure=e.ToString();}
        using(var stream=File.Create(Path.Combine(output,"report.json")))
        using(var writer=new Utf8JsonWriter(stream,new(){Indented=true}))
        {
            writer.WriteStartObject();writer.WriteString("status",failure is null?"passed":"failed");writer.WriteNumber("processId",Environment.ProcessId);
            writer.WriteNumber("checks",checks.Count);writer.WriteStartArray("results");foreach(var name in checks)writer.WriteStringValue(name);writer.WriteEndArray();
            if(failure is null)writer.WriteNull("failure");else writer.WriteString("failure",failure);
            writer.WriteString("scope","Targeted Windows CoreCLR Convex Hull Cook, analytic inertia, contacts, Query, CCD, nested persistence and owned ECS. No full old matrix or shipping certification.");writer.WriteEndObject();
        }
        Console.WriteLine($"Convex Hull: {checks.Count} checks; {failure??"passed"}");return failure is null?0:1;
    }
    private static void Cook()
    {
        var input=CubeVertices();var hull=RigidConvexHull.Cook(input);var original=hull.Vertices;
        input[0]=default;var exposed=hull.Vertices;exposed[0]=default;
        Check(hull.Vertices.SequenceEqual(original)&&hull.Vertices.Length==8&&hull.Triangles.Length==12,"cook-owned-cube-vertices-and-twelve-triangles");
        var reordered=RigidConvexHull.Cook(CubeVertices().Reverse().Concat([default,CubeVertices()[0]]));
        Check(hull.Equals(reordered)&&hull.Triangles.SequenceEqual(reordered.Triangles),"cook-order-duplicate-interior-point-canonical-features");
        var shifted=RigidConvexHull.Cook(CubeVertices().Select(v=>v+new PhysicsVector3(S,2*S,-S)));
        Check(shifted.SourceCenterOfMass==new PhysicsVector3(S,2*S,-S)&&shifted.Equals(hull),"cook-source-center-and-recentered-solid");
        Check(hull.Equals(RigidConvexHull.FromCanonicalVertices(hull.Vertices))
            &&Refused(()=>RigidConvexHull.FromCanonicalVertices(hull.Vertices.Reverse())),"canonical-restore-without-second-recenter");
        Check(RigidConvexHull.Load(hull.Save()).Save().AsSpan().SequenceEqual(hull.Save()),"hull-asset-canonical-byte-roundtrip");
        long diagonal=(S+12)/24;var cube=RigidGeometry.ConvexHull(hull).UnitInertia;
        Check(cube.M11Raw==diagonal&&cube.M22Raw==diagonal&&cube.M33Raw==diagonal
            &&cube.M12Raw==0&&cube.M13Raw==0&&cube.M23Raw==0,"analytic-uniform-cube-volume-inertia");
        var tetra=RigidGeometry.ConvexHull(RigidConvexHull.Cook([new(S,0,0),new(0,S,0),new(0,0,S),new(-S,-S,-S)]));
        Check(Math.Abs(tetra.UnitInertia.M11Raw-(S+2)/5)<=1&&Math.Abs(tetra.UnitInertia.M22Raw-(S+2)/5)<=1
            &&Math.Abs(tetra.UnitInertia.M33Raw-(S+2)/5)<=1&&Math.Abs(tetra.UnitInertia.M12Raw+(S+10)/20)<=1
            &&tetra.UnitInertia.M12Raw==tetra.UnitInertia.M13Raw&&tetra.UnitInertia.M12Raw==tetra.UnitInertia.M23Raw,"analytic-tetrahedron-full-tensor-offdiagonal");
        Check(Refused(()=>RigidConvexHull.Cook([default,new(S,0,0),new(0,S,0),new(S,S,0)]))
            &&Refused(()=>RigidConvexHull.Cook(Enumerable.Repeat(default(PhysicsVector3),33)))
            &&Refused(()=>RigidConvexHull.Cook([new(5*S,0,0),new(0,S,0),new(0,0,S),default])),"cook-degenerate-count-and-coordinate-refusal");
        Check(RigidGeometry.Compound([new(1,Cube(),default,PhysicsQuaternion.Identity,S)]).ContainsConvexHull
            &&Refused(()=>new RigidGeometry(RigidGeometryKind.ConvexHull,default)),"hull-requires-owned-cook-and-compound-child-supported");
    }
    private static void ContactsAndQueries()
    {
        var hull=B(1,Cube());var other=B(2,RigidGeometry.Box(new(S/4,S/4,S/4)),new(3*S/8,0,0));
        var contacts=RigidShapeCollision.Between(hull,other);
        Check(contacts.Length>0&&contacts.All(c=>c.Normal.XRaw>S-1024&&Math.Abs(c.PenetrationRaw-S/8)<1024),"analytic-hull-box-face-normal-and-depth");
        Check(contacts.SequenceEqual(RigidShapeCollision.Between(other,hull)),"contact-body-order-canonical");
        Check(RigidShapeCollision.Between(hull,B(2,Cube(),new(3*S/8,0,0))).Length>0,"hull-hull-solid-contact");
        Check(RigidShapeCollision.Between(hull,B(2,RigidGeometry.Sphere(S/8),new(5*S/16,0,0))).Length>0
            &&RigidShapeCollision.Between(hull,B(2,RigidGeometry.Capsule(S/8,S/4),new(5*S/16,0,0))).Length>0,"hull-sphere-and-capsule-contact");
        Check(RigidShapeCollision.AgainstPlane(hull,new(100,PhysicsVector3.UnitY,0)).Length>0,"hull-plane-vertex-manifold");
        var world=new RigidDynamicsWorld([B(1,Cube(),new(2*S,0,0),true)]);var before=world.Save();
        var ray=world.Queries.RaycastAll(default,PhysicsVector3.UnitX,F(4*S)).Single();
        Check(ray.DistanceRaw==7*S/4&&ray.Point==new PhysicsVector3(7*S/4,0,0)&&ray.Normal==-PhysicsVector3.UnitX,"analytic-hull-ray-face-distance-normal");
        Check(world.Queries.RaycastAll(new(2*S,0,0),PhysicsVector3.UnitX,F(0)).Single().StartedInside,"hull-zero-ray-inside-solid");
        Check(world.Queries.CheckOverlap(RigidQueryShape.FromBody(B(2,Cube(),new(2*S,0,0))))
            &&!world.Queries.CheckOverlap(RigidQueryShape.Sphere(default,F(S/8))),"hull-overlap-inside-and-separated");
        var tetra=RigidGeometry.ConvexHull(RigidConvexHull.Cook([new(S/2,0,0),new(0,S/2,0),new(0,0,S/2),new(-S/2,-S/2,-S/2)]));
        var tetraWorld=new RigidDynamicsWorld([B(1,tetra,isStatic:true)]);
        Check(!tetraWorld.Queries.CheckOverlap(RigidQueryShape.Sphere(new(S/4,S/4,S/4),F(S/8))),"tetrahedron-aabb-corner-is-not-solid");
        var castWorld=new RigidDynamicsWorld([B(1,Cube(),isStatic:true)]);
        var cast=castWorld.Queries.ShapeCastAll(RigidQueryShape.FromBody(B(2,Cube(),new(-9*S/16,0,0))),new(S/8,0,0)).Single();
        Check(!cast.StartedInside&&cast.ProximityBand&&Math.Abs(cast.FractionRaw-S/2)<131072,"short-hull-cast-certified-proximity-band");
        Check(before.AsSpan().SequenceEqual(world.Save()),"hull-queries-preserve-full-world");
        var mesh=RigidStaticMesh.Cook([new(1,new(-S,0,-S),new(-S,0,S),new(S,0,-S)),new(2,new(S,0,-S),new(-S,0,S),new(S,0,S))]);
        var meshWorld=new RigidDynamicsWorld([B(1,Cube(),new(0,S/8,0))],meshes:[new(100,mesh,default)]);
        Check(meshWorld.Contacts.Any(c=>c.BodyB==100)&&meshWorld.Queries.CheckOverlap(RigidQueryShape.FromBody(B(2,Cube()))),"hull-static-mesh-contact-and-overlap");
        var cornerMesh=RigidStaticMesh.Cook([new(1,new(-S/4,15*S/64,S/2),new(S/2,15*S/64,-S/4),new(-S/4,15*S/64,-S/4))]);
        var corner=new RigidDynamicsWorld([B(1,Cube(),new(S/4,0,S/4))],meshes:[new(100,cornerMesh,default)]).Contacts;
        Check(corner.Length>=3&&corner.Select(c=>c.FeatureId).Distinct().Count()==corner.Length,"clipped-triangle-corner-keeps-distinct-contact-features");
        var moving=RigidShapeMassProperties.CreateBody(1,S,Cube(),new(0,5*S/16,0),new(0,-32*S,0));
        var pointwise=new RigidDynamicsWorld([moving],[new(100,PhysicsVector3.UnitY,0)],continuousBodies:[1]);var pointwiseBefore=pointwise.Save();
        Check(Refused(()=>pointwise.Step())&&pointwise.Save().AsSpan().SequenceEqual(pointwiseBefore),"pointwise-fast-corner-angular-bound-refusal-is-atomic");
        var ccd=new RigidDynamicsWorld([moving],[new(100,PhysicsVector3.UnitY,0)],continuousBodies:[1],contactManifoldCcd:true);
        var step=ccd.Step();Check(step.ContinuousImpactCount>0&&ccd.Bodies[0].State.Position.YRaw>=S/4-8192,"hull-plane-ccd-prevents-crossing");
        var near=RigidConvexHull.Cook([new(S,0,0),new(-S,S/8192,0),new(0,S,S),new(0,S,-S)]);
        var nearGeometry=RigidGeometry.ConvexHull(near);
        var rotating=RigidShapeMassProperties.CreateBody(1,S,nearGeometry,new(0,near.SourceCenterOfMass.YRaw,0),
            angularMomentum:nearGeometry.UnitInertia.Transform(new(0,0,S/16)));
        var rest=new RigidDynamicsWorld([rotating],[new(100,PhysicsVector3.UnitY,0)],continuousBodies:[1],contactManifoldCcd:true);
        var restBefore=rest.Save();
        try{Check(rest.Step().ContinuousImpactCount>0,"rotating-hull-next-vertex-impact-detected");}
        catch(RigidBodyException e)when(e.Code=="SHAPE_SWEEP_INITIAL_ROTATION_PROXIMITY")
        {Check(rest.Save().AsSpan().SequenceEqual(restBefore),"rotating-hull-unresolved-proximity-refused-atomically");}
    }
    private static void Persistence(string output)
    {
        var old=new RigidDynamicsWorld([B(1,RigidGeometry.Box(new(S/4,S/4,S/4)))]).Save();
        Check(old.AsSpan(0,8).SequenceEqual("PHYSHAP2"u8)&&RigidDynamicsWorld.Load(old).Save().AsSpan().SequenceEqual(old),"old-shape-v2-format-retained");
        var initial=new RigidDynamicsWorld([B(1,Cube(),new(0,S/4,0))],[new(100,PhysicsVector3.UnitY,0)],
            new(new(0,-2*S,0),0,S/2,true),sleep:new SleepSettings(),
            collision:new([new(1,1,uint.MaxValue,false)]),materials:[new(1,new(S/2,S/4,0))]);
        for(int i=0;i<8;i++)initial.Step();
        var saved=initial.Save();File.WriteAllBytes(Path.Combine(output,"warm.world"),saved);
        var resumed=RigidDynamicsWorld.Load(saved);
        Check(resumed.Save().AsSpan().SequenceEqual(saved)&&resumed.Bodies[0].Geometry!.Equals(Cube()),"material-filter-sleep-hull-complete-roundtrip");
        Check(initial.ContactCache.Length>0,"hull-contact-cache-persisted");
        for(int i=0;i<8;i++){initial.Step();resumed.Step();}
        Check(initial.Save().AsSpan().SequenceEqual(resumed.Save()),"warm-hull-eight-tick-resume-exact");
        File.WriteAllBytes(Path.Combine(output,"final.world"),initial.Save());
        var simple=new RigidDynamicsWorld([B(1,Cube())]).Save();
        Check(simple.AsSpan(0,8).SequenceEqual("PHYCVX29"u8),"hull-dedicated-fingerprinted-shape-format");
        var changed=(byte[])simple.Clone();changed[0]^=1;
        Check(Refused(()=>RigidDynamicsWorld.Load(changed)),"corrupt-hull-save-refused");
        var wrongCount=(byte[])simple.Clone();BinaryPrimitives.WriteUInt32LittleEndian(wrongCount.AsSpan(283),33);
        SHA256.HashData(wrongCount.AsSpan(0,wrongCount.Length-32)).CopyTo(wrongCount.AsSpan(wrongCount.Length-32));
        Check(Refused(()=>RigidDynamicsWorld.Load(wrongCount)),"rehashed-hull-vertex-count-refused");
        var a=B(1,Cube());var b=B(2,RigidGeometry.Sphere(S/4),new(S,0,0),true);
        var joint=new JointDefinition(7,JointKind.Fixed,1,2,new(S,0,0),default,default,default,default,default){Advanced=JointAdvancedSettings.Fixed(PhysicsQuaternion.Identity,PhysicsQuaternion.Identity)};
        var jointWorld=new RigidDynamicsWorld([a,b],joints:[joint],jointTypes:true,materials:[]);
        var jointBytes=jointWorld.Save();Check(RigidDynamicsWorld.Load(jointBytes).Save().AsSpan().SequenceEqual(jointBytes),"joint28-material27-hull-envelope-roundtrip");
        var kinematic=RigidShapeMassProperties.CreateKinematicBody(1,S,Cube(),default);
        var kineticWorld=new RigidDynamicsWorld([kinematic,B(2,RigidGeometry.Sphere(S/4),new(S/2,0,0),true)],
            collision:new([new(2,1,uint.MaxValue,true)]),kinematicBodies:[1]);
        kineticWorld.SetKinematicTargets([new(1,new(S/64,0,0),PhysicsQuaternion.Identity)]);var kineticBytes=kineticWorld.Save();
        var kineticCopy=RigidDynamicsWorld.Load(kineticBytes);Check(kineticCopy.Save().AsSpan().SequenceEqual(kineticBytes),"kinematic-hull-pending-target-filter-roundtrip");
        kineticWorld.Step();kineticCopy.Step();Check(kineticCopy.Save().AsSpan().SequenceEqual(kineticWorld.Save())
            &&kineticWorld.TriggerPairs.Length>0,"kinematic-hull-trigger-step-resume-exact");
    }
    private static void OwnedSession(string output)
    {
        EntityId E(uint id)=>ControllerScene.Entity(id);
        var owner=new MutableRigidSession(new([B(1,RigidGeometry.Sphere(S/4),new(-2*S,0,0),true)]),[new(E(1),1)]);
        owner.QueueCreateBody(new(E(2),"Convex test",[]),new(B(2,Cube(),new(2*S,0,0))));
        var pending=owner.Save();var copy=MutableRigidSession.Load(pending);
        Check(copy.Save().AsSpan().SequenceEqual(pending)&&copy.PendingCount==1,"owned-ecs-hull-pending-save");
        owner.Step();copy.Step();Check(owner.Save().AsSpan().SequenceEqual(copy.Save()),"owned-ecs-hull-create-step-and-pose");
        var hit=owner.PhysicsQueries.RaycastAll(default,PhysicsVector3.UnitX,F(4*S)).Single();
        Check(hit.Owner.Entity==E(2)&&hit.Owner.ColliderId==2&&owner.TryGetHandle(E(2),out var handle)&&hit.Owner.Handle==handle,"owned-ecs-hull-query-full-lifetime");
        var committed=owner.Save();owner.QueueDestroy(hit.Owner.Handle);owner.Step();
        Check(!owner.PhysicsQueries.AnyRaycast(default,PhysicsVector3.UnitX,F(4*S)),"owned-hull-destroy-removes-query-target");
        File.WriteAllBytes(Path.Combine(output,"pending.session"),pending);File.WriteAllBytes(Path.Combine(output,"committed.session"),committed);
        Check(Refused(()=>new DynamicCapsuleControllerWorld(new RigidDynamicsWorld([B(1,Cube())]),new(1))),"controller-unsupported-hull-explicit-refusal");
    }
}
