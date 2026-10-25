namespace Engine.Gameplay.Scene;

/// <summary>Bounded single-writer bag. Prepare never publishes; Commit rejects stale plans. Equipment reserves a bag slot.</summary>
public sealed partial class ItemInventory
{
    private readonly int thread = Environment.CurrentManagedThreadId;
    private bool operating;
    private long epoch;
    private ItemStack?[] slots;
    private int[] equipped = [-1, -1, -1];
    public ItemCatalog Catalog { get; }
    public GameplayEventEntity Owner { get; }
    public string Id { get; }
    public long Revision { get; private set; }
    public int Capacity => slots.Length;
    public IReadOnlyList<ItemStack?> Slots => Array.AsReadOnly(slots.ToArray());
    public IReadOnlyList<ItemEquipment> Equipment => Array.AsReadOnly(equipped.Select((s, i) => new ItemEquipment((ItemEquipmentSlot)i, s)).Where(e => e.InventorySlot >= 0).ToArray());
    public ItemStats Stats => Calculate(slots, equipped);
    public ItemInventory(string id, ItemCatalog catalog, GameplayEventEntity owner, int capacity = 16)
    { InventoryRules.Name(id); ArgumentNullException.ThrowIfNull(catalog); InventoryRules.Owner(owner); if (capacity is < 1 or > 64) throw new GameException("INVENTORY_CAPACITY"); Id = id; Catalog = catalog; Owner = owner; slots = new ItemStack?[capacity]; }

    public InventoryPlan Prepare(IEnumerable<InventoryCommand> commands, Func<GameplayEventEntity, bool> isCurrent)
    {
        Outside(); ArgumentNullException.ThrowIfNull(commands); ArgumentNullException.ThrowIfNull(isCurrent); operating = true;
        try
        {
            if (!isCurrent(Owner)) throw new GameException("INVENTORY_STALE_OWNER");
            var batch = commands.Take(33).ToArray(); if (batch.Length is < 1 or > 32) throw new GameException("INVENTORY_COMMANDS");
            var next = slots.ToArray(); var gear = equipped.ToArray(); var effects = new List<InventoryUseEffect>(); var events = new List<GameplayEvent>();
            foreach (var c in batch)
            {
                Validate(c); string item;
                switch (c.Kind)
                {
                    case InventoryCommandKind.Add:
                        var d = Catalog.Get(c.Item); int remaining = c.Count; item = d.Id;
                        for (int i = 0; i < next.Length && remaining > 0; i++) if (next[i] is { } stack && stack.Item == item) { int n = Math.Min(remaining, d.StackLimit - stack.Count); next[i] = stack with { Count = stack.Count + n }; remaining -= n; }
                        for (int i = 0; i < next.Length && remaining > 0; i++) if (next[i] is null) { int n = Math.Min(remaining, d.StackLimit); next[i] = new(item, n); remaining -= n; }
                        if (remaining != 0) throw new GameException("INVENTORY_FULL");
                        break;
                    case InventoryCommandKind.Remove:
                        item = Take(c.Slot, c.Count); break;
                    case InventoryCommandKind.Move:
                        item = Require(c.Slot).Item; if (c.Slot == c.Destination) throw new GameException("INVENTORY_MOVE");
                        var target = next[c.Destination]; if (target is not null && target.Item != item || gear.Contains(c.Destination)) throw new GameException("INVENTORY_MOVE");
                        if ((target?.Count ?? 0) + c.Count > Catalog.Get(item).StackLimit) throw new GameException("INVENTORY_FULL");
                        Take(c.Slot, c.Count); next[c.Destination] = new(item, (target?.Count ?? 0) + c.Count); break;
                    case InventoryCommandKind.Equip:
                        item = Require(c.Slot).Item; var definition = Catalog.Get(item);
                        if (definition.Equipment is not { } slot) throw new GameException("INVENTORY_NOT_EQUIPMENT");
                        if (gear[(int)slot] == c.Slot) throw new GameException("INVENTORY_ALREADY_EQUIPPED"); gear[(int)slot] = c.Slot; break;
                    case InventoryCommandKind.Unequip:
                        int index = gear[(int)c.Equipment]; if (index < 0) throw new GameException("INVENTORY_NOT_EQUIPPED"); item = Require(index).Item; gear[(int)c.Equipment] = -1; break;
                    case InventoryCommandKind.Use:
                        item = Require(c.Slot).Item; long healing = Catalog.Get(item).Healing;
                        if (healing == 0) throw new GameException("INVENTORY_NOT_USABLE");
                        var recipient = c.Target!.Value; InventoryRules.Owner(recipient); if (!isCurrent(recipient)) throw new GameException("INVENTORY_STALE_TARGET");
                        Take(c.Slot, 1); effects.Add(new(item, healing, Owner, recipient)); break;
                    default: throw new GameException("INVENTORY_COMMAND");
                }
                events.Add(new(GameplayEventCategory.Custom, "inventory." + c.Kind.ToString().ToLowerInvariant(), item, c.Kind is InventoryCommandKind.Add or InventoryCommandKind.Remove or InventoryCommandKind.Move ? c.Count : 1, Source: Owner, Target: c.Target));
            }
            return new(this, epoch, Revision, next, gear, effects, events);
            ItemStack Require(int index) => next[index] ?? throw new GameException("INVENTORY_EMPTY");
            string Take(int index, int count)
            {
                var stack = Require(index); if (gear.Contains(index)) throw new GameException("INVENTORY_EQUIPPED"); if (stack.Count < count) throw new GameException("INVENTORY_QUANTITY");
                next[index] = stack.Count == count ? null : stack with { Count = stack.Count - count }; return stack.Item;
            }
        }
        finally { operating = false; }
    }
    public void Commit(InventoryPlan plan, Func<GameplayEventEntity, bool> isCurrent)
    {
        Outside(); ArgumentNullException.ThrowIfNull(isCurrent); operating = true;
        try { ValidatePlan(plan); if (!isCurrent(Owner) || plan.Effects.Any(e => !isCurrent(e.Target))) throw new GameException("INVENTORY_STALE_OWNER"); Publish(plan); }
        finally { operating = false; }
    }
    public InventoryPlan Execute(IEnumerable<InventoryCommand> commands, Func<GameplayEventEntity, bool> isCurrent)
    { var plan = Prepare(commands, isCurrent); Commit(plan, isCurrent); return plan; }

