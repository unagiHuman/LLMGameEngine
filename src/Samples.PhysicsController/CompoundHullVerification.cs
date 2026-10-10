using System.Buffers.Binary;
using System.Security.Cryptography;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Samples.PhysicsController;

// Targeted numeric checks; the parent fixture owns the process, build, report and repeat runs.
internal static class CompoundHullVerification
{
    private const long S=Fix64.Scale;
    public static IReadOnlyList<string> Run(string output)
    {
        var checks=new List<string>();
        void Check(bool condition,string name){if(!condition)throw new InvalidOperationException(name);checks.Add(name);}
        static bool Refused(Action action){try{action();return false;}catch(RigidBodyException){return true;}}
        PhysicsVector3[] Points()=>Enumerable.Range(0,8).Select(i=>new PhysicsVector3((i&1)==0?-S/4:S/4,(i&2)==0?-S/4:S/4,(i&4)==0?-S/4:S/4)).ToArray();
        var hull=RigidGeometry.ConvexHull(RigidConvexHull.Cook(Points()));var primitive=RigidGeometry.Box(new(S/4,S/4,S/4));
        RigidGeometry Pair(RigidGeometry g)=>RigidGeometry.Compound([new(21,g,new(-S/2,0,0),PhysicsQuaternion.Identity,S),new(12,g,new(S/2,0,0),PhysicsQuaternion.Identity,S)]);
        ContactBody Body(uint id,RigidGeometry g,PhysicsVector3 p=default,bool fixedBody=false)=>RigidShapeMassProperties.CreateBody(id,S,g,p,isStatic:fixedBody);
        var oldGeometry=Pair(primitive);var old=new RigidDynamicsWorld([Body(1,oldGeometry)]).Save();
        using(var bytes=new MemoryStream())
        {
            using(var w=new BinaryWriter(bytes,System.Text.Encoding.UTF8,true))
            {
                w.Write(4u);w.Write(0L);w.Write(0L);w.Write(0L);w.Write(2);
                foreach(var child in oldGeometry.Children)
                {
                    w.Write(child.Id);w.Write(2u);w.Write(S/4);w.Write(S/4);w.Write(S/4);
                    w.Write(child.LocalPosition.XRaw);w.Write(0L);w.Write(0L);w.Write(0L);w.Write(0L);w.Write(0L);w.Write(S);w.Write(S);
                }
            }
            Check(old.AsSpan(0,8).SequenceEqual("PHYSHAP2"u8)&&old.AsSpan(255,224).SequenceEqual(bytes.ToArray())
                &&RigidDynamicsWorld.Load(old).Save().AsSpan().SequenceEqual(old),"compound-hull-old-primitive-format-and-geometry-bytes-retained");
        }
        var oldHull=new RigidDynamicsWorld([Body(1,hull)]).Save();
        Check(oldHull.AsSpan(0,8).SequenceEqual("PHYCVX29"u8)&&RigidDynamicsWorld.Load(oldHull).Save().AsSpan().SequenceEqual(oldHull),"compound-hull-single-hull-v29-retained");
        var geometry=Pair(hull);var body=Body(1,geometry);var world=new RigidDynamicsWorld([body]);var saved=world.Save();
        Check(geometry.ContainsConvexHull&&world.ConvexHullProfileEnabled&&world.CompoundHullProfileEnabled&&saved.AsSpan(0,8).SequenceEqual("PHYCVX30"u8)
            &&RigidDynamicsWorld.Load(saved).Save().AsSpan().SequenceEqual(saved),"compound-hull-v30-canonical-child-vertices-restored");
        Check(geometry.UnitInertia.M11Raw==hull.UnitInertia.M11Raw&&geometry.UnitInertia.M22Raw==hull.UnitInertia.M22Raw+S/4
            &&geometry.UnitInertia.M33Raw==hull.UnitInertia.M33Raw+S/4&&geometry.UnitInertia.M12Raw==0,"compound-hull-analytic-child-mass-and-parallel-axis");
        var tetra=RigidGeometry.ConvexHull(RigidConvexHull.Cook([new(S,0,0),new(0,S,0),new(0,0,S),new(-S,-S,-S)]));
        var q=new PhysicsQuaternion(0,0,3037000500,3037000500).Canonicalize();
        var rotated=RigidGeometry.Compound([new(7,tetra,default,q,S)]);
        Check(rotated.UnitInertia.M12Raw>0&&rotated.UnitInertia.M13Raw>0&&rotated.UnitInertia.M23Raw<0
            &&Math.Abs(rotated.UnitInertia.M11Raw-tetra.UnitInertia.M11Raw)<8,"compound-hull-rotated-child-full-tensor");
        var contacts=RigidShapeCollision.Between(body,Body(2,RigidGeometry.Sphere(S/8),new(-13*S/16,0,0)));
        Check(contacts.Length>0&&contacts.All(c=>c.ChildA==21&&c.ChildB==0),"compound-hull-body-contact-child-identity");
        var ray=world.Queries.RaycastAll(new(-2*S,0,0),PhysicsVector3.UnitX,Fix64.FromRaw(4*S));
        Check(ray.Length==2&&ray[0].ChildId==21&&ray[1].ChildId==12&&ray[0].DistanceRaw==5*S/4,"compound-hull-ray-orders-real-child-features");
        var overlap=world.Queries.OverlapAll(RigidQueryShape.Sphere(new(-S/2,0,0),Fix64.FromRaw(S/8)));
        Check(overlap.Length==1&&overlap[0].ChildId==21,"compound-hull-overlap-inside-one-child");
        var planeContacts=RigidShapeCollision.AgainstPlane(body,new(100,PhysicsVector3.UnitY,0));
        Check(planeContacts.Any(c=>c.ChildA==12)&&planeContacts.Any(c=>c.ChildA==21),"compound-hull-plane-contact-child-identities");
        var mesh=RigidStaticMesh.Cook([new(1,new(-2*S,0,-S),new(-2*S,0,S),new(2*S,0,-S)),new(2,new(2*S,0,-S),new(-2*S,0,S),new(2*S,0,S))]);
        var meshContacts=RigidMeshCollision.AgainstMesh(Body(1,geometry,new(0,S/8,0)),new(100,mesh,default));
        Check(meshContacts.Any(c=>c.ChildA==12)&&meshContacts.Any(c=>c.ChildA==21)&&meshContacts.All(c=>c.ChildA!=0),"compound-hull-mesh-contact-child-identities");
        var moving=RigidShapeMassProperties.CreateBody(1,S,geometry,new(0,5*S/16,0),new(0,-32*S,0));
        var ccd=new RigidDynamicsWorld([moving],[new(100,PhysicsVector3.UnitY,0)],continuousBodies:[1],contactManifoldCcd:true);
        var fastBefore=ccd.Save();bool angularGuard=false;try{var fast=ccd.Step();Check(fast.ContinuousImpactCount>0,"compound-hull-32ms-plane-impact");}catch(RigidBodyException e)when(e.Code=="RIGID_ANGULAR_SPEED"){angularGuard=true;Check(ccd.Save().AsSpan().SequenceEqual(fastBefore),"compound-hull-32ms-angular-bound-atomic-refusal");}
        if(angularGuard)File.WriteAllBytes(Path.Combine(output,"compound-hull-fast-refused.world"),fastBefore);
        moving=RigidShapeMassProperties.CreateBody(1,S,geometry,new(0,5*S/16,0),new(0,-8*S,0));
        ccd=new RigidDynamicsWorld([moving],[new(100,PhysicsVector3.UnitY,0)],continuousBodies:[1],contactManifoldCcd:true);
        var ccdResult=ccd.Step();
        Check(ccdResult.ContinuousImpactCount>0&&ccd.Bodies[0].State.Position.YRaw>=S/4-8192,"compound-hull-manifold-plane-ccd-child-identity");
        var warm=new RigidDynamicsWorld([Body(1,geometry,new(0,S/4,0))],[new(100,PhysicsVector3.UnitY,0)],new(new(0,-2*S,0),0,S/2,true),sleep:new SleepSettings(),materials:[]);
        for(int i=0;i<4;i++)warm.Step();var checkpoint=warm.Save();var resumed=RigidDynamicsWorld.Load(checkpoint);
        Check(warm.ContactCache.Length>0&&warm.ContactCache.All(c=>c.ChildA is 12 or 21)&&resumed.Save().AsSpan().SequenceEqual(checkpoint),"compound-hull-material-sleep-warm-cache-roundtrip");
        for(int i=0;i<4;i++){warm.Step();resumed.Step();}
        Check(warm.Save().AsSpan().SequenceEqual(resumed.Save()),"compound-hull-four-tick-warm-resume-exact");
        Directory.CreateDirectory(output);File.WriteAllBytes(Path.Combine(output,"compound-hull-warm.world"),checkpoint);
        File.WriteAllBytes(Path.Combine(output,"compound-hull-final.world"),warm.Save());
        var downgraded=(byte[])saved.Clone();old.AsSpan(0,44).CopyTo(downgraded);
        SHA256.HashData(downgraded.AsSpan(0,downgraded.Length-32)).CopyTo(downgraded.AsSpan(downgraded.Length-32));
        Check(Refused(()=>RigidDynamicsWorld.Load(downgraded)),"compound-hull-old-decoder-refuses-child-hull-payload");
        Check(Refused(()=>RigidGeometry.Compound([new(1,geometry,default,PhysicsQuaternion.Identity,S)]))
            &&Refused(()=>RigidGeometry.Compound([new(1,hull,new(S,0,0),PhysicsQuaternion.Identity,S)])),"compound-hull-nesting-and-centroid-bounds-maintained");
        return checks;
    }
}
