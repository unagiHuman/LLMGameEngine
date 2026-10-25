using System.Security.Cryptography;
using System.Text;

namespace Engine.Gameplay.Scene;

public sealed partial class ItemInventory
{
    public const int MaximumSnapshotBytes = 16384;
    private string Signature => SpawnCodec.Hash(w => { w.Write(Id); w.Write(Catalog.Fingerprint); w.Write(Owner.Id.ToString()); w.Write(Owner.Lifetime!.Value.Index); w.Write(Owner.Lifetime.Value.Generation); w.Write(Capacity); });
    public byte[] Save()
    {
        Outside(); using var s = new MemoryStream(); using var w = new BinaryWriter(s, Encoding.UTF8, true);
        w.Write("INVENT01"u8); w.Write(Convert.FromHexString(Signature)); w.Write(Revision);
        foreach (var stack in slots) { w.Write(stack?.Item ?? ""); w.Write(stack?.Count ?? 0); } foreach (int i in equipped) w.Write(i);
        w.Flush(); var payload = s.ToArray(); return payload.Concat(SHA256.HashData(payload)).ToArray();
    }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside();
        if (bytes.Length < 84 || bytes.Length > MaximumSnapshotBytes || !bytes[..8].SequenceEqual("INVENT01"u8) || !bytes.Slice(8, 32).SequenceEqual(Convert.FromHexString(Signature))
            || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]), bytes[^32..])) throw new GameException("INVENTORY_SNAPSHOT");
        try
        {
            using var r = new BinaryReader(new MemoryStream(bytes[40..^32].ToArray(), false), Encoding.UTF8);
            long revision = r.ReadInt64(); if (revision < 0) throw new GameException("INVENTORY_SNAPSHOT_STATE"); var items = new ItemStack?[Capacity]; var gear = new int[3];
            for (int i = 0; i < items.Length; i++)
            {
                string item = r.ReadString(); int count = r.ReadInt32();
                if (item == "") { if (count != 0) throw new GameException("INVENTORY_SNAPSHOT_STATE"); }
                else { if (item.Length > 64 || count < 1 || count > Catalog.Get(item).StackLimit) throw new GameException("INVENTORY_SNAPSHOT_STATE"); items[i] = new(item, count); }
            }
            var seen = new HashSet<int>();
            for (int i = 0; i < 3; i++) { int slot = r.ReadInt32(); if (slot < -1 || slot >= Capacity || slot >= 0 && (!seen.Add(slot) || items[slot] is not { } stack || Catalog.Get(stack.Item).Equipment != (ItemEquipmentSlot)i)) throw new GameException("INVENTORY_SNAPSHOT_STATE"); gear[i] = slot; }
            if (r.BaseStream.Position != r.BaseStream.Length || revision == 0 && (items.Any(s => s is not null) || gear.Any(i => i != -1))) throw new GameException("INVENTORY_SNAPSHOT_STATE");
            long nextEpoch = checked(epoch + 1); slots = items; equipped = gear; Revision = revision; epoch = nextEpoch;
        }
        catch (IOException) { throw new GameException("INVENTORY_SNAPSHOT_STATE"); }
    }
}
