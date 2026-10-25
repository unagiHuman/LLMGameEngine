using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Physics;
using Engine.Physics.Session;

namespace Engine.Gameplay.Scene;

public sealed partial class CombatSystem
{
    public const int MaximumSnapshotBytes = 262144;
    private string DefinitionHash() => CombatCodec.Hash(w =>
    {
        w.Write(limits.ActiveAttacks); w.Write(limits.HitsPerStep); w.Write(limits.Cooldowns); w.Write(Definitions.Count);
        foreach (var d in Definitions)
        {
            w.Write(d.Id); w.Write((int)d.Kind); w.Write(d.Damage); w.Write(d.Radius.Raw); w.Write(d.Lifetime.Raw); w.Write(d.Cooldown.Raw); w.Write(d.Speed.Raw); w.Write(d.Knockback.Raw);
            w.Write(d.FriendlyFire); w.Write(d.FollowSource); w.Write(d.Layer); w.Write(d.Mask);
        }
    });
    public byte[] Save()
    {
        Outside(); return CombatCodec.Save(signature, w =>
        {
            w.Write(tick); w.Write(serial); w.Write(paused); w.Write(cooldowns.Count);
            foreach (var c in cooldowns.OrderBy(c => c.Source.Entity).ThenBy(c => c.Source.Handle.Index).ThenBy(c => c.Source.Handle.Generation).ThenBy(c => c.Source.ColliderId).ThenBy(c => c.Definition, StringComparer.Ordinal))
            { CombatCodec.Owner(w, c.Source); w.Write(c.Definition); w.Write(c.Remaining); }
            w.Write(attacks.Count);
            foreach (var a in attacks.OrderBy(a => a.Id))
            {
                w.Write(a.Id); w.Write(a.Definition); CombatCodec.Owner(w, a.Source); CombatCodec.Vector(w, a.Position); CombatCodec.Vector(w, a.Direction); CombatCodec.Vector(w, a.Offset); w.Write(a.Remaining); w.Write(a.Hit.Count);
                foreach (var h in a.Hit.OrderBy(h => h.Entity).ThenBy(h => h.Handle.Index).ThenBy(h => h.Handle.Generation).ThenBy(h => h.ColliderId)) CombatCodec.Owner(w, h);
            }
        });
    }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside();
        try { RestoreCore(bytes); }
        catch (IOException) { throw new GameException("COMBAT_SNAPSHOT_STATE"); }
        catch (FormatException) { throw new GameException("COMBAT_SNAPSHOT_STATE"); }
    }
    private void RestoreCore(ReadOnlySpan<byte> bytes)
    {
        using var r = CombatCodec.Open(bytes, signature); long nextTick = r.ReadInt64(), nextSerial = r.ReadInt64(); bool nextPaused = CombatCodec.Boolean(r);
        if (nextTick < 0 || nextSerial < 0) throw new GameException("COMBAT_SNAPSHOT_STATE");
        int count = CombatCodec.Count(r, limits.Cooldowns); var timers = new List<Cooldown>(); var keys = new HashSet<(PhysicsQueryOwner, string)>();
        for (int i = 0; i < count; i++)
        {
            var source = CombatCodec.Owner(r); string id = ReadDefinition(r); long remaining = r.ReadInt64();
            if (remaining < 1 || remaining > definitions[id].Cooldown.Raw || !keys.Add((source, id))) throw new GameException("COMBAT_SNAPSHOT_STATE"); timers.Add(new(source, id, remaining));
        }
        count = CombatCodec.Count(r, limits.ActiveAttacks); var next = new List<Attack>(); long previous = 0;
        for (int i = 0; i < count; i++)
        {
            long id = r.ReadInt64(); string definition = ReadDefinition(r); var d = definitions[definition]; var source = CombatCodec.Owner(r);
            var position = CombatCodec.Vector(r); CombatMath.Point(position); var direction = CombatCodec.Vector(r); var offset = CombatCodec.Vector(r); long remaining = r.ReadInt64();
            CombatMath.Vector(direction, CombatMath.S + 16, "COMBAT_SNAPSHOT_STATE"); CombatMath.Vector(offset, 8*CombatMath.S, "COMBAT_SNAPSHOT_STATE");
            if (id <= previous || id > nextSerial || remaining < 1 || remaining > d.Lifetime.Raw || Math.Abs(direction.LengthRaw() - CombatMath.S) > 16) throw new GameException("COMBAT_SNAPSHOT_STATE");
            var hit = new HashSet<PhysicsQueryOwner>(); int n = CombatCodec.Count(r, MaximumActors);
            for (int j = 0; j < n; j++) { var owner = CombatCodec.Owner(r); if (owner == source || !hit.Add(owner)) throw new GameException("COMBAT_SNAPSHOT_STATE"); }
            if (d.Kind == CombatAttackKind.Projectile && hit.Count != 0) throw new GameException("COMBAT_SNAPSHOT_STATE");
            next.Add(new(id, definition, source, position, direction, offset, remaining, hit)); previous = id;
        }
        if (r.BaseStream.Position != r.BaseStream.Length || nextTick == 0 && (nextSerial != 0 || next.Count != 0 || timers.Count != 0)) throw new GameException("COMBAT_SNAPSHOT_STATE");
        var result = new CombatFrame(nextTick, nextTick, [], [], [], Views(next));
        tick = nextTick; serial = nextSerial; paused = nextPaused; attacks = next; cooldowns = timers; frame = result;
        string ReadDefinition(BinaryReader reader) { string s = reader.ReadString(); if (!definitions.ContainsKey(s)) throw new GameException("COMBAT_SNAPSHOT_STATE"); return s; }
    }
}

