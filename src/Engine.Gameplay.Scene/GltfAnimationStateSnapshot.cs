using System.Security.Cryptography;

namespace Engine.Gameplay.Scene;

public sealed partial class GltfAnimationStateMachine
{
    public byte[] Save()
    {
        Outside(); using var stream = new MemoryStream(); using var w = new BinaryWriter(stream);
        w.Write("SKELS001"u8); w.Write(Convert.FromHexString(asset.ContentSha256)); w.Write(Definition.Signature);
        w.Write(current); w.Write(previous); w.Write(values.Length); foreach (double value in values) w.Write(value);
        byte[] state = mixer.Save(); w.Write(state.Length); w.Write(state); w.Flush(); byte[] payload = stream.ToArray(); return [..payload, ..SHA256.HashData(payload)];
    }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside(); if (bytes.Length < 449 || bytes.Length > 1197) throw new GameException("ANIMATION_STATE_SNAPSHOT_BOUNDS");
        if (!bytes[..8].SequenceEqual("SKELS001"u8)) throw new GameException("ANIMATION_STATE_SNAPSHOT_VERSION");
        var payload = bytes[..^32]; if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(payload), bytes[^32..])) throw new GameException("ANIMATION_STATE_SNAPSHOT_HASH");
        if (!bytes.Slice(8, 32).SequenceEqual(Convert.FromHexString(asset.ContentSha256))) throw new GameException("ANIMATION_STATE_SNAPSHOT_ASSET");
        if (!bytes.Slice(40, 32).SequenceEqual(Definition.Signature)) throw new GameException("ANIMATION_STATE_SNAPSHOT_DEFINITION");
        using var r = new BinaryReader(new MemoryStream(payload[72..].ToArray(), false)); int nextCurrent = r.ReadInt32(), nextPrevious = r.ReadInt32(), count = r.ReadInt32();
        if (nextCurrent < 0 || nextCurrent >= Definition.States.Count || nextPrevious < -1 || nextPrevious >= Definition.States.Count || count != values.Length
            || payload.Length < 88 + count * 8) throw new GameException("ANIMATION_STATE_SNAPSHOT_FORMAT");
        var nextValues = new double[count]; for (int i = 0; i < count; i++) { nextValues[i] = r.ReadDouble(); AnimationStateMachineDefinition.ValidateValue(Definition.Parameters[i].Kind, nextValues[i]); }
        int length = r.ReadInt32(); if (length is not (329 or 529 or 347 or 565) || payload.Length != 88 + count * 8 + length) throw new GameException("ANIMATION_STATE_SNAPSHOT_FORMAT");
        var candidate = NewMixer(); candidate.Restore(r.ReadBytes(length));
        var active = Definition.States[nextCurrent]; var primaryState = Definition.States[nextPrevious < 0 ? nextCurrent : nextPrevious];
        var activeFrame = candidate.Frame.Incoming ?? candidate.Frame.Primary;
        if ((candidate.Frame.Incoming is null) != (nextPrevious < 0) || candidate.Frame.ClipIndex != primaryState.ClipIndex
            || candidate.Frame.IncomingClipIndex is int incomingIndex && incomingIndex != active.ClipIndex
            || !GltfAnimationMixer.SameClock(candidate.PrimaryPlayback, primaryState.Playback!) || candidate.Frame.Primary.Speed != primaryState.Playback!.Speed
            || !GltfAnimationMixer.SameClock(candidate.IncomingPlayback ?? candidate.PrimaryPlayback, active.Playback!) || activeFrame.Speed != active.Playback!.Speed)
            throw new GameException("ANIMATION_STATE_SNAPSHOT_FORMAT");
        mixer = candidate; current = nextCurrent; previous = nextPrevious; values = nextValues; Publish(null, []);
    }
}
