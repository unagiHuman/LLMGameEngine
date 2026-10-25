using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Engine.Gameplay.Scene;

public sealed partial class CameraRigController
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    /// <summary>Presentation-only floating-point state. Physics/Logic/input and renderer History remain separate owners.</summary>
    public byte[] Save()
    {
        Outside(); using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Utf8, true);
        writer.Write("CAMRIG01"u8); writer.Write(signature); writer.Write(initialized); writer.Write(available); writer.Write(pendingCut); writer.Write((int)mode);
        Vector(pivot); writer.Write(heading); writer.Write(yaw); writer.Write(pitch); writer.Write(distance);
        byte[] key = Utf8.GetBytes(identity); writer.Write((ushort)key.Length); writer.Write(key); writer.Write(lifetime); writer.Write(Frame is not null);
        if (Frame is { } value)
        {
            Vector(value.Eye); Vector(value.Forward); Vector(value.Up); writer.Write((int)value.Mode); writer.Write(value.HasTarget); writer.Write(value.Cut);
            writer.Write(value.DesiredDistance); writer.Write(value.ActualDistance); writer.Write(value.ZoomScale); writer.Write(value.Obstructed); writer.Write(value.StartedInside);
        }
        writer.Flush(); byte[] body = stream.ToArray(); return [.. body, .. SHA256.HashData(body)];
        void Vector(Vector3 v) { writer.Write(v.X); writer.Write(v.Y); writer.Write(v.Z); }
    }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside();
        if (bytes.Length is < 118 or > 4096) throw new GameException("CAMERA_SNAPSHOT_BOUNDS");
        if (!bytes[..8].SequenceEqual("CAMRIG01"u8)) throw new GameException("CAMERA_SNAPSHOT_VERSION");
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]), bytes[^32..])) throw new GameException("CAMERA_SNAPSHOT_HASH");
        try
        {
            using var stream = new MemoryStream(bytes[..^32].ToArray(), false); using var reader = new BinaryReader(stream, Utf8); stream.Position = 8;
            if (!reader.ReadBytes(32).AsSpan().SequenceEqual(signature)) throw new GameException("CAMERA_SNAPSHOT_SETTINGS");
            bool nextInitialized = Flag(), nextAvailable = Flag(), nextCut = Flag(); var nextMode = (CameraRigMode)reader.ReadInt32();
            var nextPivot = Vector(); float nextHeading = reader.ReadSingle(), nextYaw = reader.ReadSingle(), nextPitch = reader.ReadSingle(), nextDistance = reader.ReadSingle();
            int length = reader.ReadUInt16(); if (length > 512) throw new GameException("CAMERA_SNAPSHOT_FORMAT");
            var keyBytes = reader.ReadBytes(length); if (keyBytes.Length != length) throw new EndOfStreamException();
            string nextIdentity = Utf8.GetString(keyBytes); long nextLifetime = reader.ReadInt64(); CameraRigFrame? nextFrame = null;
            if (Flag()) nextFrame = new(Vector(), Vector(), Vector(), (CameraRigMode)reader.ReadInt32(), Flag(), Flag(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), Flag(), Flag());
            if (stream.Position != stream.Length || !Enum.IsDefined(nextMode) || !CameraRigMath.Finite(nextPivot)
                || new[] { nextHeading, nextYaw, nextPitch, nextDistance }.Any(x => !float.IsFinite(x))) throw new GameException("CAMERA_SNAPSHOT_FORMAT");
            if (nextInitialized)
            {
                new CameraTargetPose(nextPivot, nextHeading, nextIdentity, nextLifetime).Validate();
                if (nextFrame is null || nextFrame.Mode != nextMode || nextFrame.HasTarget != nextAvailable || nextPitch < settings.MinimumPitch || nextPitch > settings.MaximumPitch
                    || nextDistance < settings.MinimumDistance || nextDistance > settings.MaximumDistance || MathF.Abs(nextYaw) > MathF.PI || MathF.Abs(nextHeading) > MathF.PI) throw new GameException("CAMERA_SNAPSHOT_FORMAT");
                nextFrame.Validate();
            }
            else if (nextAvailable || nextFrame is not null || nextIdentity != "" || nextLifetime != 0 || nextPivot != Vector3.Zero || nextHeading != 0 || nextYaw != 0 || nextPitch != 0 || nextDistance != 0)
                throw new GameException("CAMERA_SNAPSHOT_FORMAT");
            initialized = nextInitialized; available = nextAvailable; pendingCut = nextCut; mode = nextMode; pivot = nextPivot;
            heading = nextHeading; yaw = nextYaw; pitch = nextPitch; distance = nextDistance; identity = nextIdentity; lifetime = nextLifetime; Volatile.Write(ref frame, nextFrame);
            Vector3 Vector() => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            bool Flag() => reader.ReadByte() switch { 0 => false, 1 => true, _ => throw new GameException("CAMERA_SNAPSHOT_FORMAT") };
        }
        catch (Exception error) when (error is EndOfStreamException or DecoderFallbackException)
        { throw new GameException("CAMERA_SNAPSHOT_FORMAT"); }
    }
}
