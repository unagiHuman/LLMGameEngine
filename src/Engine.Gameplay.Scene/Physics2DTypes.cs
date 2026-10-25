using System.Numerics;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Simulation;

namespace Engine.Gameplay.Scene;

/// <summary>Authoritative XY metres in Q32.32. Conversion to float is for drawing only.</summary>
public readonly record struct PhysicsVector2(long XRaw, long YRaw)
{
    public Fix64 X => Fix64.FromRaw(XRaw);
    public Fix64 Y => Fix64.FromRaw(YRaw);
    public static PhysicsVector2 From(Fix64 x, Fix64 y) => new(x.Raw, y.Raw);
    public Vector2 ToVector2() => new((float)(XRaw / (double)Fix64.Scale), (float)(YRaw / (double)Fix64.Scale));
    public static PhysicsVector2 operator +(PhysicsVector2 a, PhysicsVector2 b) => new(checked(a.XRaw+b.XRaw),checked(a.YRaw+b.YRaw));
    public static PhysicsVector2 operator -(PhysicsVector2 a, PhysicsVector2 b) => new(checked(a.XRaw-b.XRaw),checked(a.YRaw-b.YRaw));
    internal PhysicsVector3 Lift() => new(XRaw,YRaw,0);
    internal static PhysicsVector2 Project(PhysicsVector3 value)
    { if(value.ZRaw!=0)throw new GameException("PHYSICS2D_PLANAR");return new(value.XRaw,value.YRaw); }
}

/// <summary>Fixed sine/cosine of half the counterclockwise angle. Unit norm tolerance is 8raw.</summary>
public readonly record struct PhysicsRotation2D(long SinHalfRaw, long CosHalfRaw)
{
    public static PhysicsRotation2D Identity => new(0,Fix64.Scale);
    internal PhysicsQuaternion Lift()
    {
        const long s=Fix64.Scale;
        if(Int128.Abs(SinHalfRaw)>s+8||Int128.Abs(CosHalfRaw)>s+8)throw new GameException("PHYSICS2D_ROTATION");
        var q=new PhysicsQuaternion(0,0,SinHalfRaw,CosHalfRaw);
        if(Int128.Abs((Int128)q.SquaredNormRaw()-s)>8)throw new GameException("PHYSICS2D_ROTATION");
        return q.Canonicalize();
    }
    internal float Radians => (float)(2*Math.Atan2(SinHalfRaw,CosHalfRaw));
}

