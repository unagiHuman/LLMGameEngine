using System.Security.Cryptography;
using System.Text;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Engine.Gameplay.Scene;

public sealed partial class SpawnDirector
{
    public const int MaximumSnapshotBytes = 65536;
    private string DefinitionHash() => SpawnCodec.Hash(w =>
    {
        w.Write(scope); w.Write(seed); w.Write(limits.Alive); w.Write(limits.Pending); w.Write(limits.NewPerStep); w.Write(limits.PlacementAttempts); w.Write(Waves.Count);
        foreach (var wave in Waves)
        {
            w.Write(wave.Id); w.Write(wave.Delay.Raw); w.Write(wave.WaitForClear); w.Write(wave.Condition?.Fingerprint ?? ""); w.Write(wave.Entries.Count);
            foreach (var e in wave.Entries)
            {
                w.Write(e.Archetype); w.Write(e.Count); w.Write(e.Interval.Raw); w.Write(e.Delay.Raw); w.Write(e.Condition?.Fingerprint ?? ""); w.Write((int)e.Region.Kind);
                SpawnCodec.Vector(w, e.Region.Minimum); SpawnCodec.Vector(w, e.Region.Maximum); w.Write(e.Region.Positions.Count); foreach (var p in e.Region.Positions) SpawnCodec.Vector(w, p);
            }
        }
    });
    public byte[] Save()
    {
        Outside(); return SpawnCodec.Save(signature, w =>
        {
            w.Write(tick); w.Write(serial); w.Write(accepted); w.Write(retired); w.Write(random); w.Write(paused); w.Write(armed); w.Write(wave); w.Write(cursor); w.Write(age); w.Write(elapsed);
            w.Write(counts.Length); foreach (int n in counts) w.Write(n);
            w.Write(pending.Count); foreach (var p in pending.OrderBy(p => p.Ticket)) WriteRequest(w, p);
            w.Write(live.Count); foreach (var l in live.OrderBy(l => l.Request.Ticket)) { WriteRequest(w, l.Request); w.Write(l.Entity.Lifetime!.Value.Index); w.Write(l.Entity.Lifetime.Value.Generation); }
        });
    }
    private static void WriteRequest(BinaryWriter w, SpawnRequest p) { w.Write(p.Ticket); w.Write(p.Wave); w.Write(p.Entry); SpawnCodec.Vector(w, p.Position); }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside();
        try { RestoreCore(bytes); }
        catch (IOException) { throw new GameException("SPAWN_SNAPSHOT_STATE"); }
    }
    private void RestoreCore(ReadOnlySpan<byte> bytes)
    {
        using var r = SpawnCodec.Open(bytes, signature);
        long t = r.ReadInt64(), s = r.ReadInt64(), a = r.ReadInt64(), retiredCount = r.ReadInt64(); uint rng = r.ReadUInt32(); bool p = SpawnCodec.Boolean(r), started = SpawnCodec.Boolean(r);
        int at = r.ReadInt32(), nextCursor = r.ReadInt32(); long nextAge = r.ReadInt64(), nextElapsed = r.ReadInt64(); int n = SpawnCodec.Count(r, 16);
        if (t < 0 || s < 0 || a < 0 || a > s || retiredCount < 0 || retiredCount > a || rng == 0 || at < 0 || at > Waves.Count || nextAge < 0 || nextElapsed < 0
            || n != (at == Waves.Count ? 0 : Waves[at].Entries.Count) || nextCursor < 0 || nextCursor >= Math.Max(1, n) || !started && nextElapsed != 0
            || at == Waves.Count && (started || nextAge != 0 || nextElapsed != 0)) throw new GameException("SPAWN_SNAPSHOT_STATE");
        var issued = new int[n]; for (int i = 0; i < n; i++) { issued[i] = r.ReadInt32(); if (issued[i] < 0 || issued[i] > Waves[at].Entries[i].Count || !started && issued[i] != 0) throw new GameException("SPAWN_SNAPSHOT_STATE"); }
        long prior = Waves.Take(at).Sum(w => (long)w.Entries.Sum(e => e.Count)); if (s != prior + issued.Sum(i => (long)i)) throw new GameException("SPAWN_SNAPSHOT_STATE");
        var known = new HashSet<long>(); var entities = new HashSet<Engine.Contracts.EntityId>();
        var nextPending = new List<SpawnRequest>(); int count = SpawnCodec.Count(r, limits.Pending); long last = 0;
        for (int i = 0; i < count; i++) { var request = ReadRequest(); if (request.Ticket <= last || request.Wave != at) throw new GameException("SPAWN_SNAPSHOT_STATE"); last = request.Ticket; nextPending.Add(request); }
        var nextLive = new List<SpawnLease>(); count = SpawnCodec.Count(r, limits.Alive); last = 0;
        for (int i = 0; i < count; i++)
        {
            var request = ReadRequest(); int index = r.ReadInt32(); uint generation = r.ReadUInt32();
            if (index < 0 || generation == 0 || request.Ticket <= last || request.Wave < at && Waves[request.Wave].WaitForClear || !entities.Add(request.Entity)) throw new GameException("SPAWN_SNAPSHOT_STATE");
            last = request.Ticket; nextLive.Add(new(request, new(request.Entity, new(index, generation))));
        }
        if (r.BaseStream.Position != r.BaseStream.Length || nextPending.Count + nextLive.Count > limits.Alive || s - a != nextPending.Count || a - retiredCount != nextLive.Count
            || t == 0 && (s != 0 || at != 0 || nextAge != 0 || started || rng != seed)) throw new GameException("SPAWN_SNAPSHOT_STATE");
        foreach (var g in nextPending.Concat(nextLive.Select(l => l.Request)).GroupBy(p => (p.Wave, p.Entry)))
            if (g.Count() > (g.Key.Wave == at ? issued[g.Key.Entry] : Waves[g.Key.Wave].Entries[g.Key.Entry].Count)) throw new GameException("SPAWN_SNAPSHOT_STATE");
        var result = MakeFrame([], [], t, at, started, nextAge, nextElapsed, s, a, retiredCount, issued);
        tick = t; serial = s; accepted = a; retired = retiredCount; random = rng; paused = p; armed = started; wave = at; cursor = nextCursor; age = nextAge; elapsed = nextElapsed; counts = issued; pending = nextPending; live = nextLive; frame = result;
        SpawnRequest ReadRequest()
        {
            long id = r.ReadInt64(); int w = r.ReadInt32(), entry = r.ReadInt32(); var position = SpawnCodec.Vector(r);
            if (id < 1 || id > s || !known.Add(id) || w < 0 || w >= Waves.Count || w > at || entry < 0 || entry >= Waves[w].Entries.Count || !Waves[w].Entries[entry].Region.Contains(position)) throw new GameException("SPAWN_SNAPSHOT_STATE");
            long before = Waves.Take(w).Sum(v => (long)v.Entries.Sum(e => e.Count)); if (id <= before || id > before + Waves[w].Entries.Sum(e => e.Count)) throw new GameException("SPAWN_SNAPSHOT_STATE");
            return new(id, Entity(id), Waves[w].Entries[entry].Archetype, position, w, entry);
        }
    }
}

