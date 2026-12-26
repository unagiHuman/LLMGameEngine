namespace Engine.Physics.SoftStep;

/// <summary>J24d: the kinds of joints (spec §19).</summary>
public enum SoftJointKind : byte
{
    /// <summary>Keeps the anchor of A and the anchor of B at the same world point (3 rows).</summary>
    Point = 1,
    /// <summary>A point joint that also keeps the axis of B parallel to the axis of A (3 + 2 rows; an optional motor row
    /// drives the relative angular velocity about the axis).</summary>
    Hinge = 2,
    /// <summary>Keeps the distance between the two body positions (1 row, pushes and pulls).</summary>
    Distance = 3,
    /// <summary>A point joint that also keeps the rotation of B relative to A (3 + 3 rows).</summary>
    Lock = 4,
    /// <summary>A point joint whose axes may lean apart by <see cref="SoftJoint.SwingLimit"/> and turn about each other by
    /// <see cref="SoftJoint.TwistLimit"/> (3 + up to 3 rows; the limits push only when reached).</summary>
    ConeTwist = 5,
}

/// <summary>
/// J24d: a joint between two bodies of the world (spec §19). Anchors and axes are in the body's own space (relative to its
/// position, before its rotation). The joint is solved in every substep before the contacts, as soft rows like the
/// contacts' (stiff: a quarter of the substep rate); each row's accumulated impulse is limited to
/// <see cref="MaxForce"/> × the substep time.
/// </summary>
/// <param name="Id">Unique among the world's joints (not 0).</param>
/// <param name="Kind">What the joint keeps.</param>
/// <param name="BodyA">First body (any motion type).</param>
/// <param name="BodyB">Second body (another body than A).</param>
public sealed record SoftJoint(uint Id, SoftJointKind Kind, uint BodyA, uint BodyB)
{
    /// <summary>Anchor on A in A's space (Point, Hinge, Lock), m.</summary>
    public SoftVector3 AnchorA { get; init; }
    /// <summary>Anchor on B in B's space (Point, Hinge, Lock), m.</summary>
    public SoftVector3 AnchorB { get; init; }
    /// <summary>Hinge axis in A's space (normalised when added).</summary>
    public SoftVector3 AxisA { get; init; } = new(1f, 0f, 0f);
    /// <summary>Hinge axis in B's space (normalised when added).</summary>
    public SoftVector3 AxisB { get; init; } = new(1f, 0f, 0f);
    /// <summary>Lock: the rotation of B in A's space that the joint keeps; ConeTwist: the one without a turn about the axis (qB = qA × Relative; normalised when added).</summary>
    public SoftQuaternion Relative { get; init; } = SoftQuaternion.Identity;
    /// <summary>ConeTwist: largest angle between the axis of A and the axis of B, rad (π and above: free; 0: kept parallel).</summary>
    public float SwingLimit { get; init; }
    /// <summary>ConeTwist: largest turn of B about the axis, either way, from <see cref="Relative"/>, rad (π and above: free;
    /// 0: no turn).</summary>
    public float TwistLimit { get; init; }
    /// <summary>Distance: the distance kept between the two body positions, m.</summary>
    public float Distance { get; init; }
    /// <summary>Largest force (N) or torque (N m) of each row; +∞ allowed.</summary>
    public float MaxForce { get; init; } = 1e6f;
    /// <summary>False: the two bodies do not collide with each other while the joint is in the world.</summary>
    public bool CollideConnected { get; init; } = true;
    /// <summary>False: the joint is kept but not solved (its remembered impulses are cleared).</summary>
    public bool Enabled { get; init; } = true;
    /// <summary>Hinge: the motor row is solved.</summary>
    public bool MotorEnabled { get; init; }
    /// <summary>Hinge motor: the target of (ωA − ωB)·axis, rad/s.</summary>
    public float MotorSpeed { get; init; }
    /// <summary>Hinge motor: largest torque, N m.</summary>
    public float MotorMaxForce { get; init; } = 1e6f;
}

/// <summary>
/// J24d: the accumulated impulses of a joint's rows in the last accepted tick, per substep, divided by the substep time:
/// forces in N and torques in N m (spec §19.3).
/// </summary>
/// <param name="Linear">Point rows (world axes, on B); Distance: X is the row along A to B (positive pulls the bodies apart).</param>
/// <param name="Angular">Lock: world axes, on B. Hinge: X and Y are the two rows that keep the axes parallel. ConeTwist: X the swing row, Z the twist row (X and Y the two rows of a zero swing limit).</param>
/// <param name="Motor">Hinge motor row.</param>
public readonly record struct SoftJointForce(SoftVector3 Linear, SoftVector3 Angular, float Motor);
