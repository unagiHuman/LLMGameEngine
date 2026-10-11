using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Batched;

namespace Engine.Physics.Lab;

/// <summary>
/// One experimental numerical World for a visible crowd. Presentation reads the
/// accepted Bodies; it owns no second physics or animation authority.
/// </summary>
internal sealed class CrowdScene
{
    private const long S = Fix64.Scale;
    private const int BonesPerRagdoll = 15, JointsPerRagdoll = 14;
    private const uint FloorId = uint.MaxValue;
    private readonly int substeps;
    private readonly BodyImpulse[] pelvisInputs, headInputs;

    internal BatchedRigidWorld World { get; private set; } = null!;
    internal int RagdollCount { get; }
    internal int BoxCount { get; }
    internal int BodyCount => checked(RagdollCount * BonesPerRagdoll + BoxCount);
    internal int JointCount => checked(RagdollCount * JointsPerRagdoll);
    internal int Columns { get; }
    internal int Rows { get; }
    internal float ArenaHalfExtent { get; private set; }

    internal CrowdScene(int ragdolls = 16, int boxes = 128, int substeps = 1)
    {
        if (ragdolls < 0 || ragdolls > BatchedRigidWorld.MaximumBodies / BonesPerRagdoll)
            throw new ArgumentOutOfRangeException(nameof(ragdolls));
        if (boxes < 0 || boxes > BatchedRigidWorld.MaximumBodies - ragdolls * BonesPerRagdoll
            || ragdolls == 0 && boxes == 0)
            throw new ArgumentOutOfRangeException(nameof(boxes));
        if (substeps is not (1 or 2 or 4 or 8)) throw new ArgumentOutOfRangeException(nameof(substeps));
        RagdollCount = ragdolls; BoxCount = boxes; this.substeps = substeps;

        int cells = Math.Max(1, ragdolls == 0 ? (boxes + 7) / 8 : ragdolls);
        int columns = 1;
        while (columns * columns < cells) columns++;
        Columns = columns; Rows = (cells + columns - 1) / columns;
        pelvisInputs = new BodyImpulse[ragdolls]; headInputs = new BodyImpulse[ragdolls];
        for (int i = 0; i < ragdolls; i++)
        {
            uint firstBody = (uint)(i * BonesPerRagdoll + 1);
            // The same world-space, weak external inputs as the accepted Probe fixture.
            pelvisInputs[i] = new(firstBody, new(S / 64, 0, 0), new(0, S / 8, 0));
            headInputs[i] = new(firstBody + 2, new(S / 128, 0, -S / 256), default);
        }
        Reset();
    }

    internal int RagIndexByBodyId(uint bodyId) => bodyId > 0 && bodyId <= (uint)(RagdollCount * BonesPerRagdoll)
        ? (int)((bodyId - 1) / BonesPerRagdoll) : -1;

