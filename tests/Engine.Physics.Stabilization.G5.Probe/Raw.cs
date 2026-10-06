using System.Security.Cryptography;
using System.Text;
using Engine.Physics;

namespace Engine.Physics.G5.Probe;

internal sealed record CheckpointValue(string Lane, uint Seed, long Tick, byte[][] Authorities);
internal static class CheckpointCodec
{
    internal const int MaximumAuthorityBytes = 16777216;
    internal static byte[] Encode(string lane, uint seed, long tick, byte[][] authorities)
    {
        using var s = new MemoryStream(); using var w = new BinaryWriter(s, Encoding.UTF8, true);
        w.Write("G5NUM001"u8); w.Write(1u); w.Write(Convert.FromHexString(Program.ManifestSha256));
        w.Write(Array.IndexOf(Program.Lanes, lane)); w.Write(seed); w.Write(tick); w.Write(authorities.Length);
        foreach (var bytes in authorities)
        {
            if (bytes.Length <= 0 || bytes.Length > MaximumAuthorityBytes) throw new InvalidDataException("Checkpoint authority byte budget.");
            w.Write(bytes.Length); w.Write(bytes);
        }
        w.Flush(); byte[] payload = s.ToArray(); return [..payload, ..SHA256.HashData(payload)];
    }
    internal static CheckpointValue Decode(byte[] bytes)
    {
        if (bytes.Length < 100 || bytes.Length > 2 * MaximumAuthorityBytes + 128
            || !SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).AsSpan().SequenceEqual(bytes.AsSpan(bytes.Length - 32)))
            throw new InvalidDataException("Checkpoint complete length/hash.");
        using var s = new MemoryStream(bytes, 0, bytes.Length - 32, false); using var r = new BinaryReader(s, Encoding.UTF8);
        if (!r.ReadBytes(8).AsSpan().SequenceEqual("G5NUM001"u8) || r.ReadUInt32() != 1
            || !r.ReadBytes(32).AsSpan().SequenceEqual(Convert.FromHexString(Program.ManifestSha256))) throw new InvalidDataException("Checkpoint magic/version/manifest.");
        int lane = r.ReadInt32(); uint seed = r.ReadUInt32(); long tick = r.ReadInt64(); int count = r.ReadInt32();
        if (lane < 0 || lane >= Program.Lanes.Length || count != (Program.Lanes[lane] == "R" ? 2 : 1)) throw new InvalidDataException("Checkpoint lane/count.");
        byte[][] authorities = new byte[count][];
        for (int i = 0; i < count; i++)
        {
            int length = r.ReadInt32(); if (length <= 0 || length > MaximumAuthorityBytes || length > s.Length - s.Position) throw new InvalidDataException("Checkpoint nested length.");
            authorities[i] = r.ReadBytes(length); if (authorities[i].Length != length) throw new EndOfStreamException();
        }
        if (s.Position != s.Length) throw new InvalidDataException("Checkpoint unbound tail.");
        return new(Program.Lanes[lane], seed, tick, authorities);
    }
}

