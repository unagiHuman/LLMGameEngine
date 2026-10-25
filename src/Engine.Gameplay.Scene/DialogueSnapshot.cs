using System.Security.Cryptography;
using System.Text;

namespace Engine.Gameplay.Scene;

public sealed partial class DialogueSession
{
    public const int MaximumSnapshotBytes = 16384;
    private string Signature => SpawnCodec.Hash(w => { w.Write(scope); w.Write(Script.Fingerprint); WriteOwner(Speaker); WriteOwner(Listener); w.Write(settings.CharactersPerSecond); w.Write(settings.BranchBudget); void WriteOwner(GameplayEventEntity e) { w.Write(e.Id.ToString()); w.Write(e.Lifetime!.Value.Index); w.Write(e.Lifetime.Value.Generation); } });
    public byte[] Save()
    {
        Outside(); using var s = new MemoryStream(); using var w = new BinaryWriter(s, Encoding.UTF8, true); w.Write("DIALOG01"u8); w.Write(Convert.FromHexString(Signature)); w.Write(Revision); w.Write((byte)Status); w.Write(node); w.Write(revealed); w.Write(remainder); w.Write(Paused);
        foreach (var v in Script.Variables.Where(v => !v.External)) w.Write(variables[v.Id].Raw);
        w.Write(emitted.Count); foreach (string key in emitted.Order(StringComparer.Ordinal)) w.Write(key); w.Flush(); byte[] payload = s.ToArray(); if (payload.Length + 32 > MaximumSnapshotBytes) throw new GameException("DIALOGUE_SNAPSHOT_CAPACITY"); return [.. payload, .. SHA256.HashData(payload)];
    }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside(); if (bytes.Length < 102 || bytes.Length > MaximumSnapshotBytes || !bytes[..8].SequenceEqual("DIALOG01"u8) || !bytes.Slice(8, 32).SequenceEqual(Convert.FromHexString(Signature)) || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]), bytes[^32..])) throw new GameException("DIALOGUE_SNAPSHOT");
        try
        {
            using var r = new BinaryReader(new MemoryStream(bytes[40..^32].ToArray(), false), new UTF8Encoding(false, true)); long revision = r.ReadInt64(); var phase = (DialogueStatus)r.ReadByte(); int at = r.ReadInt32(), visible = r.ReadInt32(); long clock = r.ReadInt64(); byte pause = r.ReadByte();
            if (revision < 0 || !Enum.IsDefined(phase) || at < -1 || at >= Script.Nodes.Count || visible < 0 || clock < 0 || clock >= Engine.Core.Numerics.Prototypes.Fix64.Scale || pause > 1) throw new GameException("DIALOGUE_SNAPSHOT_STATE");
            if (phase is DialogueStatus.Idle or DialogueStatus.Cancelled ? at != -1 || visible != 0 || clock != 0 || pause != 0 : at < 0) throw new GameException("DIALOGUE_SNAPSHOT_STATE");
            if (at >= 0)
            {
                var current = Script.Nodes[at]; int count = current.TextElements.Length;
                if (current.Kind == DialogueNodeKind.Branch || visible > count || visible == count && clock != 0 || settings.CharactersPerSecond == 0 && visible != count
                    || phase == DialogueStatus.Completed && (current.Kind != DialogueNodeKind.End || visible != count || pause != 0) || phase == DialogueStatus.Active && current.Kind == DialogueNodeKind.End) throw new GameException("DIALOGUE_SNAPSHOT_STATE");
            }
            var values = new Dictionary<string, DialogueValue>(StringComparer.Ordinal);
            foreach (var d in Script.Variables.Where(v => !v.External)) { long raw = r.ReadInt64(); if (d.Initial.Kind == DialogueValueKind.Boolean && raw is not 0 and not 1) throw new GameException("DIALOGUE_SNAPSHOT_STATE"); var value = d.Initial.Kind == DialogueValueKind.Boolean ? DialogueValue.Bool(raw != 0) : DialogueValue.Int(raw); d.Check(value); values.Add(d.Id, value); }
            int n = r.ReadInt32(); if (n < 0 || n > Script.OnceSignals.Count) throw new GameException("DIALOGUE_SNAPSHOT_STATE"); var once = new HashSet<string>(StringComparer.Ordinal); string last = "";
            for (int i = 0; i < n; i++) { string key = r.ReadString(); if (!Script.OnceSignals.Contains(key) || string.CompareOrdinal(last, key) >= 0 || !once.Add(key)) throw new GameException("DIALOGUE_SNAPSHOT_STATE"); last = key; }
            if (r.BaseStream.Position != r.BaseStream.Length || revision == 0 && (phase != DialogueStatus.Idle || once.Count != 0 || values.Any(p => p.Value != Script.VariableMap[p.Key].Initial))) throw new GameException("DIALOGUE_SNAPSHOT_STATE");
            long nextEpoch = checked(epoch + 1); variables = values; emitted = once; Status = phase; Revision = revision; node = at; revealed = visible; remainder = clock; Paused = pause != 0; epoch = nextEpoch;
        }
        catch (IOException) { throw new GameException("DIALOGUE_SNAPSHOT_STATE"); }
        catch (DecoderFallbackException) { throw new GameException("DIALOGUE_SNAPSHOT_STATE"); }
    }
}
