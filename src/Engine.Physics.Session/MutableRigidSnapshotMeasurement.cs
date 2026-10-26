namespace Engine.Physics.Session;

public sealed partial class MutableRigidSession
{
    /// <summary>Checks the exact snapshot budget of this accepted owner without
    /// producing the outer or accepted large-world snapshot byte arrays.</summary>
    public int MeasureSnapshotLength()
    {
        Outside();
        return ValidateSnapshotSizeCandidate(_ecs, _physics, _pending);
    }
}
