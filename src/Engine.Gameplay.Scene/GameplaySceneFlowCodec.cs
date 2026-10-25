using System.Security.Cryptography;
using System.Text;

namespace Engine.Gameplay.Scene;

public sealed partial class GameplaySceneFlow<T>
{
    public const int MaximumSceneBytes = 8 * 1024 * 1024;
    public const int MaximumSnapshotBytes = MaximumSceneBytes + 4 * 1024 * 1024 + 48;
    /// <summary>Wraps existing Logic bytes and the scene's explicit payload. UI/camera/audio are saved only if the scene includes them.</summary>
    public byte[] Save()
    {
        Enter(); try
        {
            byte[] metadata = world.Save(), payload = current.Save();
            if (payload is null || payload.Length > MaximumSceneBytes || metadata.Length > 4 * 1024 * 1024) throw new GameException("SCENE_FLOW_PAYLOAD_BOUNDS");
            using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write("GSCENE01"u8); writer.Write(metadata.Length); writer.Write(payload.Length); writer.Write(metadata); writer.Write(payload); writer.Flush();
            byte[] body = stream.ToArray(); return [.. body, .. SHA256.HashData(body)];
        }
        finally { busy = false; }
    }
    /// <summary>Validate both owners in isolation. Any parse, contract, factory or candidate-validation failure retains the accepted scene.</summary>
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Enter(); try
        {
            if (bytes.Length is < 48 or > MaximumSnapshotBytes) throw new GameException("SCENE_FLOW_PAYLOAD_BOUNDS");
            if (!bytes[..8].SequenceEqual("GSCENE01"u8)) throw new GameException("SCENE_FLOW_PAYLOAD_VERSION");
            if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]), bytes[^32..])) throw new GameException("SCENE_FLOW_PAYLOAD_HASH");
            using var stream = new MemoryStream(bytes[..^32].ToArray(), false); using var reader = new BinaryReader(stream);
            stream.Position = 8; int metadataLength = reader.ReadInt32(), payloadLength = reader.ReadInt32();
            if (metadataLength is < 1 or > 4 * 1024 * 1024 || payloadLength is < 0 or > MaximumSceneBytes || 16L + metadataLength + payloadLength != stream.Length)
                throw new GameException("SCENE_FLOW_PAYLOAD_FORMAT");
            var next = NewWorld();
            try { next.Restore(reader.ReadBytes(metadataLength)); }
            catch (Engine.Simulation.Authoring.LogicAuthoringException error) when (error.Code == "LOGIC_SNAPSHOT_CONTRACT")
            { throw new GameException("SCENE_FLOW_CONTRACT"); }
            var owner = next.Resolve("flow");
            if (next.Count != 1 || owner.Read(signature) != contract) throw new GameException("SCENE_FLOW_CONTRACT");
            var definition = Definition(owner.Read(scene)); long nextActivation = checked(activation + 1);
            var candidate = Candidate(definition, reader.ReadBytes(payloadLength)); Publish(candidate, next, nextActivation);
        }
        finally { busy = false; }
    }
}