    /// <summary>Exact all-or-nothing transfer. Both bags must be on this thread and use the same catalog. No callbacks after the first publication.</summary>
    public static void Transfer(ItemInventory source, ItemInventory destination, int slot, int count, Func<GameplayEventEntity, bool> isCurrent)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(destination); ArgumentNullException.ThrowIfNull(isCurrent); source.Outside(); destination.Outside();
        if (ReferenceEquals(source, destination) || source.Catalog.Fingerprint != destination.Catalog.Fingerprint) throw new GameException("INVENTORY_TRANSFER");
        source.Index(slot); if (count is < 1 or > 1_000_000) throw new GameException("INVENTORY_COMMAND");
        var stack = source.slots[slot] ?? throw new GameException("INVENTORY_EMPTY");
        // Keep both locked for caller predicates; neither bag can change between preparation and publication.
        InventoryPlan remove; destination.operating = true;
        try { remove = source.Prepare([InventoryCommand.Remove(slot, count)], isCurrent); }
        finally { destination.operating = false; }
        source.operating = true;
        try
        {
            var add = destination.Prepare([InventoryCommand.Add(stack.Item, count)], isCurrent);
            destination.operating = true;
            try
            {
                source.ValidatePlan(remove); destination.ValidatePlan(add);
                if (!isCurrent(source.Owner) || !isCurrent(destination.Owner)) throw new GameException("INVENTORY_STALE_OWNER");
                if (source.Revision == long.MaxValue || destination.Revision == long.MaxValue) throw new GameException("INVENTORY_REVISION");
                source.Publish(remove); destination.Publish(add);
            }
            finally { destination.operating = false; }
        }
        finally { source.operating = false; }
    }
    internal void ValidatePlan(InventoryPlan plan)
    { if (plan is null || !ReferenceEquals(plan.Inventory, this) || plan.BaseRevision != Revision || plan.Epoch != epoch) throw new GameException("INVENTORY_STALE_PLAN"); }
    private void Publish(InventoryPlan plan)
    { if (Revision == long.MaxValue) throw new GameException("INVENTORY_REVISION"); slots = plan.Candidate; equipped = plan.Equipped; Revision++; }
    internal ItemStats Calculate(ItemStack?[] items, int[] gear)
    { long attack = 0, armor = 0; foreach (int i in gear) if (i >= 0) { var d = Catalog.Get(items[i]!.Item); attack += d.AttackBonus; armor += d.ArmorBonus; } return new(attack, armor); }
    private void Outside()
    { if (thread != Environment.CurrentManagedThreadId) throw new GameException("INVENTORY_THREAD"); if (operating) throw new GameException("INVENTORY_REENTRANCY"); }
    private void Index(int i) { if (i < 0 || i >= slots.Length) throw new GameException("INVENTORY_SLOT"); }
    private void Validate(InventoryCommand c)
    {
        if (c is null || !Enum.IsDefined(c.Kind) || !Enum.IsDefined(c.Equipment)) throw new GameException("INVENTORY_COMMAND");
        bool quantity = c.Kind is InventoryCommandKind.Add or InventoryCommandKind.Remove or InventoryCommandKind.Move;
        bool index = c.Kind is InventoryCommandKind.Remove or InventoryCommandKind.Move or InventoryCommandKind.Equip or InventoryCommandKind.Use;
        if (quantity ? c.Count is < 1 or > 1_000_000 : c.Count != 0) throw new GameException("INVENTORY_COMMAND");
        if (index) Index(c.Slot); else if (c.Slot != -1) throw new GameException("INVENTORY_COMMAND");
        if (c.Kind == InventoryCommandKind.Move) Index(c.Destination); else if (c.Destination != -1) throw new GameException("INVENTORY_COMMAND");
        if (c.Kind == InventoryCommandKind.Add) InventoryRules.Name(c.Item); else if (c.Item != "") throw new GameException("INVENTORY_COMMAND");
        if (c.Kind == InventoryCommandKind.Use) { if (c.Target is null) throw new GameException("INVENTORY_COMMAND"); } else if (c.Target is not null) throw new GameException("INVENTORY_COMMAND");
        if (c.Kind != InventoryCommandKind.Unequip && c.Equipment != ItemEquipmentSlot.Weapon) throw new GameException("INVENTORY_COMMAND");
    }
}
