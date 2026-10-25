using System.Text;

namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    /// <summary>Read limit covering bounded warm contact formats; W02/W03 retain their 100,000-byte limit.</summary>
    public const int MaximumSnapshotBytes = 6 * 1024 * 1024;
    /// <summary>Complete accepted state, including warm impulses and v5 per-contact dt. Scratch, timings and statistics are omitted.</summary>
    public byte[] Save()
    {
        using var buffer = new MemoryStream(); using var writer = new BinaryWriter(buffer, Encoding.UTF8, true);
        bool sphere = CollisionShape == RiceCollisionShape.Sphere;
        bool aligned50 = BowlMotionProfile == RiceBowlMotionProfile.TickAligned50;
        bool refined50 = AdaptiveSolverProfile == RiceAdaptiveSolverProfile.Refined;
        writer.Write(refined50 ? "RICEW12" : aligned50 ? "RICEW11" : FixedTicksPerSecond == 50 ? "RICEW10" : sphere ? SolverMode switch { RiceSolverMode.SphereAdaptive => "RICEW09", RiceSolverMode.SphereCcd => "RICEW08", RiceSolverMode.SphereContacts => "RICEW07", _ => "RICEW06" }
            : SolverMode switch { RiceSolverMode.Legacy => "RICEW02", RiceSolverMode.CachedContacts => "RICEW03",
            RiceSolverMode.PersistentContacts => "RICEW04", _ => "RICEW05" });
        writer.Write(Count); writer.Write(Tick); writer.Write(tossStart);
        if (FixedTicksPerSecond == 50) writer.Write(FixedTicksPerSecond);
        if (aligned50) writer.Write((int)BowlMotionProfile);
        if (refined50) writer.Write((int)AdaptiveSolverProfile);
        if (SolverMode != RiceSolverMode.Legacy) writer.Write((int)SolverMode);
        if (sphere) writer.Write((int)CollisionShape);
        bool warm = SolverMode is RiceSolverMode.PersistentContacts or RiceSolverMode.LocalContacts or RiceSolverMode.SphereContacts or RiceSolverMode.SphereCcd or RiceSolverMode.SphereAdaptive;
        bool local = SolverMode == RiceSolverMode.LocalContacts;
        if (warm)
        { writer.Write(persistentContactCount); writer.Write(persistentStepRaw); }
        for (int i = 0; i < Count; i++)
        {
            Write(writer, position[i]); Write(writer, axis[i]); Write(writer, velocity[i]); Write(writer, momentum[i]);
        }
        if (warm)
            for (int i = 0; i < persistentContactCount; i++)
            { Write(writer, persistentContacts[i]); if (local) writer.Write(persistentContacts[i].PreviousStep); }
        writer.Flush(); return buffer.ToArray();
    }
    public static RiceGrainWorld Load(byte[] bytes) => LoadCore(bytes, null, null);
    /// <summary>Converts the solver while preserving the collision shape recorded by the snapshot.</summary>
    public static RiceGrainWorld Load(byte[] bytes, RiceSolverMode solver) => LoadCore(bytes, solver, null);
    /// <summary>Explicitly converts solver and collision shape; changed contracts discard source warm impulses.</summary>
    public static RiceGrainWorld Load(byte[] bytes, RiceSolverMode solver, RiceCollisionShape shape) => LoadCore(bytes, solver, shape);
    private static RiceGrainWorld LoadCore(byte[] bytes, RiceSolverMode? solver, RiceCollisionShape? shape)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length > MaximumSnapshotBytes) throw new RigidBodyException("RICE_SNAPSHOT_LENGTH");
        try
        {
            using var buffer = new MemoryStream(bytes, false); using var reader = new BinaryReader(buffer, Encoding.UTF8);
            string header = reader.ReadString();
            if (header is not ("RICEW02" or "RICEW03" or "RICEW04" or "RICEW05" or "RICEW06" or "RICEW07" or "RICEW08" or "RICEW09" or "RICEW10" or "RICEW11" or "RICEW12")) throw new RigidBodyException("RICE_SNAPSHOT_HEADER");
            bool refined50 = header == "RICEW12";
            bool aligned50 = header is "RICEW11" or "RICEW12";
            bool fixed50 = header is "RICEW10" or "RICEW11" or "RICEW12";
            bool sphere = fixed50 || header is "RICEW06" or "RICEW07" or "RICEW08" or "RICEW09";
            bool warm = fixed50 || header is "RICEW04" or "RICEW05" or "RICEW06" or "RICEW07" or "RICEW08" or "RICEW09";
            if (!warm && bytes.Length > 100_000) throw new RigidBodyException("RICE_SNAPSHOT_LENGTH");
            int count = reader.ReadInt32(); long tick = reader.ReadInt64(), start = reader.ReadInt64();
            int fixedTicksPerSecond = fixed50 ? reader.ReadInt32() : 64;
            if (fixed50 && fixedTicksPerSecond != 50) throw new RigidBodyException("RICE_SNAPSHOT_FIXED_RATE");
            var bowlMotionProfile = aligned50 ? (RiceBowlMotionProfile)reader.ReadInt32() : RiceBowlMotionProfile.Continuous;
            if (aligned50 && bowlMotionProfile != RiceBowlMotionProfile.TickAligned50)
                throw new RigidBodyException("RICE_SNAPSHOT_BOWL_PROFILE");
            var adaptiveSolverProfile = refined50 ? (RiceAdaptiveSolverProfile)reader.ReadInt32() : RiceAdaptiveSolverProfile.Compatible;
            if (refined50 && adaptiveSolverProfile != RiceAdaptiveSolverProfile.Refined)
                throw new RigidBodyException("RICE_SNAPSHOT_ADAPTIVE_PROFILE");
            var savedSolver = header == "RICEW02" ? RiceSolverMode.Legacy : (RiceSolverMode)reader.ReadInt32();
            var savedShape = sphere ? (RiceCollisionShape)reader.ReadInt32() : RiceCollisionShape.Capsule;
            if (sphere && savedShape != RiceCollisionShape.Sphere) throw new RigidBodyException("RICE_SNAPSHOT_SHAPE");
            bool local = savedSolver == RiceSolverMode.LocalContacts;
            if (header == "RICEW03" && savedSolver != RiceSolverMode.CachedContacts
                || header == "RICEW04" && savedSolver != RiceSolverMode.PersistentContacts
                || header == "RICEW05" && savedSolver != RiceSolverMode.LocalContacts
                || header == "RICEW06" && savedSolver is not (RiceSolverMode.PersistentContacts or RiceSolverMode.LocalContacts)
                || header == "RICEW07" && savedSolver != RiceSolverMode.SphereContacts
                || header == "RICEW08" && savedSolver != RiceSolverMode.SphereCcd
                || (header is "RICEW09" or "RICEW10" or "RICEW11" or "RICEW12") && savedSolver != RiceSolverMode.SphereAdaptive) throw new RigidBodyException("RICE_SNAPSHOT_SOLVER");
            int warmCount = warm ? reader.ReadInt32() : 0;
            long warmStep = warm ? reader.ReadInt64() : 0;
            if (warmCount is < 0 or > PersistentContactCapacity) throw new RigidBodyException("RICE_SNAPSHOT_CONTACT_COUNT");
            if (warmCount == 0 ? warmStep != 0 : !ValidFixedWarmStep(warmStep, fixedTicksPerSecond))
                throw new RigidBodyException("RICE_SNAPSHOT_CONTACT_STEP");
            if (tick < 0 || tick > long.MaxValue / GrainScalar.Scale - 64 || start < -1 || start > tick)
                throw new RigidBodyException("RICE_SNAPSHOT_CLOCK");
            if (count is < 1 or > 1000) throw new RigidBodyException("RICE_COUNT");
            long bodyOffset = buffer.Position;
            if (warm)
            {
                if (bytes.Length != (refined50 ? 60 : aligned50 ? 56 : fixed50 ? 52 : sphere ? 48 : 44) + count * 96 + warmCount * (local ? 180 : 172)) throw new RigidBodyException("RICE_SNAPSHOT_LENGTH");
                // Reject malformed warm state before allocating the large solver scratch arrays.
                buffer.Position = bodyOffset + count * 96;
                GrainPersistentContact previous = default;
                for (int i = 0; i < warmCount; i++)
                {
                    var contact = ReadContact(reader, local);
                    ValidateSnapshotContact(contact, count, local, savedShape);
                    if (i > 0 && SnapshotContactCompare(previous, contact) >= 0) throw new RigidBodyException("RICE_SNAPSHOT_CONTACT_ORDER");
                    previous = contact;
                }
                buffer.Position = bodyOffset;
            }
            var world = new RiceGrainWorld(count, solver ?? savedSolver, shape ?? savedShape, fixedTicksPerSecond, bowlMotionProfile, adaptiveSolverProfile);
            bool keepWarm = warm && world.SolverMode == savedSolver && world.CollisionShape == savedShape;
            var sourceInertia = world.CollisionShape == savedShape ? (world.inverseAxial, world.inverseTransverse) : InverseInertia(savedShape);
            for (int i = 0; i < count; i++)
            {
                world.position[i] = Read(reader); world.axis[i] = Read(reader); world.velocity[i] = Read(reader); world.momentum[i] = Read(reader);
                Bound(world.position[i], 64 * S, "RICE_POSITION"); Bound(world.velocity[i], 400 * S, "RICE_SPEED");
                if (Math.Abs(GrainVector.Dot(world.axis[i], world.axis[i]).Raw - S) > 4) throw new RigidBodyException("RICE_AXIS_NORM");
                if (world.CollisionShape != savedShape)
                {
                    var sourceOmega = world.momentum[i] * sourceInertia.Item2;
                    if (savedShape != RiceCollisionShape.Sphere)
                        sourceOmega += world.axis[i] * (GrainVector.Dot(world.momentum[i], world.axis[i]) * (sourceInertia.Item1 - sourceInertia.Item2));
                    Bound(sourceOmega, 512 * S, "RICE_ANGULAR_SPEED");
                }
                Bound(world.Response(world.momentum[i], world.axis[i]), 512 * S, "RICE_ANGULAR_SPEED");
            }
            for (int i = 0; i < warmCount; i++)
            {
                var contact = ReadContact(reader, local);
                // Validate all source contacts even when an explicit conversion drops warm state.
                if (keepWarm) world.persistentContacts[i] = contact;
            }
            if (buffer.Position != buffer.Length) throw new RigidBodyException("RICE_SNAPSHOT_TRAILING");
            if (keepWarm)
            { world.persistentContactCount = warmCount; world.persistentStepRaw = warmStep; }
            world.Tick = tick; world.tossStart = start; world.acceptedBowl = world.FixedPoseAt(tick * S, start);
            return world;
        }
        catch (Exception error) when (error is EndOfStreamException or IOException or OverflowException or ArgumentException)
        { throw new RigidBodyException("RICE_SNAPSHOT_INVALID"); }
    }
    private static void Write(BinaryWriter writer, GrainVector value)
    { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); }
    private static GrainVector Read(BinaryReader reader) => new(reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64());
    private static void Write(BinaryWriter writer, GrainPersistentContact value)
    {
        writer.Write(value.A); writer.Write(value.B); writer.Write(value.Feature);
        writer.Write(value.ParameterA); writer.Write(value.ParameterB);
        Write(writer, value.Normal); Write(writer, value.AxisA); Write(writer, value.AxisB);
        Write(writer, value.PositionA); Write(writer, value.PositionB);
        writer.Write(value.NormalImpulse); writer.Write(value.TangentImpulse0); writer.Write(value.TangentImpulse1);
    }
    private static GrainPersistentContact ReadContact(BinaryReader reader, bool local = false) => new()
    {
        A = reader.ReadInt32(), B = reader.ReadInt32(), Feature = reader.ReadInt32(),
        ParameterA = reader.ReadInt64(), ParameterB = reader.ReadInt64(),
        Normal = Read(reader), AxisA = Read(reader), AxisB = Read(reader), PositionA = Read(reader), PositionB = Read(reader),
        NormalImpulse = reader.ReadInt64(), TangentImpulse0 = reader.ReadInt64(), TangentImpulse1 = reader.ReadInt64(),
        PreviousStep = local ? reader.ReadInt64() : 0
    };
    private static int SnapshotContactCompare(GrainPersistentContact a, GrainPersistentContact b)
    {
        int order = a.A.CompareTo(b.A);
        if (order == 0) order = a.B.CompareTo(b.B);
        return order != 0 ? order : a.Feature.CompareTo(b.Feature);
    }
    private static void ValidateSnapshotContact(GrainPersistentContact value, int count, bool local = false, RiceCollisionShape shape = RiceCollisionShape.Capsule)
    {
        if (local && value.PreviousStep is not (16 or 32 or 64 or 128 or 256 or 512 or 1024))
            throw new RigidBodyException("RICE_SNAPSHOT_CONTACT_STEP");
        if (value.A < 0 || value.A >= count || value.B < -1 || value.B >= count
            || value.B >= 0 && (value.A >= value.B || value.Feature is < 0 or > 1)
            || value.B == -1 && value.Feature is < 0 or > 3)
            throw new RigidBodyException("RICE_SNAPSHOT_CONTACT_KEY");
        if (shape == RiceCollisionShape.Sphere && (value.B >= 0 ? value.Feature != 0 : value.Feature is not (0 or 2)))
            throw new RigidBodyException("RICE_SNAPSHOT_CONTACT_KEY");
        long half = shape == RiceCollisionShape.Sphere ? 0 : 3 * S / 20;
        if (value.ParameterA < -half || value.ParameterA > half || value.ParameterB < -half || value.ParameterB > half
            || value.B == -1 && value.ParameterB != 0)
            throw new RigidBodyException("RICE_SNAPSHOT_CONTACT_PARAMETER");
        Bound(value.PositionA, 64 * S, "RICE_SNAPSHOT_CONTACT_POSITION");
        Bound(value.PositionB, 64 * S, "RICE_SNAPSHOT_CONTACT_POSITION");
        // Bound components before dot products so malformed Int64 values cannot overflow validation.
        Bound(value.Normal, S + 4, "RICE_SNAPSHOT_CONTACT_NORMAL");
        Bound(value.AxisA, S + 4, "RICE_SNAPSHOT_CONTACT_AXIS");
        Bound(value.AxisB, S + 4, "RICE_SNAPSHOT_CONTACT_AXIS");
        if (Math.Abs(GrainVector.Dot(value.Normal, value.Normal).Raw - S) > 32)
            throw new RigidBodyException("RICE_SNAPSHOT_CONTACT_NORMAL");
        if (Math.Abs(GrainVector.Dot(value.AxisA, value.AxisA).Raw - S) > 4
            || Math.Abs(GrainVector.Dot(value.AxisB, value.AxisB).Raw - S) > 4)
            throw new RigidBodyException("RICE_SNAPSHOT_CONTACT_AXIS");
        if (value.NormalImpulse is < 0 or > 512 * S)
            throw new RigidBodyException("RICE_SNAPSHOT_CONTACT_IMPULSE");
        long tangentBound = (F(value.NormalImpulse) * F(3 * S / 10)).Raw + 4;
        if (value.TangentImpulse0 < -tangentBound || value.TangentImpulse0 > tangentBound
            || value.TangentImpulse1 < -tangentBound || value.TangentImpulse1 > tangentBound
            || (Int128)value.TangentImpulse0 * value.TangentImpulse0 + (Int128)value.TangentImpulse1 * value.TangentImpulse1
            > (Int128)tangentBound * tangentBound)
            throw new RigidBodyException("RICE_SNAPSHOT_CONTACT_FRICTION");
    }
}
