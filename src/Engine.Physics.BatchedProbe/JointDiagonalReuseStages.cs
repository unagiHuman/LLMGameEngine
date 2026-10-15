using System.Text.Json;
using Engine.Physics.Batched;

namespace Engine.Physics.BatchedProbe;

internal static partial class Program
{
    private static PreparedReuseCase[] JointDiagonalCostCases()
    {
        var point = SurfaceSettings(BatchedContactSolveMode.PointRows);
        return [new("joint-ragdoll1", Make("ragdoll1"), point, Ticks),
            new("joint-ragdoll4", Make("ragdoll4"), point, Ticks),
            new("joint-chain43", StageChain(), point, Ticks)];
    }

    private static bool VerifyJointDiagonalReuse(Utf8JsonWriter writer)
    {
        var point = SurfaceSettings(BatchedContactSolveMode.PointRows);
        var tests = new List<PreparedReuseCase>(JointDiagonalCostCases())
        {
            new("joint-ball-static", Make("ball-pendulum"), point, 8),
            new("joint-hinge-limit", Make("hinge-limit"), point, 8),
            new("joint-ball-softness0", Make("ball-pendulum"), point with { SoftnessRaw = 0 }, 8),
            new("joint-scalar-control", Make("ragdoll1"), point with { JointSolveMode = BatchedJointSolveMode.ScalarRows }, 8),
            new("joint-surface-ragdoll1", Make("ragdoll1"), SurfaceSettings(), 8),
            new("joint-mixed-limit-lanes", JointDiagonalMixedLimits(), point, 8),
            new("joint-free-contact-control", Make("dense64"), point, 8)
        };
        return VerifyPreparedReuse(writer, tests,
            "Joint diagonal reuse: mixed Ball/Hinge ragdolls and Ball chain, static anchor, limited Hinge, zero softness, ScalarRows and Surface controls, and joint-free contact control. Exact Save hashes/all24 statistics/fresh quality and same-version full-byte Load/Fork suffix; existing Joint-chain late bounds/refusal/drain/repaired retry. The shared harness also retains its small two-sphere exhausted-recovery control. No whole previous suite, numeric-policy or budget changes.", allowJointOnly: true);
    }

    private static bool CostJointDiagonalReuse(Utf8JsonWriter writer) => CostPreparedReuse(writer, JointDiagonalCostCases());

    private static Fixture JointDiagonalMixedLimits()
    {
        // Interleaved Ball and Hinge blocks; the Hinges have 0/1/2 limit rows.
        // Rotated non-spherical children also exercise off-diagonal world inertia.
        var rotation = new PhysicsQuaternion(0, 0, 1_643_612_827, 3_968_032_378);
        Require(rotation.TryNormalize(out rotation), "joint-diagonal-fixture-rotation");
        var bodies = new List<ContactBody>(); var joints = new List<JointDefinition>();
        for (int i = 0; i < 4; i++)
        {
            uint a = (uint)(2 * i + 1), b = a + 1; bool hinge = i != 1;
            var anchor = new PhysicsVector3(3 * i * S, 4 * S, 0);
            var offset = new PhysicsVector3(0, S / 2, 0);
            bodies.Add(RigidShapeMassProperties.CreateBody(a, S, RigidGeometry.Sphere(S / 8), anchor,
                orientation: rotation, isStatic: true));
            bodies.Add(RigidShapeMassProperties.CreateBody(b, S + i * S / 2, RigidGeometry.Box(new(S / 8, S / 2, S / 6)),
                anchor - rotation.Rotate(offset), orientation: rotation));
            joints.Add(new((uint)i + 1, hinge ? JointKind.Hinge : JointKind.BallSocket, a, b, default, offset,
                hinge ? PhysicsVector3.UnitZ : default, hinge ? PhysicsVector3.UnitZ : default,
                hinge ? PhysicsVector3.UnitX : default, hinge ? PhysicsVector3.UnitX : default,
                LowerAngleRaw: i == 3 ? -S / 8 : 0, UpperAngleRaw: i == 3 ? S / 8 : 0,
                LimitEnabled: hinge && i >= 2));
        }
        var inputs = Enumerable.Range(0, Ticks).Select(_ => Array.Empty<BodyImpulse>()).ToArray();
        inputs[0] = [new(2, new(S / 128, 0, 0), default), new(4, new(S / 128, 0, 0), default),
            new(6, new(S / 128, 0, 0), default), new(8, new(S / 128, 0, 0), default)];
        return new("joint-mixed-limit-lanes", bodies.ToArray(), [], joints.ToArray(), default, inputs, 0);
    }
}