    internal void Reset()
    {
        var bodies = new List<ContactBody>(BodyCount);
        var joints = new List<JointDefinition>(JointCount);
        for (int i = 0; i < RagdollCount; i++)
        {
            // Neutral start uses the existing accepted humanoid fixture pose.
            var lean = PhysicsQuaternion.Identity;
            AddRagdoll((uint)(i * BonesPerRagdoll + 1), (uint)(i * JointsPerRagdoll + 1),
                CellRoot(i), lean, bodies, joints);
        }

        var box = RigidGeometry.Box(new(S / 8, S / 8, S / 8));
        int nearbyCapacity = (RagdollCount == 0 ? Columns * Rows : RagdollCount) * 8;
        int nearbyCount = Math.Min(BoxCount, nearbyCapacity);
        long maximumExtent = Math.Max((Columns - 1) * 7 * S / 4 + 3 * S / 2,
            (Rows - 1) * 7 * S / 4 + 3 * S / 2);

        void BoxAt(int index, long x, long z)
        {
            bodies.Add(RigidShapeMassProperties.CreateBody((uint)(RagdollCount * BonesPerRagdoll + index + 1),
                S, box, new(x, 27 * S / 200, z)));
            maximumExtent = Math.Max(maximumExtent, Math.Max(Math.Abs(x), Math.Abs(z)) + S / 8);
        }

        for (int i = 0; i < nearbyCount; i++)
        {
            var root = CellRoot(i / 8);
            long x = (i & 1) == 0 ? -S / 2 : S / 2;
            long z = ((i % 8) / 2) switch { 0 => -S, 1 => -S / 2, 2 => S / 2, _ => S };
            // Boxes begin with only 1cm of floor clearance. Moving toward their
            // own cell keeps neighbouring rigs separated at startup.
            var velocity = new PhysicsVector3(x < 0 ? S / 32 : -S / 32, 0, z < 0 ? S / 64 : -S / 64);
            bodies.Add(RigidShapeMassProperties.CreateBody((uint)(RagdollCount * BonesPerRagdoll + i + 1),
                S, box, new(root.XRaw + x, 27 * S / 200, root.ZRaw + z), velocity));
            maximumExtent = Math.Max(maximumExtent,
                Math.Max(Math.Abs(root.XRaw + x), Math.Abs(root.ZRaw + z)) + S / 8);
        }

        // Additional Boxes fill rectangular outside rings on a 0.5m grid,
        // leaving the authored crowd interior and its initial clearances intact.
        long pitch = S / 2;
        long interiorX = (Columns - 1) * 7 * S / 4 + 3 * S / 2;
        long interiorZ = (Rows - 1) * 7 * S / 4 + 3 * S / 2;
        int halfX = (int)((interiorX + pitch - 1) / pitch);
        int halfZ = (int)((interiorZ + pitch - 1) / pitch);
        int nextBox = nearbyCount;
        for (int ring = 1; nextBox < BoxCount; ring++)
        {
            int hx = halfX + ring, hz = halfZ + ring;
            for (int x = -hx; x <= hx && nextBox < BoxCount; x++) BoxAt(nextBox++, x * pitch, -hz * pitch);
            for (int x = -hx; x <= hx && nextBox < BoxCount; x++) BoxAt(nextBox++, x * pitch, hz * pitch);
            for (int z = -hz + 1; z < hz && nextBox < BoxCount; z++) BoxAt(nextBox++, -hx * pitch, z * pitch);
            for (int z = -hz + 1; z < hz && nextBox < BoxCount; z++) BoxAt(nextBox++, hx * pitch, z * pitch);
        }

        var settings = new BatchedSolverSettings
        {
            Substeps = substeps, VelocityIterations = 8,
            JointSolveMode = BatchedJointSolveMode.LocalBlocks,
            ConstraintSchedule = BatchedConstraintSchedule.Colored,
            CollisionMode = BatchedCollisionMode.SweptPairs,
            ContactSolveMode = BatchedContactSolveMode.SurfaceManifolds
        };
        var candidate = new BatchedRigidWorld(bodies, [new(FloorId, PhysicsVector3.UnitY, 0)],
            joints, new(0, -2 * S, 0), settings);
        World = candidate;
        ArenaHalfExtent = (float)((double)maximumExtent / S + 1);
    }

    internal void Step(JobScheduler scheduler)
    {
        ArgumentNullException.ThrowIfNull(scheduler);
        World.StepJobs(scheduler, World.Tick switch { 8 => pelvisInputs, 20 => headInputs, _ => null });
    }

    private PhysicsVector3 CellRoot(int cell) => new(
        (2 * (cell % Columns) - (Columns - 1)) * 7 * S / 4,
        27 * S / 20,
        (2 * (cell / Columns) - (Rows - 1)) * 7 * S / 4);

    private static PhysicsQuaternion Normalize(PhysicsQuaternion value)
    {
        if (!value.TryNormalize(out var normalized)) throw new InvalidOperationException("CROWD_ROTATION");
        return normalized.Canonicalize();
    }

