namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    // A successful iteration with bit-identical input/output is a fixed point.
    // Keep the old loop count and replay its proven unchanged result; no tolerance
    // or approximate convergence criterion participates. Joints use the old path.
    private sealed class VelocityIterationMemo(ContactBody[] bodies, long[] normal, PhysicsVector3[] tangent)
    {
        private readonly ContactBody[] _bodies = new ContactBody[bodies.Length];
        private readonly long[] _normal = new long[normal.Length];
        private readonly PhysicsVector3[] _tangent = new PhysicsVector3[tangent.Length];
        internal void Begin(ContactBody[] current, long[] normal, PhysicsVector3[] tangent)
        { current.CopyTo(_bodies, 0); normal.CopyTo(_normal, 0); tangent.CopyTo(_tangent, 0); }
        internal bool Unchanged(ContactBody[] current, long[] normal, PhysicsVector3[] tangent)
            => PositionWitnessMemo.Same(_bodies, current) && _normal.AsSpan().SequenceEqual(normal)
                && _tangent.AsSpan().SequenceEqual(tangent);
    }
}
