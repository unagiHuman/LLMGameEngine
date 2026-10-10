namespace Engine.Physics.Session;

public sealed partial class RagdollPoseBridge
{
    // The pair owner calls this only before publishing a private bridge/ECS
    // candidate. Public Save/Load retain their complete writers and validation.
    internal int ValidateDeferredSnapshotLength()
    {
        ValidateComplete();
        // Large codecs retain the complete writer path until a dedicated child
        // receipt is proved. Existing small-format receipts are not widened.
        if (_largeSharedWorldEnabled) return Save().Length;
        if (!_physics.TryRagdollSnapshotVariableLength(out long currentVariable)
            || !_prototype.TryRagdollPrototypeSnapshotVariableLength(out long prototypeVariable))
            return Save().Length;

        // Definitions, profile choices and geometry are identical to the eager
        // prototype. Only warm-cache and trigger-pair counts change byte length.
        long physicsLength = checked(_prototypeSnapshot.LongLength + currentVariable - prototypeVariable);
        _physics.ValidateRagdollSnapshotChildLength(physicsLength);
        long stateCount = (long)_animation.Length + _recoverySource.Length + _recoveryTarget.Length;
        // RAGPOSE1/RAGSHR01: 92-byte header, 68/binding, 108/state,
        // complete prototype + current physics and a 32-byte digest.
        long length = checked(124L + 68L * _bindings.Length + 108L * stateCount
            + _prototypeSnapshot.LongLength + physicsLength);
        if (length > MaximumSnapshotBytes) throw new RigidBodyException("RAGDOLL_SNAPSHOT_SIZE");
        return checked((int)length);
    }
}
