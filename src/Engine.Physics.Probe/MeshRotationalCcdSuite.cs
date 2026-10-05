using System.Numerics;
using Engine.Physics;

internal static partial class Program
{
    private static void MeshRotationalCcdSuite()
    {
        var floor=new RigidStaticMeshCollider(100,MeshFloor(),default);
        var cube=RigidGeometry.Box(new(S/4,S/4,S/4));
        var rotating=ShapeBody(1,cube,q:FixtureQuaternion(0,0,.1,1),momentum:new(0,0,8*QuantizeRational(S,12)));
        long support=checked((long)HPRound(-ShapeSweepFloorGapOracle(rotating,ShapeSweepH,0,default)*S,HP));
        rotating=rotating with{State=rotating.State with{Position=new(0,support+S/1024,0)}};
        var hit=ShapeSweepRequired("mesh-rotating-box",RigidShapeSweep.AgainstMesh(rotating,floor,ShapeSweepH));
        ShapeSweepFloorOracleCheck("mesh-rotating-box",rotating,hit,new(0,0,8*S));
        Check("mesh-rotating-box-interior-time",hit.FractionRaw>0&&hit.FractionRaw<S);
        foreach(bool compound in new[]{false,true})
        {
            var geometry=compound?RigidGeometry.Compound([
                new(5,RigidGeometry.Sphere(S/8),new(0,S/4,0),PhysicsQuaternion.Identity,S),
                new(19,RigidGeometry.Sphere(S/8),new(0,-S/4,0),PhysicsQuaternion.Identity,S)]):RigidGeometry.Capsule(S/8,S/4);
            var body=ShapeBody(1,geometry,q:FixtureQuaternion(0,0,-.1,1));
            body=body with{State=body.State with{AngularMomentum=RigidShapeMassProperties.BodyInertia(body).Transform(new(0,0,8*S))}};
            var initial=ShapeSweepMotionOracle(body,ShapeSweepH,0,default);
            long height=checked(S/8+(long)HPRound(BigInteger.Abs(initial.Axes[1].Y)*S/4,HP));
            body=body with{State=body.State with{Position=new(0,height+S/1024,0)}};
            string name="mesh-rotating-"+(compound?"compound":"capsule");
            var h=ShapeSweepRequired(name,RigidShapeSweep.AgainstMesh(body,floor,ShapeSweepH));
            var pose=ShapeSweepMotionOracle(body,ShapeSweepH,h.FractionRaw,new(0,0,8*S));
            BigInteger gap=pose.Position.Y-HP/8-HPRound(BigInteger.Abs(pose.Axes[1].Y),4);
            Check(name+"-independent-proximity",BigInteger.Abs(gap)*S<=4096*HP&&Math.Abs(h.Point.YRaw)<=4096);
            Check(name+"-interior-time",h.FractionRaw>0&&h.FractionRaw<S);
        }
        // Both endpoint AABBs miss this small finite wall, but the rotating
        // capsule tip sweeps across it between them. End bounds are independently
        // evaluated with the literal quaternion polynomial.
        var tip=ShapeBody(1,RigidGeometry.Capsule(S/8,S/2),q:FixtureQuaternion(0,0,-.717381,.696686));
        tip=tip with{State=tip.State with{AngularMomentum=RigidShapeMassProperties.BodyInertia(tip).Transform(new(0,0,15*S))}};
        var first=ShapeSweepMotionOracle(tip,ShapeSweepH,0,new(0,0,15*S));
        var last=ShapeSweepMotionOracle(tip,ShapeSweepH,S,new(0,0,15*S));
        BigInteger firstMax=first.Position.X+HPRound(BigInteger.Abs(first.Axes[1].X),2)+HP/8;
        BigInteger lastMax=last.Position.X+HPRound(BigInteger.Abs(last.Axes[1].X),2)+HP/8;
        long endpointMax=checked((long)HPRound(BigInteger.Max(firstMax,lastMax)*S,HP));
        long wallX=checked(endpointMax+S/16384);
        var finite=new RigidStaticMeshCollider(100,MeshCcdWall(RigidMeshSidedness.TwoSided,extent:S/256),new(wallX,0,0));
        Check("mesh-rotating-radial-endpoint-misses",firstMax*S<(BigInteger)wallX*HP&&lastMax*S<(BigInteger)wallX*HP);
        var crossing=ShapeSweepRequired("mesh-rotating-radial-finite-hit",RigidShapeSweep.AgainstMesh(tip,finite,ShapeSweepH));
        var at=ShapeSweepMotionOracle(tip,ShapeSweepH,crossing.FractionRaw,new(0,0,15*S));
        var triangles=finite.Mesh.Triangles.Select(t=>t with{A=t.A+finite.Position,B=t.B+finite.Position,C=t.C+finite.Position}).ToArray();
        HVec start=at.Position-at.Axes[1]*(HP/2),travel=at.Axes[1]*HP;
        BigInteger distance=triangles.Select(t=>
        {
            BigInteger Square(BigInteger u)=>BoundaryTriangleSquare(start+travel*u,t);
            return HPSqrt(Square(CapsuleTernary(Square))*HP);
        }).Min();
        Check("mesh-rotating-radial-independent-finite-band",BigInteger.Abs(distance-HP/8)*S<=4096*HP);
        Check("mesh-rotating-radial-interior-time",crossing.FractionRaw>0&&crossing.FractionRaw<S);
        // Sphere spin changes orientation but cannot introduce a support rate
        // or normal torque on the finite wall.
        var sphere=ShapeBody(1,RigidGeometry.Sphere(S/8),new(S/4,0,0),velocity:new(-32*S,0,0));
        sphere=sphere with{State=sphere.State with{AngularMomentum=RigidShapeMassProperties.BodyInertia(sphere).Transform(new(0,8*S,0))}};
        var world=MeshCcdWallWorld(sphere);var step=world.Step();
        Check("mesh-spinning-sphere-analytic",Near(world.Bodies[0].State.Position,new(5*S/16,0,0),4096)&&Near(world.Bodies[0].State.Velocity,new(16*S,0,0),4096)&&world.Bodies[0].State.AngularMomentum==sphere.State.AngularMomentum);
        MeshCcdRecord("spinning-sphere",world,step);
    }
}