public enum Physics2DShapeKind { Circle=1, Box=2, Capsule=3 }
/// <summary>Circle radius / box half extents / upright local-Y capsule. Dimensions use the existing 1/8..4m geometry bounds.</summary>
public sealed class Physics2DShape
{
    public Physics2DShapeKind Kind {get;}
    public PhysicsVector2 Dimensions {get;}
    internal RigidGeometry Geometry {get;}
    private Physics2DShape(Physics2DShapeKind kind,PhysicsVector2 dimensions,RigidGeometry geometry)
    {Kind=kind;Dimensions=dimensions;Geometry=geometry;}
    public static Physics2DShape Circle(Fix64 radius) => new(Physics2DShapeKind.Circle,new(radius.Raw,0),RigidGeometry.Sphere(radius.Raw));
    public static Physics2DShape Box(PhysicsVector2 halfExtents) => new(Physics2DShapeKind.Box,halfExtents,RigidGeometry.Box(new(halfExtents.XRaw,halfExtents.YRaw,4*Fix64.Scale)));
    /// <summary>Total height is 2*(radius+halfHeight); halfHeight is the half centreline, not the full height.</summary>
    public static Physics2DShape Capsule(Fix64 radius,Fix64 halfHeight) => new(Physics2DShapeKind.Capsule,new(radius.Raw,halfHeight.Raw),RigidGeometry.Capsule(radius.Raw,halfHeight.Raw));
    internal RigidQueryShape Query(PhysicsVector2 center,PhysicsRotation2D? rotation) => Kind switch
    {
        Physics2DShapeKind.Circle => RigidQueryShape.Sphere(center.Lift(),Fix64.FromRaw(Dimensions.XRaw)),
        Physics2DShapeKind.Box => RigidQueryShape.Box(center.Lift(),Geometry.Dimensions,(rotation??PhysicsRotation2D.Identity).Lift()),
        _ => RigidQueryShape.Capsule(center.Lift(),Fix64.FromRaw(Dimensions.XRaw),Fix64.FromRaw(Dimensions.YRaw),(rotation??PhysicsRotation2D.Identity).Lift())
    };
    internal static Physics2DShape Read(RigidGeometry geometry) => geometry.ShapeKind switch
    {
        RigidGeometryKind.Sphere => Circle(Fix64.FromRaw(geometry.Dimensions.XRaw)),
        RigidGeometryKind.Box when geometry.Dimensions.ZRaw==4*Fix64.Scale => Box(new(geometry.Dimensions.XRaw,geometry.Dimensions.YRaw)),
        RigidGeometryKind.Capsule => Capsule(Fix64.FromRaw(geometry.Dimensions.XRaw),Fix64.FromRaw(geometry.Dimensions.YRaw)),
        _ => throw new GameException("PHYSICS2D_SHAPE")
    };
}
public enum Physics2DBodyMode { Static, Kinematic, Character }
public sealed record Physics2DCollider(EntityId Entity,Physics2DShape Shape,PhysicsVector2 Position)
{
    public Physics2DBodyMode Mode {get;init;}
    public PhysicsRotation2D Rotation {get;init;}=PhysicsRotation2D.Identity;
    public uint Layer {get;init;}=1;
    public uint Mask {get;init;}=uint.MaxValue;
    public bool IsTrigger {get;init;}
}
/// <summary>Owner token is transient. Reacquire handles after loading/restoring a scene.</summary>
public readonly record struct Physics2DHandle(Guid Owner,EntityId Entity,EcsEntityHandle Lifetime,uint ColliderId);
public readonly record struct Physics2DBody(Physics2DHandle Handle,Physics2DShape Shape,Physics2DBodyMode Mode,PhysicsVector2 Position,PhysicsRotation2D Rotation,bool IsTrigger,uint Layer,uint Mask);
public readonly record struct CharacterInput2D(long TranslationXRaw,bool Jump=false);
public sealed record CharacterController2DSettings
{
    public long GravityRaw {get;init;}=-8*Fix64.Scale;
    public long SkinRaw {get;init;}=Fix64.Scale/4096;
    public long StepHeightRaw {get;init;}=Fix64.Scale/16;
    public long GroundSnapRaw {get;init;}=Fix64.Scale/64;
    public long MinimumGroundNormalYRaw {get;init;}=3*Fix64.Scale/4;
    public long MaximumFallSpeedRaw {get;init;}=4*Fix64.Scale;
    public long JumpSpeedRaw {get;init;}=2*Fix64.Scale;
    internal CapsuleControllerSettings Native(uint id)=>new(id,GravityRaw,SkinRaw,StepHeightRaw,GroundSnapRaw,MinimumGroundNormalYRaw,MaximumFallSpeedRaw,JumpSpeedRaw);
    internal static CharacterController2DSettings Read(CapsuleControllerSettings s)=>new(){GravityRaw=s.GravityRaw,SkinRaw=s.SkinRaw,StepHeightRaw=s.StepHeightRaw,GroundSnapRaw=s.GroundSnapRaw,MinimumGroundNormalYRaw=s.MinimumGroundNormalYRaw,MaximumFallSpeedRaw=s.MaximumFallSpeedRaw,JumpSpeedRaw=s.JumpSpeedRaw};
}
public readonly record struct CharacterState2D(bool Grounded,Physics2DHandle? Ground,PhysicsVector2 GroundNormal,long VerticalSpeedRaw,bool Stepped,PhysicsVector2 Carry,PhysicsVector2 Displacement,bool StepInProgress);
public readonly record struct KinematicTarget2D(Physics2DHandle Handle,PhysicsVector2 Position);
/// <summary>Retains the backend query witness. A proximity-band cast is not an exact first TOI or exact face-normal certificate; overlap has zero point/normal.</summary>
public readonly record struct Physics2DHit(Physics2DHandle Target,long FractionRaw,long DistanceRaw,PhysicsVector2 Point,PhysicsVector2 Normal,bool StartedInside,bool ProximityBand);
public readonly record struct Physics2DTriggerEvent(long Tick,TriggerEventKind Kind,Physics2DHandle A,Physics2DHandle B);
public sealed record Physics2DStep(long Tick,CharacterState2D Character,IReadOnlyList<Physics2DHit> Hits,IReadOnlyList<Physics2DTriggerEvent> Triggers);
/// <summary>Both layer/mask tests apply. Source is an explicit current handle; defaults include triggers.</summary>
public readonly record struct Physics2DQueryFilter(uint Layer=1,uint Mask=uint.MaxValue,bool IncludeTriggers=true,Physics2DHandle? Source=null)
{
    public Physics2DQueryFilter():this(1,uint.MaxValue,true,null){}
}
