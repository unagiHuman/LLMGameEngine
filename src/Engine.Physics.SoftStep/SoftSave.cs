using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Engine.Physics.SoftStep;

/// <summary>
/// Save format of the SoftStep world: magic "PHYSOFT1", SHA-256 of the contract id, then
/// every value that changes the next tick (settings, tick, planes, bodies with pending
/// forces, persistent broad-phase boxes and sleep state, pairs with remembered impulses). Floats are
/// stored as their bits (little endian). The broad-phase order and the id lookup are
/// rebuilt on Load by a unique sort, so they are not stored.
/// </summary>
public static class SoftSave
{
    /// <summary>Contract of this solver's numbers and order (changes when the results may change).</summary>
    public const string ContractId = "engine.physics.softstep/v1 s4 float32 2026-12-19";
    /// <summary>First eight bytes of a SoftStep save.</summary>
    public static ReadOnlySpan<byte> Magic => "PHYSOFT1"u8;
    /// <summary>First eight bytes of a RigidDynamicsWorld save (rejected with SOFT_SAVE_OLD_SOLVER).</summary>
    public static ReadOnlySpan<byte> OldSolverMagic => "PHYDYN01"u8;

    /// <summary>SHA-256 of <see cref="ContractId"/>.</summary>
    public static byte[] ContractFingerprint() => SHA256.HashData(Encoding.UTF8.GetBytes(ContractId));
}

public sealed partial class SoftWorld
{
    /// <summary>Saves the accepted state. Saving does not change the world.</summary>
    public byte[] Save()
    {
        if (pairFriction is not null)
            throw new SoftPhysicsException("SOFT_SAVE_PAIR_MATERIALS", "a world with a pair material table (SetPairMaterials) is not saved.");
        var b = bodies;
        var c = contacts;
        int points = c.TotalPoints();
        int size = 8 + 32 + 16 * 4 + 9 + 8 + 4 + planes.Length * 32 + 4 + b.Count * BodyRecordBytes
            + 4 + c.Count * 10 + points * 45;
        var w = new Writer(new byte[size]);
        w.Bytes(SoftSave.Magic);
        w.Bytes(SoftSave.ContractFingerprint());
        var s = settings;
        w.F(s.Gravity.X); w.F(s.Gravity.Y); w.F(s.Gravity.Z);
        w.I(s.TickRate); w.I(s.Substeps);
        w.F(s.ContactHertz); w.F(s.ContactDampingRatio); w.F(s.MaxPushOutSpeed); w.F(s.LinearSlop); w.F(s.SpeculativeDistance);
        w.F(s.AabbMargin); w.F(s.RestitutionThreshold); w.F(s.MaxLinearSpeed); w.F(s.MaxAngularSpeed); w.F(s.WorldHalfExtent);
        w.F(s.ContactRefreshDistance);
        w.B(s.SleepEnabled ? (byte)1 : (byte)0); w.F(s.SleepSpeed); w.F(s.SleepTime);
        w.L(tick);
        w.I(planes.Length);
        foreach (var p in planes)
        {
            w.U(p.Id); w.F(p.Normal.X); w.F(p.Normal.Y); w.F(p.Normal.Z); w.F(p.Offset); w.F(p.Material.Friction); w.F(p.Material.Restitution); w.F(p.Material.RollingResistance);
        }
        w.I(b.Count);
        for (int i = 0; i < b.Count; i++)
        {
            w.U(b.Id[i]); w.B(b.Kind[i]); w.B(b.Static[i]);
            for (int col = 0; col < SoftBodyColumns.FloatColumns; col++) w.F(b.F[col][i]);
            w.B(b.Asleep[i]); w.I(b.Quiet[i]); w.U(b.Island[i]);
        }
        w.I(c.Count);
        for (int k = 0; k < c.Count; k++)
        {
            w.UL(c.Keys[k]);
            int pc = c.PointCount[k];
            w.B((byte)pc);
            w.B(c.Color[k]);
            for (int q = 0; q < pc; q++)
            {
                ref readonly SoftStoredPoint sp = ref c.Points[k * 4 + q];
                w.U(sp.Feature); w.F(sp.NormalImpulse); w.F(sp.FrictionImpulse.X); w.F(sp.FrictionImpulse.Y); w.F(sp.FrictionImpulse.Z);
                w.B(sp.HasAnchor);
                w.F(sp.AnchorA.X); w.F(sp.AnchorA.Y); w.F(sp.AnchorA.Z); w.F(sp.AnchorB.X); w.F(sp.AnchorB.Y); w.F(sp.AnchorB.Z);
            }
        }
        if (w.Position != size) throw new InvalidOperationException("SoftStep save size mismatch.");
        return w.Buffer;
    }

