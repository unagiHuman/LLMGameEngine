using System.Security.Cryptography;

namespace Engine.Physics.StabilizationFocused.Probe;

internal static class LegacyInitial
{
    private const long S = Fixtures.S, R = Fixtures.R, Skin = Fixtures.Skin;
    private const string Manifest = "b112d8009f2fa844f361b7f5ea8ee9799c004c0ea065367e421160f59d1cc07b";
    internal static void Compare()
    {
        if (Program.OldParent is null) return;
        string[] ids = ["R", "D16", "Y17", "J18"];
        for (int index = 0; index < ids.Length; index++) foreach (uint seed in Program.Seeds)
        {
            string id = ids[index], name = $"codec-old-parent-{id}-{seed:x8}";
            byte[] bytes = File.ReadAllBytes(Path.Combine(Program.OldParent, "CoreCLR", id + "-" + seed.ToString("x8"), "initial.bin"));
            if (bytes.Length < 100 || bytes.Length > 2 * 16777216 + 128
                || !SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).AsSpan().SequenceEqual(bytes.AsSpan(bytes.Length - 32))) throw new InvalidDataException("Old initial length/hash.");
            using var s = new MemoryStream(bytes, 0, bytes.Length - 32, false); using var r = new BinaryReader(s);
            Program.Check(name + "-fixed-envelope", r.ReadBytes(8).AsSpan().SequenceEqual("G5NUM001"u8) && r.ReadUInt32() == 1
                && r.ReadBytes(32).AsSpan().SequenceEqual(Convert.FromHexString(Manifest)) && r.ReadInt32() == index
                && r.ReadUInt32() == seed && r.ReadInt64() == 0 && r.ReadInt32() == (id == "R" ? 2 : 1));
            byte[][] actual = InitialAuthorities(id, seed);
            for (int a = 0; a < actual.Length; a++)
            {
                int length = r.ReadInt32(); if (length <= 0 || length > 16777216 || length > s.Length - s.Position) throw new InvalidDataException("Old initial nested length.");
                Program.Equal(name + "-authority-" + a, r.ReadBytes(length), actual[a]);
            }
            Program.Check(name + "-no-tail", s.Position == s.Length);
        }
        // Compare sixteen initial fixture envelopes' public-authority bytes.
        // Their parent status (including failed g5-f1) is never inherited.
    }
    private static byte[][] InitialAuthorities(string id, uint seed)
    {
        if (id is "D16" or "J18") return [new Lane(id == "D16" ? "D" : "J", seed, stabilized: false).Save()];
        if (id == "R")
        {
            PhysicsVector3 Position(uint body) => new(((long)body - 2) * 8 * S, 4 * S, 0);
            PhysicsVector3 Velocity(uint body)
            {
                long jitter = ((seed >> (checked((int)body) * 3)) & 15) * 256L;
                return new(body == 2 ? -S / 256 - jitter : S / 256 + jitter, 0, body == 3 ? -S / 512 : S / 512);
            }
            var free = new RigidDynamicsWorld([
                Fixtures.Shape(1, RigidGeometry.Sphere(R), Position(1), S, Velocity(1)),
                Fixtures.Shape(2, RigidGeometry.Box(new(R, R, R)), Position(2), 2 * S, Velocity(2)),
                Fixtures.Shape(3, RigidGeometry.Capsule(R, R), Position(3), 3 * S, Velocity(3))
            ], settings: new(default, 0, 0, true));
            long jitter = ((seed ^ (seed >> 16)) & 255) * 17L;
            var support = new RigidDynamicsWorld([
                Fixtures.Shape(11, RigidGeometry.Sphere(R), new(4 * S + jitter, R + Skin, 0)),
                Fixtures.Shape(12, RigidGeometry.Sphere(R), new(4 * S + jitter + S / 4, R + Skin, 0), 2 * S),
                Fixtures.Box(13, new(-4 * S, R + Skin, 0))
            ], [new(Fixtures.Plane, PhysicsVector3.UnitY, 0)], new(new(0, -8 * S, 0), 0, S / 2, true),
                [Fixtures.Ball with { BodyA = 11, BodyB = 12 }], continuousBodies: [11, 12, 13], sleep: new(QuietTicks: 16), contactManifoldCcd: true);
            return [free.Save(), support.Save()];
        }
        if (id != "Y17") throw new InvalidDataException("Old lane.");
        var anchor = new PhysicsVector3(S / 2 + (seed & 255) * 17L, 0, -S / 3 + ((seed >> 8) & 255) * 11L);
        var query = new RigidDynamicsWorld([
            Fixtures.Shape(Fixtures.Actor, RigidGeometry.Capsule(R, S / 4), new(anchor.XRaw, S / 2 + Skin, anchor.ZRaw), stat: true),
            Fixtures.Shape(Fixtures.Plane, RigidGeometry.Box(new(2 * S, R, 2 * S)), default, stat: true)
        ], settings: new(default, 0, 0, true));
        return [new YawBoxCarryWorld(query, new(Fixtures.Actor, Fixtures.Plane, anchor, Skin)).Save()];
    }
}
