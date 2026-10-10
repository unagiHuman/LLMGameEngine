namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    // Derived work counters are excluded from authority and every snapshot.
    private long _positionIterationReuses;
    public long PositionIterationReuses => _positionIterationReuses;

    // Scoped to one ordinary position phase. A receipt covers the complete
    // successful joint/contact iteration, including an exactly unchanged result.
    // Full raw input/output copies permit replay of short integer rounding cycles.
    private sealed class PositionIterationMemo
    {
        // Four bounded private receipts cover the observed short rounding cycles.
        // Pose fingerprints only reject mismatches; every hit still compares all fields.
        private const int Capacity = 4;
        private readonly ContactBody[] _inputs;
        private readonly ContactBody[]?[] _receiptInputs = new ContactBody[Capacity][];
        private readonly ContactBody[]?[] _receiptOutputs = new ContactBody[Capacity][];
        private readonly ulong[] _receiptFingerprints = new ulong[Capacity];
        private int _count, _next;
        private bool _iterationBegun;

        internal PositionIterationMemo(int bodyCount)
        {
            _inputs = new ContactBody[bodyCount];
        }

        internal void Reset()
        {
            // Old values are storage only; no receipt crosses a substep.
            _count = _next = 0;
            _iterationBegun = false;
        }

        internal bool TryReplay(ContactBody[] bodies)
        {
            ulong fingerprint = PoseFingerprint(bodies);
            for (int offset = 0; offset < _count; offset++)
            {
                int slot = (_next - 1 - offset + Capacity) % Capacity;
                if (_receiptFingerprints[slot] != fingerprint) continue;
                if (_receiptInputs[slot] is not { } input || !PositionWitnessMemo.Same(input, bodies)) continue;
                Array.Copy(_receiptOutputs[slot]!, bodies, bodies.Length);
                return true;
            }
            return false;
        }

        internal void BeginIteration(ContactBody[] bodies)
        {
            Array.Copy(bodies, _inputs, bodies.Length);
            _iterationBegun = true;
        }

        internal void CompleteIteration(ContactBody[] bodies)
        {
            if (!_iterationBegun) throw new InvalidOperationException("Position iteration was not begun.");
            // This method is called only after every joint/contact operation succeeds.
            // Publish the receipt after owning both complete arrays; failed work adds none.
            // Settled phases need only one slot; allocate further bounded arrays
            // on successful misses rather than all slots for every world.
            var input = _receiptInputs[_next] ??= new ContactBody[bodies.Length];
            var output = _receiptOutputs[_next] ??= new ContactBody[bodies.Length];
            Array.Copy(_inputs, input, bodies.Length);
            Array.Copy(bodies, output, bodies.Length);
            _receiptFingerprints[_next] = PoseFingerprint(_inputs);
            _next = (_next + 1) % Capacity;
            _count = Math.Min(_count + 1, Capacity);
            _iterationBegun = false;
        }

        private static ulong PoseFingerprint(ContactBody[] bodies)
        {
            unchecked
            {
                ulong hash = 14695981039346656037;
                void Mix(ulong raw) => hash = unchecked((hash ^ raw) * 1099511628211);
                Mix((ulong)bodies.Length);
                foreach (var body in bodies)
                {
                    var state = body.State; var p = state.Position; var q = state.Orientation;
                    Mix(state.Definition.Id);
                    Mix((ulong)p.XRaw); Mix((ulong)p.YRaw); Mix((ulong)p.ZRaw);
                    Mix((ulong)q.XRaw); Mix((ulong)q.YRaw); Mix((ulong)q.ZRaw); Mix((ulong)q.WRaw);
                }
                return hash;
            }
        }
    }
}
