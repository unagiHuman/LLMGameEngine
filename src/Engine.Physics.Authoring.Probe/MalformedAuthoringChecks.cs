using System.Buffers.Binary;
using System.Security.Cryptography;
using Engine.Physics.Session;

namespace Engine.Physics.Authoring.Probe;

internal static partial class MutableAuthoringChecks
{
    /// <summary>
    /// Seven malformed-payload cases. RejectLoad also verifies that the original
    /// owner retains every saved byte; these cases contribute fourteen checks.
    /// The outer Session digest is repaired so rejection must inspect its owned
    /// pending payload. Cook attacks repair the authoring digest as well.
    /// </summary>
    private static void MalformedAuthoringDraftChecks()
    {
        var owner = FixtureSession();
        QueueMixed(owner);
        byte[] source = owner.Save();
        var plane = MalformedEnvelope(source, "RIGPLN14"u8);
        var mesh = MalformedEnvelope(source, "RIGMSH14"u8);

        // QueueMixed must carry a real same-ID filter, rather than a fabricated
        // codec success fixture. Only the copied serialized request is altered.
        if (source[plane.Offset + 48] != 1
            || BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(plane.Offset + 49, 4)) != 501u)
            throw new InvalidOperationException("Plane attack fixture requires its explicit collider-501 filter.");

        MalformedReject("v14-plane-envelope-magic-resha", owner, source, plane,
            (bad, offset) => bad[offset] ^= 1, repairEnvelope: true,
            "MUTABLE_TERRAIN_AUTHORING_FORMAT");
        MalformedReject("v14-plane-envelope-version-resha", owner, source, plane,
            (bad, offset) => BinaryPrimitives.WriteUInt32LittleEndian(bad.AsSpan(offset + 8, 4), 15u),
            repairEnvelope: true, "MUTABLE_TERRAIN_AUTHORING_FORMAT");
        MalformedReject("v14-plane-filter-wrong-collider-resha", owner, source, plane,
            (bad, offset) => BinaryPrimitives.WriteUInt32LittleEndian(bad.AsSpan(offset + 49, 4), 502u),
            repairEnvelope: true, "MUTABLE_TERRAIN_FILTER");

        MalformedReject("v14-mesh-envelope-inner-hash", owner, source, mesh,
            (bad, offset) => bad[offset + mesh.Length - 1] ^= 1,
            repairEnvelope: false, "MUTABLE_TERRAIN_AUTHORING_HASH");

        var cooked = MalformedCookedMesh(source, mesh);
        MalformedReject("v14-mesh-cook-inner-hash", owner, source, mesh,
            (bad, _) => bad[cooked.Offset + cooked.Length - 1] ^= 1,
            repairEnvelope: true, "MESH_SNAPSHOT_HASH");
        MalformedReject("v14-mesh-cook-sidedness-resha", owner, source, mesh,
            (bad, _) =>
            {
                BinaryPrimitives.WriteUInt32LittleEndian(bad.AsSpan(cooked.Offset + 44, 4), 2u);
                MalformedRepairDigest(bad, cooked.Offset, cooked.Length);
            }, repairEnvelope: true, "MESH_SNAPSHOT_FORMAT");
        MalformedReject("v14-mesh-cook-cyclic-vertices-resha", owner, source, mesh,
            (bad, _) =>
            {
                // A cyclic rotation preserves the actual triangle and winding.
                // Cook chooses canonical vertex order; a repaired SHA alone
                // must not make this noncanonical serialized order acceptable.
                byte[] vertices = bad.AsSpan(cooked.Offset + 56, 72).ToArray();
                vertices.AsSpan(24, 48).CopyTo(bad.AsSpan(cooked.Offset + 56, 48));
                vertices.AsSpan(0, 24).CopyTo(bad.AsSpan(cooked.Offset + 104, 24));
                MalformedRepairDigest(bad, cooked.Offset, cooked.Length);
            }, repairEnvelope: true, "MESH_SNAPSHOT_CANONICAL");
    }

    private static void MalformedReject(string name, MutableRigidSession owner, byte[] source,
        (int Offset, int Length) envelope, Action<byte[], int> mutate, bool repairEnvelope, string expected)
    {
        byte[] bad = (byte[])source.Clone();
        mutate(bad, envelope.Offset);
        if (repairEnvelope) MalformedRepairDigest(bad, envelope.Offset, envelope.Length);
        MalformedRepairDigest(bad, 0, bad.Length);
        RejectLoad(name, owner, bad, expected);
    }

    private static (int Offset, int Length) MalformedEnvelope(byte[] source, ReadOnlySpan<byte> magic)
    {
        int first = source.AsSpan().IndexOf(magic);
        if (first < 4 || source.AsSpan(first + magic.Length).IndexOf(magic) >= 0)
            throw new InvalidOperationException("Attack fixture requires exactly one actual pending envelope.");
        int length = BinaryPrimitives.ReadInt32LittleEndian(source.AsSpan(first - 4, 4));
        if (length < 44 || length > source.Length - 32 - first
            || !SHA256.HashData(source.AsSpan(first, length - 32)).AsSpan()
                .SequenceEqual(source.AsSpan(first + length - 32, 32)))
            throw new InvalidOperationException("Attack fixture pending-envelope bounds/hash are invalid.");
        return (first, length);
    }

    private static (int Offset, int Length) MalformedCookedMesh(byte[] source, (int Offset, int Length) envelope)
    {
        int filter = envelope.Offset + 40;
        if (source[filter] > 1)
            throw new InvalidOperationException("Attack fixture has a noncanonical filter presence flag.");
        int lengthOffset = filter + 1 + (source[filter] == 1 ? 13 : 0);
        int length = BinaryPrimitives.ReadInt32LittleEndian(source.AsSpan(lengthOffset, 4));
        int offset = lengthOffset + 4;
        if (length < 160 || offset + length != envelope.Offset + envelope.Length - 32
            || !source.AsSpan(offset, 8).SequenceEqual("PHYMESH1"u8)
            || !SHA256.HashData(source.AsSpan(offset, length - 32)).AsSpan()
                .SequenceEqual(source.AsSpan(offset + length - 32, 32)))
            throw new InvalidOperationException("Attack fixture requires the real bounded canonical Cook snapshot.");
        return (offset, length);
    }

    private static void MalformedRepairDigest(byte[] bytes, int offset, int length)
        => SHA256.HashData(bytes.AsSpan(offset, length - 32)).AsSpan()
            .CopyTo(bytes.AsSpan(offset + length - 32, 32));
}
