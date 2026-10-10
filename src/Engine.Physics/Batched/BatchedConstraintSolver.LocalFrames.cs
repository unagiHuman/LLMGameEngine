namespace Engine.Physics.Batched;

internal sealed partial class BatchedConstraintSolver
{
    private PhysicsMatrix3[] _localFrameMatrices = [];
    private bool[] _localFramePrepared = [];
    internal bool LegacyLocalFramePreparation { get; set; }

    private void BeginLocalFramePreparation(int bodyCount)
    {
        if (LegacyLocalFramePreparation) return;
        // This solver owns its buffers. A new phase invalidates every receipt;
        // ResetFrom never copies matrices or flags from the accepted solver.
        if (_localFramePrepared.Length != bodyCount)
        {
            _localFrameMatrices = new PhysicsMatrix3[bodyCount];
            _localFramePrepared = new bool[bodyCount];
        }
        else Array.Clear(_localFramePrepared);
    }

    private PhysicsVector3 TransformToLocalFrame(BatchedBodyStore store, int body, PhysicsVector3 offset)
    {
        if (LegacyLocalFramePreparation) return store.Orientation[body].Conjugate().Rotate(offset);
        if (!_localFramePrepared[body])
        {
            // Rotate is exactly ToMatrix3().Transform. Construct its conjugate
            // matrix lazily at the former first Rotate call, after all preceding
            // checks, so invalid rotations retain their original evaluation point.
            // The coordinator keeps Orientation unchanged throughout Prepare,
            // including the subsequent surface centroid preparation.
            var matrix = store.Orientation[body].Conjugate().ToMatrix3();
            _localFrameMatrices[body] = matrix;
            _localFramePrepared[body] = true;
        }
        return _localFrameMatrices[body].Transform(offset);
    }
}