    /// <summary>
    /// Loads a SoftStep save. A RigidDynamicsWorld save (PHYDYN01) stops with SOFT_SAVE_OLD_SOLVER;
    /// another contract stops with SOFT_SAVE_CONTRACT; damaged data with SOFT_SAVE_TRUNCATED or SOFT_SAVE_INVALID.
    /// </summary>
    public static SoftWorld Load(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 8 && data[..8].SequenceEqual(SoftSave.OldSolverMagic))
            throw new SoftPhysicsException("SOFT_SAVE_OLD_SOLVER", "this is a RigidDynamicsWorld save (PHYDYN01); load it with RigidDynamicsWorld. SoftStep reads only PHYSOFT1.");
        if (data.Length < 8 || !data[..8].SequenceEqual(SoftSave.Magic))
            throw new SoftPhysicsException("SOFT_SAVE_MAGIC", "not a SoftStep save (expected PHYSOFT1).");
        var r = new Reader(data);
        r.Skip(8);
        if (!r.Bytes(32).SequenceEqual(SoftSave.ContractFingerprint()))
            throw new SoftPhysicsException("SOFT_SAVE_CONTRACT", $"the save was written under another SoftStep contract; this build reads '{SoftSave.ContractId}'.");
        var settings = new SoftWorldSettings
        {
            Gravity = new(r.F(), r.F(), r.F()),
            TickRate = r.I(),
            Substeps = r.I(),
            ContactHertz = r.F(),
            ContactDampingRatio = r.F(),
            MaxPushOutSpeed = r.F(),
            LinearSlop = r.F(),
            SpeculativeDistance = r.F(),
            AabbMargin = r.F(),
            RestitutionThreshold = r.F(),
            MaxLinearSpeed = r.F(),
            MaxAngularSpeed = r.F(),
            WorldHalfExtent = r.F(),
            ContactRefreshDistance = r.F(),
            SleepEnabled = SleepFlag(r.B()),
            SleepSpeed = r.F(),
            SleepTime = r.F(),
        };
        long tick = r.L();
        int planeCount = r.Count(32);
        var planes = new SoftPlane[planeCount];
        for (int i = 0; i < planeCount; i++)
            planes[i] = new(r.U(), new(r.F(), r.F(), r.F()), r.F(), new(r.F(), r.F(), r.F()));
        SoftWorld world;
        try { world = new SoftWorld(settings, planes); }
        catch (SoftPhysicsException e) { throw new SoftPhysicsException("SOFT_SAVE_INVALID", e.Message); }
        // The constructor normalises plane normals; restore the saved bits exactly.
        world.planes = planes;
        world.tick = tick;
        int count = r.Count(BodyRecordBytes);
        var b = world.bodies;
        b.Reserve(count);
        b.Count = count;
        for (int i = 0; i < count; i++)
        {
            b.Id[i] = r.U();
            b.Kind[i] = r.B();
            b.Static[i] = r.B();
            for (int col = 0; col < SoftBodyColumns.FloatColumns; col++) b.F[col][i] = r.F();
            b.Asleep[i] = r.B(); b.Quiet[i] = r.I(); b.Island[i] = r.U();
            if (b.Asleep[i] > 1 || b.Quiet[i] < 0 || (b.Asleep[i] != 0) != (b.Island[i] != 0) || (b.Static[i] != 0 && b.Asleep[i] != 0)
                || (b.Asleep[i] != 0 && !settings.SleepEnabled))
                throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"body record {i} has an invalid sleep state.");
            if (b.Kind[i] > 1 || b.Static[i] > 1 || b.Id[i] == 0) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"body record {i} is damaged.");
            for (int col = 0; col < SoftBodyColumns.FloatColumns; col++)
                if (!SoftMath.IsFinite(b.F[col][i])) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"body {b.Id[i]} has a non-finite value.");
        }
        b.ClearWorldSlot();
        world.RebuildLookup();
        for (int i = 1; i < count; i++)
            if (world.lookupIds[i - 1] == world.lookupIds[i]) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"body id {world.lookupIds[i]} appears twice.");
        world.EnsureOrderCapacity(count);
        var minX = b.F[SoftBodyColumns.FatMinX];
        var keys = new float[count];
        var ids = new uint[count];
        for (int i = 0; i < count; i++) { world.order[i] = i; keys[i] = minX[i]; ids[i] = b.Id[i]; }
        // (fat min x, id) is a total order: the insertion sort of Step gives the same.
        Array.Sort(world.order, 0, count, Comparer<int>.Create((x, y) =>
            keys[x] < keys[y] ? -1 : keys[x] > keys[y] ? 1 : ids[x].CompareTo(ids[y])));
        int pairCount = r.Count(10);
        var c = world.contacts;
        c.Reserve(pairCount);
        c.Count = pairCount;
        for (int k = 0; k < pairCount; k++)
        {
            c.Keys[k] = r.UL();
            if (k > 0 && c.Keys[k] <= c.Keys[k - 1]) throw new SoftPhysicsException("SOFT_SAVE_INVALID", "pairs are not in ascending key order.");
            int pc = r.B();
            if (pc > 4) throw new SoftPhysicsException("SOFT_SAVE_INVALID", "a pair has more than four points.");
            c.PointCount[k] = (byte)pc;
            byte color = r.B();
            if (color >= SoftWorld.MaxColors && color != SoftContactSet.NoColor)
                throw new SoftPhysicsException("SOFT_SAVE_INVALID", "a pair colour is out of range.");
            c.Color[k] = color;
            for (int q = 0; q < pc; q++)
            {
                ref SoftStoredPoint sp = ref c.Points[k * 4 + q];
                sp.Feature = r.U();
                sp.NormalImpulse = r.F();
                sp.FrictionImpulse = new(r.F(), r.F(), r.F());
                sp.HasAnchor = r.B();
                if (sp.HasAnchor > 1) throw new SoftPhysicsException("SOFT_SAVE_INVALID", "a friction anchor flag is not 0 or 1.");
                sp.AnchorA = new(r.F(), r.F(), r.F());
                sp.AnchorB = new(r.F(), r.F(), r.F());
            }
        }
        if (!r.AtEnd) throw new SoftPhysicsException("SOFT_SAVE_INVALID", "trailing bytes after the contact list.");
        return world;
    }

    private const int BodyRecordBytes = 4 + 2 + SoftBodyColumns.FloatColumns * 4 + 1 + 4 + 4;

    private static bool SleepFlag(byte v) =>
        v <= 1 ? v == 1 : throw new SoftPhysicsException("SOFT_SAVE_INVALID", "the sleep flag is not 0 or 1.");

    private ref struct Writer(byte[] buffer)
    {
        internal readonly byte[] Buffer = buffer;
        internal int Position;
        internal void Bytes(ReadOnlySpan<byte> s) { s.CopyTo(Buffer.AsSpan(Position)); Position += s.Length; }
        internal void B(byte v) { Buffer[Position++] = v; }
        internal void I(int v) { BinaryPrimitives.WriteInt32LittleEndian(Buffer.AsSpan(Position), v); Position += 4; }
        internal void U(uint v) { BinaryPrimitives.WriteUInt32LittleEndian(Buffer.AsSpan(Position), v); Position += 4; }
        internal void L(long v) { BinaryPrimitives.WriteInt64LittleEndian(Buffer.AsSpan(Position), v); Position += 8; }
        internal void UL(ulong v) { BinaryPrimitives.WriteUInt64LittleEndian(Buffer.AsSpan(Position), v); Position += 8; }
        internal void F(float v) => I(BitConverter.SingleToInt32Bits(v));
    }

    private ref struct Reader(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> data = data;
        private int position;
        internal readonly bool AtEnd => position == data.Length;
        private ReadOnlySpan<byte> Take(int n)
        {
            if (data.Length - position < n) throw new SoftPhysicsException("SOFT_SAVE_TRUNCATED", $"the save ends at byte {data.Length}, {n} more bytes expected at {position}.");
            var s = data.Slice(position, n);
            position += n;
            return s;
        }
        internal void Skip(int n) => Take(n);
        internal ReadOnlySpan<byte> Bytes(int n) => Take(n);
        internal byte B() => Take(1)[0];
        internal int I() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
        internal uint U() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
        internal long L() => BinaryPrimitives.ReadInt64LittleEndian(Take(8));
        internal ulong UL() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));
        internal float F() => BitConverter.Int32BitsToSingle(I());
        internal int Count(int minimumRecord)
        {
            int n = I();
            if (n < 0 || (long)n * minimumRecord > data.Length - position) throw new SoftPhysicsException("SOFT_SAVE_TRUNCATED", $"record count {n} does not fit in the save.");
            return n;
        }
    }
}
