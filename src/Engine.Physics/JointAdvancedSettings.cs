using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public enum JointAxisMotion : uint { Free, Locked, Limited }
public readonly record struct JointAxisSettings(JointAxisMotion Motion, long LowerRaw = 0, long UpperRaw = 0,
    bool DriveEnabled = false, long TargetPositionRaw = 0, long TargetVelocityRaw = 0,
    long SpringRaw = 0, long DampingRaw = 0, long MaximumForceRaw = 0);
public readonly record struct JointAdvancedSettings(PhysicsQuaternion LocalFrameA, PhysicsQuaternion LocalFrameB,
    long RestLengthRaw, JointAxisSettings LinearX, JointAxisSettings LinearY, JointAxisSettings LinearZ,
    JointAxisSettings AngularX, JointAxisSettings AngularY, JointAxisSettings AngularZ)
{
    private static JointAxisSettings Locked => new(JointAxisMotion.Locked);
    public static JointAdvancedSettings Fixed(PhysicsQuaternion localFrameA, PhysicsQuaternion localFrameB)
        => new(localFrameA, localFrameB, 0, Locked, Locked, Locked, Locked, Locked, Locked);
    public static JointAdvancedSettings Distance(long restLengthRaw)
        => new(PhysicsQuaternion.Identity, PhysicsQuaternion.Identity, restLengthRaw, Locked, default, default, default, default, default);
    public static JointAdvancedSettings Slider(PhysicsQuaternion localFrameA, PhysicsQuaternion localFrameB, JointAxisSettings axis)
        => new(localFrameA, localFrameB, 0, axis, Locked, Locked, Locked, Locked, Locked);
    public static JointAdvancedSettings Spring(long restLengthRaw, long springRaw, long dampingRaw, long maximumForceRaw)
        => new(PhysicsQuaternion.Identity, PhysicsQuaternion.Identity, restLengthRaw,
            new(JointAxisMotion.Free, DriveEnabled: true, SpringRaw: springRaw, DampingRaw: dampingRaw, MaximumForceRaw: maximumForceRaw),
            default, default, default, default, default);
    public static JointAdvancedSettings SixDof(PhysicsQuaternion localFrameA, PhysicsQuaternion localFrameB,
        JointAxisSettings linearX, JointAxisSettings linearY, JointAxisSettings linearZ,
        JointAxisSettings angularX, JointAxisSettings angularY, JointAxisSettings angularZ)
        => new(localFrameA, localFrameB, 0, linearX, linearY, linearZ, angularX, angularY, angularZ);
    internal JointAxisSettings[] Axes => [LinearX, LinearY, LinearZ, AngularX, AngularY, AngularZ];
}
public readonly record struct JointAdvancedState(PhysicsVector3 HardLinearImpulse, PhysicsVector3 HardAngularImpulse,
    PhysicsVector3 DriveLinearImpulse, PhysicsVector3 DriveAngularImpulse);
public readonly record struct JointDefinitionChange(uint Id, JointDefinition Expected, JointDefinition Replacement);