internal static class CombatCodec
{
    internal static string Hash(Action<BinaryWriter> write)
    { using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true); write(w); w.Flush(); return Convert.ToHexStringLower(SHA256.HashData(stream.ToArray())); }
    internal static byte[] Save(string signature, Action<BinaryWriter> write)
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true);
        w.Write("COMBT001"u8); w.Write(Convert.FromHexString(signature)); write(w); w.Flush(); byte[] payload = stream.ToArray();
        if (payload.Length + 32 > CombatSystem.MaximumSnapshotBytes) throw new GameException("COMBAT_SNAPSHOT_CAPACITY");
        return payload.Concat(SHA256.HashData(payload)).ToArray();
    }
    internal static BinaryReader Open(ReadOnlySpan<byte> bytes, string signature)
    {
        if (bytes.Length < 72 || bytes.Length > CombatSystem.MaximumSnapshotBytes || !bytes[..8].SequenceEqual("COMBT001"u8) || !bytes.Slice(8, 32).SequenceEqual(Convert.FromHexString(signature))
            || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]), bytes[^32..])) throw new GameException("COMBAT_SNAPSHOT");
        var r = new BinaryReader(new MemoryStream(bytes[..^32].ToArray(), false), Encoding.UTF8); r.BaseStream.Position = 40; return r;
    }
    internal static int Count(BinaryReader r, int maximum) { int n = r.ReadInt32(); return n >= 0 && n <= maximum ? n : throw new GameException("COMBAT_SNAPSHOT_STATE"); }
    internal static bool Boolean(BinaryReader r) => r.ReadByte() switch { 0 => false, 1 => true, _ => throw new GameException("COMBAT_SNAPSHOT_STATE") };
    internal static void Vector(BinaryWriter w, PhysicsVector3 p) { w.Write(p.XRaw); w.Write(p.YRaw); w.Write(p.ZRaw); }
    internal static PhysicsVector3 Vector(BinaryReader r) => new(r.ReadInt64(), r.ReadInt64(), r.ReadInt64());
    internal static void Owner(BinaryWriter w, PhysicsQueryOwner o) { w.Write(Encoding.ASCII.GetBytes(o.Entity.ToString())); w.Write(o.Handle.Index); w.Write(o.Handle.Generation); w.Write(o.ColliderId); }
    internal static PhysicsQueryOwner Owner(BinaryReader r)
    {
        if (!EntityId.TryParse(Encoding.ASCII.GetString(r.ReadBytes(36)), out var id)) throw new GameException("COMBAT_SNAPSHOT_STATE");
        var o = new PhysicsQueryOwner(id, new(r.ReadInt32(), r.ReadUInt32()), r.ReadUInt32()); CombatMath.Owner(o); return o;
    }
}