internal sealed class RawWriter : IDisposable
{
    private readonly BinaryWriter events, snapshots;
    private readonly StreamWriter states;
    internal RawWriter(string directory)
    {
        Directory.CreateDirectory(directory);
        events = new(File.Create(Path.Combine(directory, "events.bin")), Encoding.UTF8);
        snapshots = new(File.Create(Path.Combine(directory, "snapshots.bin")), Encoding.UTF8);
        states = new(Path.Combine(directory, "states.tsv"), false, new UTF8Encoding(false));
        events.Write("G5EVNT01"u8); events.Write(1u); snapshots.Write("G5SAVE01"u8); snapshots.Write(1u);
    }
    internal byte[] Record(NumericFrame f)
    {
        byte[] value = EncodeFrame(f); events.Write(value.Length); events.Write(value); events.Flush();
        snapshots.Write(f.Tick); snapshots.Write(f.Snapshot.Length); snapshots.Write(f.Snapshot); snapshots.Flush();
        states.Write(f.Lane); states.Write('\t'); states.Write(Program.I(f.Seed)); states.Write('\t'); states.Write(Program.I(f.Tick));
        states.Write('\t'); states.Write(Program.Hash(f.Snapshot));
        foreach (var capture in f.Dynamics)
        {
            states.Write('\t'); states.Write(capture.Role); states.Write(':'); states.Write(Program.I(capture.World.Tick));
            foreach (var b in capture.World.Bodies)
            {
                states.Write('|'); states.Write(Program.I(b.State.Definition.Id)); states.Write(','); states.Write(Program.V(b.State.Position));
                states.Write(','); states.Write(Program.V(b.State.Velocity)); states.Write(','); states.Write(Program.Q(b.State.Orientation));
                states.Write(','); states.Write(Program.V(b.State.AngularMomentum));
            }
        }
        if (f.Yaw is { } y)
        { states.Write('\t'); states.Write(Program.V(y.State.ActorPosition)); states.Write(','); states.Write(Program.Q(y.State.FloorOrientation)); states.Write(','); states.Write(Program.V(y.State.Carry)); }
        states.Write('\n'); states.Flush(); return value;
    }
    internal static byte[] EncodeFrame(NumericFrame f)
    {
        using var s = new MemoryStream(); using var w = new BinaryWriter(s, Encoding.UTF8, true);
        w.Write(f.Lane); w.Write(f.Seed); w.Write(f.Tick); Blob(w, f.Snapshot); w.Write(f.Dynamics.Length);
        foreach (var capture in f.Dynamics)
        {
            var world = capture.World; var r = capture.Result;
            w.Write(capture.Role); w.Write(world.Tick); Blob(w, world.Save());
            w.Write(r.WarmContactCount); w.Write(r.ContinuousImpactCount); w.Write(r.DiscardedJointWarmStartCount); w.Write(r.DiscardedContactWarmStartCount);
            w.Write(r.Events.Length);
            foreach (var e in r.Events)
            { w.Write(e.Substep); Contact(w, e.Contact); w.Write(e.NormalImpulseRaw); Vector(w, e.TangentImpulse); w.Write(e.Continuous); w.Write(e.ProximityBand); }
            w.Write(r.TriggerEvents.Length);
            foreach (var e in r.TriggerEvents) { w.Write(e.Tick); w.Write(e.Pair.ColliderA); w.Write(e.Pair.ColliderB); w.Write((uint)e.Kind); }
            Hits(w, capture.StaticHits);
            var contacts = world.Contacts; w.Write(contacts.Length); foreach (var c in contacts) Contact(w, c);
            var diagnostics = world.JointDiagnostics; w.Write(diagnostics.Length);
            foreach (var d in diagnostics) { w.Write(d.JointId); w.Write(d.AnchorErrorRaw); w.Write(d.AxisErrorRaw); w.Write(d.AngleRaw); }
            var islands = world.Islands; w.Write(islands.Length);
            foreach (var island in islands)
            {
                w.Write(island.Id); w.Write(island.IsSleeping); w.Write(island.BodyIds.Length); foreach (uint id in island.BodyIds) w.Write(id);
                w.Write(island.JointIds.Length); foreach (uint id in island.JointIds) w.Write(id);
            }
            // Every primitive pose, V/L, definition, warm cache, Joint definition/state,
            // sleep state, filter, trigger pair, CCD set and target is in world.Save().
            // Public full-scene queries are additional derived observations, not an oracle.
            if (f.Lane is "D16" or "J18")
            {
                var actor = world.Bodies.Single(b => b.State.Definition.Id == NumericLane.ActorId);
                Hits(w, world.Raycast(actor.State.Position, -PhysicsVector3.UnitY, NumericLane.S, new(1, uint.MaxValue, NumericLane.ActorId, false)));
                Hits(w, world.Overlap(actor, new(1, uint.MaxValue, NumericLane.ActorId, true)));
            }
        }
        w.Write(f.Yaw is not null);
        if (f.Yaw is { } y && f.YawResult is { } result)
        {
            Blob(w, y.QueryWorld.Save()); w.Write(result.Tick); w.Write(result.State.GroundId); Vector(w, result.State.GroundNormal);
            Quaternion(w, result.State.FloorOrientation); Vector(w, result.State.ActorPosition); Vector(w, result.State.Carry); Hits(w, result.SupportHits);
            Vector(w, y.ActorOrbitBounds.Min); Vector(w, y.ActorOrbitBounds.Max); Vector(w, y.FloorOrbitBounds.Min); Vector(w, y.FloorOrbitBounds.Max);
        }
        w.Flush(); return s.ToArray();
    }
    private static void Blob(BinaryWriter w, byte[] bytes) { w.Write(bytes.Length); w.Write(bytes); }
    private static void Vector(BinaryWriter w, PhysicsVector3 v) { w.Write(v.XRaw); w.Write(v.YRaw); w.Write(v.ZRaw); }
    private static void Quaternion(BinaryWriter w, PhysicsQuaternion q) { w.Write(q.XRaw); w.Write(q.YRaw); w.Write(q.ZRaw); w.Write(q.WRaw); }
    private static void Contact(BinaryWriter w, RigidContact c)
    { w.Write(c.BodyA); w.Write(c.BodyB); w.Write(c.ChildA); w.Write(c.ChildB); w.Write(c.FeatureId); Vector(w, c.Point); Vector(w, c.Normal); w.Write(c.PenetrationRaw); }
    private static void Hits(BinaryWriter w, RigidQueryHit[] values)
    {
        w.Write(values.Length);
        foreach (var h in values)
        {
            w.Write(h.TargetId); w.Write(h.ChildId); w.Write(h.TriangleId); w.Write(h.SourceChildId); w.Write(h.FeatureId);
            w.Write(h.FractionRaw); w.Write(h.DistanceRaw); Vector(w, h.Point); Vector(w, h.Normal); w.Write(h.StartedInside); w.Write(h.ProximityBand);
        }
    }
    public void Dispose() { events.Dispose(); snapshots.Dispose(); states.Dispose(); }
}