internal static class SpawnCodec
{
    internal static string Hash(Action<BinaryWriter> write)
    { using var s = new MemoryStream(); using var w = new BinaryWriter(s, Encoding.UTF8, true); write(w); w.Flush(); return Convert.ToHexStringLower(SHA256.HashData(s.ToArray())); }
    internal static byte[] Save(string signature, Action<BinaryWriter> write)
    {
        using var s = new MemoryStream(); using var w = new BinaryWriter(s, Encoding.UTF8, true); w.Write("SPAWN001"u8); w.Write(Convert.FromHexString(signature)); write(w); w.Flush(); var bytes = s.ToArray();
        if (bytes.Length + 32 > SpawnDirector.MaximumSnapshotBytes) throw new GameException("SPAWN_SNAPSHOT_CAPACITY"); return bytes.Concat(SHA256.HashData(bytes)).ToArray();
    }
    internal static BinaryReader Open(ReadOnlySpan<byte> bytes, string signature)
    {
        if (bytes.Length < 72 || bytes.Length > SpawnDirector.MaximumSnapshotBytes || !bytes[..8].SequenceEqual("SPAWN001"u8) || !bytes.Slice(8, 32).SequenceEqual(Convert.FromHexString(signature))
            || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]), bytes[^32..])) throw new GameException("SPAWN_SNAPSHOT");
        var r = new BinaryReader(new MemoryStream(bytes[..^32].ToArray(), false)); r.BaseStream.Position = 40; return r;
    }
    internal static int Count(BinaryReader r, int maximum) { int n = r.ReadInt32(); return n >= 0 && n <= maximum ? n : throw new GameException("SPAWN_SNAPSHOT_STATE"); }
    internal static bool Boolean(BinaryReader r) => r.ReadByte() switch { 0 => false, 1 => true, _ => throw new GameException("SPAWN_SNAPSHOT_STATE") };
    internal static void Vector(BinaryWriter w, PhysicsVector3 p) { w.Write(p.XRaw); w.Write(p.YRaw); w.Write(p.ZRaw); }
    internal static PhysicsVector3 Vector(BinaryReader r) { var p = new PhysicsVector3(r.ReadInt64(), r.ReadInt64(), r.ReadInt64()); SpawnMath.Point(p); return p; }
}