    // Metadata port of the existing 15-Body / 14-Joint humanoid recipe. Shape,
    // mass, bone offsets and hinge limits are unchanged; no Session dependency.
    private static void AddRagdoll(uint firstBody, uint firstJoint, PhysicsVector3 root,
        PhysicsQuaternion rootRotation, List<ContactBody> allBodies, List<JointDefinition> allJoints)
    {
        var leftArm = new PhysicsQuaternion(0, 0, 3_037_000_500, 3_037_000_500);
        var rightArm = new PhysicsQuaternion(0, 0, -3_037_000_500, 3_037_000_500);
        var footRotation = new PhysicsQuaternion(3_037_000_500, 0, 0, 3_037_000_500);
        var bodies = new ContactBody[BonesPerRagdoll]; var offsets = new PhysicsVector3[BonesPerRagdoll];
        void Body(int index, long mass, RigidGeometry shape, PhysicsVector3 center,
            PhysicsVector3 offset, PhysicsQuaternion? localRotation = null)
        {
            var orientation = Normalize(rootRotation * Normalize(localRotation ?? PhysicsQuaternion.Identity));
            bodies[index] = RigidShapeMassProperties.CreateBody(firstBody + (uint)index, mass, shape,
                root + rootRotation.Rotate(center), orientation: orientation);
            offsets[index] = offset;
        }
        Body(0, 10 * S, RigidGeometry.Box(new(S / 5, 3 * S / 20, S / 8)), default, default);
        Body(1, 14 * S, RigidGeometry.Capsule(S / 5, S / 10), new(0, 3 * S / 10, 0), new(0, -3 * S / 20, 0));
        Body(2, 4 * S, RigidGeometry.Sphere(7 * S / 40), new(0, 3 * S / 4, 0), new(0, -7 * S / 40, 0));
        foreach (bool left in new[] { true, false })
        {
            long side = left ? -1 : 1; var rotation = left ? leftArm : rightArm;
            int arm = left ? 3 : 6, leg = left ? 9 : 12;
            Body(arm, 3 * S, RigidGeometry.Capsule(S / 8, S / 8), new(side * 2 * S / 5, 9 * S / 20, 0), new(0, -S / 5, 0), rotation);
            Body(arm + 1, 2 * S, RigidGeometry.Capsule(S / 8, S / 10), new(side * 17 * S / 20, 9 * S / 20, 0), new(0, -9 * S / 40, 0), rotation);
            Body(arm + 2, S, RigidGeometry.Sphere(S / 8), new(side * 19 * S / 16, 9 * S / 20, 0), new(0, -S / 8, 0), rotation);
            Body(leg, 6 * S, RigidGeometry.Capsule(3 * S / 20, 3 * S / 20), new(side * 3 * S / 16, -3 * S / 8, 0), new(0, 11 * S / 40, 0));
            Body(leg + 1, 4 * S, RigidGeometry.Capsule(S / 8, 3 * S / 20), new(side * 3 * S / 16, -7 * S / 8, 0), new(0, 9 * S / 40, 0));
            Body(leg + 2, 3 * S / 2, RigidGeometry.Capsule(S / 8, S / 8), new(side * 3 * S / 16, -6 * S / 5, S / 8), new(0, -S / 8, -S / 10), footRotation);
        }
        int[] parents = [-1, 0, 1, 1, 3, 4, 1, 6, 7, 0, 9, 10, 0, 12, 13];
        for (int i = 1; i < bodies.Length; i++)
        {
            var a = bodies[parents[i]]; var b = bodies[i]; bool hinge = i is 4 or 7 or 10 or 13;
            var axis = rootRotation.Rotate(i is 4 or 7 ? PhysicsVector3.UnitZ : PhysicsVector3.UnitX);
            var reference = rootRotation.Rotate(PhysicsVector3.UnitY);
            var anchor = b.State.Position + b.State.Orientation.Rotate(offsets[i]);
            allJoints.Add(new(firstJoint + (uint)i - 1, hinge ? JointKind.Hinge : JointKind.BallSocket,
                a.State.Definition.Id, b.State.Definition.Id,
                a.State.Orientation.Conjugate().Rotate(anchor - a.State.Position), offsets[i],
                hinge ? a.State.Orientation.Conjugate().Rotate(axis) : default,
                hinge ? b.State.Orientation.Conjugate().Rotate(axis) : default,
                hinge ? a.State.Orientation.Conjugate().Rotate(reference) : default,
                hinge ? b.State.Orientation.Conjugate().Rotate(reference) : default,
                LowerAngleRaw: 0, UpperAngleRaw: hinge ? 3 * RigidJointSolver.PiRaw / 4 : 0, LimitEnabled: hinge));
        }
        allBodies.AddRange(bodies);
    }
}
