using System.Text;

namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    /// <summary>Small complete state. Scratch, wall-clock timings and statistics are derived and omitted.</summary>
    public byte[] Save()
    {
        using var buffer = new MemoryStream(); using var writer = new BinaryWriter(buffer, Encoding.UTF8, true);
        writer.Write(SolverMode == RiceSolverMode.Legacy ? "RICEW02" : "RICEW03");
        writer.Write(Count); writer.Write(Tick); writer.Write(tossStart);
        if (SolverMode != RiceSolverMode.Legacy) writer.Write((int)SolverMode);
        for (int i = 0; i < Count; i++)
        {
            Write(writer, position[i]); Write(writer, axis[i]); Write(writer, velocity[i]); Write(writer, momentum[i]);
        }
        writer.Flush(); return buffer.ToArray();
    }
    public static RiceGrainWorld Load(byte[] bytes) => LoadCore(bytes, null);
    /// <summary>Explicitly converts an accepted snapshot into the selected experimental solver.</summary>
    public static RiceGrainWorld Load(byte[] bytes, RiceSolverMode solver) => LoadCore(bytes, solver);
    private static RiceGrainWorld LoadCore(byte[] bytes, RiceSolverMode? solver)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length > 100_000) throw new RigidBodyException("RICE_SNAPSHOT_LENGTH");
        try
        {
            using var buffer = new MemoryStream(bytes, false); using var reader = new BinaryReader(buffer, Encoding.UTF8);
            string header = reader.ReadString();
            if (header is not ("RICEW02" or "RICEW03")) throw new RigidBodyException("RICE_SNAPSHOT_HEADER");
            int count = reader.ReadInt32(); long tick = reader.ReadInt64(), start = reader.ReadInt64();
            var savedSolver = header == "RICEW02" ? RiceSolverMode.Legacy : (RiceSolverMode)reader.ReadInt32();
            if (header == "RICEW03" && savedSolver != RiceSolverMode.CachedContacts) throw new RigidBodyException("RICE_SNAPSHOT_SOLVER");
            if (tick < 0 || tick > long.MaxValue / GrainScalar.Scale - 64 || start < -1 || start > tick)
                throw new RigidBodyException("RICE_SNAPSHOT_CLOCK");
            var world = new RiceGrainWorld(count, solver ?? savedSolver);
            for (int i = 0; i < count; i++)
            {
                world.position[i] = Read(reader); world.axis[i] = Read(reader); world.velocity[i] = Read(reader); world.momentum[i] = Read(reader);
                Bound(world.position[i], 64 * S, "RICE_POSITION"); Bound(world.velocity[i], 400 * S, "RICE_SPEED");
                if (Math.Abs(GrainVector.Dot(world.axis[i], world.axis[i]).Raw - S) > 4) throw new RigidBodyException("RICE_AXIS_NORM");
                Bound(world.Response(world.momentum[i], world.axis[i]), 512 * S, "RICE_ANGULAR_SPEED");
            }
            if (buffer.Position != buffer.Length) throw new RigidBodyException("RICE_SNAPSHOT_TRAILING");
            world.Tick = tick; world.tossStart = start; world.acceptedBowl = PoseAt(tick * S, start);
            return world;
        }
        catch (Exception error) when (error is EndOfStreamException or IOException or OverflowException or ArgumentException)
        { throw new RigidBodyException("RICE_SNAPSHOT_INVALID"); }
    }
    private static void Write(BinaryWriter writer, GrainVector value)
    { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); }
    private static GrainVector Read(BinaryReader reader) => new(reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64());
}
