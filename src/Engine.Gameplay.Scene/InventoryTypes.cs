using System.Collections.ObjectModel;
using Engine.Contracts;

namespace Engine.Gameplay.Scene;

public enum ItemEquipmentSlot { Weapon, Armor, Accessory }
public enum InventoryCommandKind { Add, Remove, Move, Equip, Unequip, Use }
public sealed record ItemDefinition(string Id, int StackLimit = 1, long Healing = 0,
    ItemEquipmentSlot? Equipment = null, long AttackBonus = 0, long ArmorBonus = 0);
public sealed record ItemStack(string Item, int Count);
public sealed record ItemEquipment(ItemEquipmentSlot Slot, int InventorySlot);
public sealed record ItemStats(long AttackBonus, long ArmorBonus);
public sealed record InventoryUseEffect(string Item, long Healing, GameplayEventEntity Source, GameplayEventEntity Target);

/// <summary>Use the factories: irrelevant fields on a command are rejected rather than ignored.</summary>
public sealed record InventoryCommand(InventoryCommandKind Kind, string Item = "", int Slot = -1, int Destination = -1,
    int Count = 0, ItemEquipmentSlot Equipment = ItemEquipmentSlot.Weapon, GameplayEventEntity? Target = null)
{
    public static InventoryCommand Add(string item, int count) => new(InventoryCommandKind.Add, Item: item, Count: count);
    public static InventoryCommand Remove(int slot, int count) => new(InventoryCommandKind.Remove, Slot: slot, Count: count);
    public static InventoryCommand Move(int slot, int destination, int count) => new(InventoryCommandKind.Move, Slot: slot, Destination: destination, Count: count);
    public static InventoryCommand Equip(int slot) => new(InventoryCommandKind.Equip, Slot: slot);
    public static InventoryCommand Unequip(ItemEquipmentSlot slot) => new(InventoryCommandKind.Unequip, Equipment: slot);
    public static InventoryCommand Use(int slot, GameplayEventEntity target) => new(InventoryCommandKind.Use, Slot: slot, Target: target);
}

public sealed class ItemCatalog
{
    public ReadOnlyCollection<ItemDefinition> Definitions { get; }
    public string Fingerprint { get; }
    private readonly Dictionary<string, ItemDefinition> items;
    public ItemCatalog(IEnumerable<ItemDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions); var owned = definitions.Take(257).ToArray();
        if (owned.Length is < 1 or > 256) throw new GameException("ITEM_DEFINITIONS");
        items = new(StringComparer.Ordinal);
        foreach (var d in owned)
        {
            if (d is null) throw new GameException("ITEM_DEFINITION"); InventoryRules.Name(d.Id);
            if (d.StackLimit is < 1 or > 9999 || d.Healing is < 0 or > 1_000_000 || d.AttackBonus is < 0 or > 10000 || d.ArmorBonus is < 0 or > 10000
                || d.Equipment is { } e && (!Enum.IsDefined(e) || d.StackLimit != 1 || d.Healing != 0)
                || d.Equipment is null && (d.AttackBonus != 0 || d.ArmorBonus != 0) || !items.TryAdd(d.Id, d)) throw new GameException("ITEM_DEFINITION");
        }
        Definitions = Array.AsReadOnly(owned.OrderBy(d => d.Id, StringComparer.Ordinal).ToArray());
        Fingerprint = SpawnCodec.Hash(w => { foreach (var d in Definitions) { w.Write(d.Id); w.Write(d.StackLimit); w.Write(d.Healing); w.Write(d.Equipment is null ? -1 : (int)d.Equipment); w.Write(d.AttackBonus); w.Write(d.ArmorBonus); } });
    }
    public ItemDefinition Get(string id) => id is not null && items.TryGetValue(id, out var d) ? d : throw new GameException("ITEM_UNKNOWN");
}

/// <summary>Owned candidate tied to one inventory instance and revision; effects are prepared before Commit.</summary>
public sealed class InventoryPlan
{
    internal ItemInventory Inventory { get; }
    internal long Epoch { get; }
    internal ItemStack?[] Candidate { get; }
    internal int[] Equipped { get; }
    public long BaseRevision { get; }
    public GameplayEventEntity Owner => Inventory.Owner;
    public ReadOnlyCollection<ItemStack?> Slots { get; }
    public ReadOnlyCollection<InventoryUseEffect> Effects { get; }
    public ReadOnlyCollection<GameplayEvent> Events { get; }
    public ItemStats Stats { get; }
    internal InventoryPlan(ItemInventory inventory, long epoch, long revision, ItemStack?[] slots, int[] equipped,
        IEnumerable<InventoryUseEffect> effects, IEnumerable<GameplayEvent> events)
    {
        Inventory = inventory; Epoch = epoch; BaseRevision = revision; Candidate = slots; Equipped = equipped;
        Slots = Array.AsReadOnly(slots.ToArray()); Effects = Array.AsReadOnly(effects.ToArray()); Events = Array.AsReadOnly(events.ToArray()); Stats = inventory.Calculate(slots, equipped);
    }
    public GameplayEventBatch ToEvents(long tick, string scope) => new(tick, scope, Events.Select(e => e with { SourceTick = tick }));
}

internal static class InventoryRules
{
    internal static void Name(string s)
    { if (string.IsNullOrEmpty(s) || s.Length > 64 || s.Any(c => !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-' or '_'))) throw new GameException("ITEM_ID"); }
    internal static void Owner(GameplayEventEntity owner)
    { owner.Validate(); if (owner.Lifetime is null) throw new GameException("INVENTORY_OWNER"); }
}
