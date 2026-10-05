using Engine.Physics;

internal static partial class Program
{
    private static void JointCcdShapeCoverageSuite()
    {
        foreach(bool compound in new[]{false,true})
        {
            var geometry=compound?RigidGeometry.Compound([
                new(7,RigidGeometry.Sphere(S/8),new(0,S/16,0),PhysicsQuaternion.Identity,S),
                new(19,RigidGeometry.Sphere(S/8),new(0,-S/16,0),PhysicsQuaternion.Identity,S)])
                :RigidGeometry.Box(new(S/8,S/8,S/8));
            var bodies=new[]{ShapeBody(1,geometry,new(-19*S/64,S,0),velocity:new(S,0,0)),
                ShapeBody(2,geometry,new(-51*S/64,S,0),velocity:new(S,0,0)),
                ShapeBody(100,RigidGeometry.Box(new(S/8,2*S,S)),new(0,S,0),isStatic:true)};
            var joint=new JointDefinition(1,JointKind.BallSocket,1,2,new(-S/4,0,0),new(S/4,0,0),default,default,default,default);
            var a=new RigidDynamicsWorld(bodies,settings:new(default,S,0,true),joints:[joint],continuousBodies:[1]);
            var b=new RigidDynamicsWorld(bodies.Reverse(),settings:a.Settings,joints:a.Joints,continuousBodies:[1]);
            string name=compound?"joint-compound-child-ccd":"joint-box-ccd";int impacts=0;
            for(int tick=0;tick<6;tick++)
            {
                var step=a.Step();var other=b.Step();impacts+=step.ContinuousImpactCount;
                JointCcdRecord(name,a,step);JointCcdBudgets(name+"-"+tick,a);
                Check(name+"-author-order-"+tick,a.Save().AsSpan().SequenceEqual(b.Save())&&step.Events.SequenceEqual(other.Events));
                if(compound)Check(name+"-stable-child-"+tick,step.Events.Where(e=>e.Continuous).All(e=>e.Contact.ChildA is 7 or 19));
            }
            Check(name+"-impact-propagated",impacts>0&&a.Bodies.Where(x=>!x.IsStatic).All(x=>x.State.Velocity.XRaw<0));
        }
    }
}
