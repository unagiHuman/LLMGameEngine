namespace Engine.Reload;

/// <summary>Primitive, bounded Host-owned buffers. No Type, plugin instance, delegate or native handle persists here.</summary>
public sealed class ReloadHost
{
    private ReloadState state;
    private readonly List<DataTransaction> pending = [];
    private readonly List<TransactionResult> journal = [];
    private readonly int ownerManagedThreadId = Environment.CurrentManagedThreadId;
    private bool insideTick;
    public ReloadHost(string inputSha256, string codeHash)
    {
        if (!ReloadFormat.ValidHash(inputSha256) || !ReloadFormat.ValidHash(codeHash)) throw new ReloadException("HOST_HASH");
        var descriptor = DefaultDescriptor();
        state = new(1, ReloadFormat.ContractId, descriptor, descriptor.Fields.Select(f => new ReloadValue(f.FieldId, f.DefaultRaw)).ToArray(),
            0, 0, 0, 0, 0, codeHash, inputSha256, "branch-000000", [new("branch-000000", null, 0, codeHash, "initial")]);
    }
    public static ReloadDescriptor DefaultDescriptor() => new(1, ReloadFormat.NumericContract,
        "22222222-2222-4222-8222-222222222222", "11111111-1111-4111-8111-111111111111",
        [new(1, "position", "int64-q32.32", "0"), new(2, "step", "int64-q32.32", "0"), new(3, "legacy", "int64-q32.32", "7")]);
    public int OwnerManagedThreadId => ownerManagedThreadId;
    public ReloadState Capture() { EnsureOwner(); return Copy(state); }
    public string CanonicalState { get { EnsureOwner(); return ReloadFormat.Canonical(state); } }
    public string StateSha256 => ReloadFormat.Hash(CanonicalState);
    public int PendingCount { get { EnsureOwner(); return pending.Count; } }
    public TransactionResult[] Journal { get { EnsureOwner(); return journal.Select(Copy).ToArray(); } }
    public long Value(int fieldId) { EnsureOwner(); return ReloadFormat.Raw(state.Values.Single(v => v.FieldId == fieldId).Raw); }
    public void Queue(DataTransaction transaction)
    {
        Outside();
        if (transaction is null || !ReloadFormat.Uuid(transaction.TxId) || transaction.ExpectedRevision < 0 || string.IsNullOrWhiteSpace(transaction.Reason) ||
            transaction.Reason.Length > 256 || transaction.Reason.Any(char.IsControl) || transaction.Changes is null || transaction.Changes.Length is < 1 or > 16 ||
            transaction.Changes.Any(c => c is null) || pending.Count >= 64 || pending.Any(t => t.TxId == transaction.TxId) || journal.Any(t => t.TxId == transaction.TxId))
            throw new ReloadException("DATA_TRANSACTION");
        _ = ReloadFormat.Utf8.GetByteCount(transaction.Reason);
        pending.Add(Copy(transaction));
    }
    public DataTransaction Undo(string txId, long expectedRevision, string newTxId, string reason)
    {
        Outside();
        var original = journal.LastOrDefault(t => t.TxId == txId && t.Applied) ?? throw new ReloadException("UNDO_UNKNOWN");
        if (state.Revision != expectedRevision || original.AfterRevision != expectedRevision) throw new ReloadException("UNDO_STALE");
        var inverse = new DataTransaction(newTxId, expectedRevision, reason, original.Changes.Select(c => new DataChange(c.FieldId, c.OldRaw)).ToArray(), txId);
        Queue(inverse); return inverse;
    }
    public TickResult Tick(long inputRaw, Func<long, long, long> gameplay)
    {
        Outside(); ArgumentNullException.ThrowIfNull(gameplay); insideTick = true;
        var transactions = new List<TransactionResult>();
        try
        {
            var candidate = Copy(state);
            foreach (var transaction in pending)
            {
                if (transaction.ExpectedRevision != candidate.Revision) throw new ReloadException("DATA_STALE");
                var ids = new HashSet<int>(); var values = candidate.Values.ToDictionary(v => v.FieldId, v => v.Raw);
                var changes = new List<AppliedChange>();
                foreach (var change in transaction.Changes)
                {
                    if (!ids.Add(change.FieldId)) throw new ReloadException("DATA_DUPLICATE_FIELD");
                    if (!values.TryGetValue(change.FieldId, out string? old)) throw new ReloadException("DATA_UNKNOWN_FIELD");
                    _ = ReloadFormat.Raw(change.NewRaw); changes.Add(new(change.FieldId, old, change.NewRaw)); values[change.FieldId] = change.NewRaw;
                }
                long revision = checked(candidate.Revision + 1);
                transactions.Add(new(transaction.TxId, true, null, transaction.Reason, checked(state.Tick + 1), candidate.Revision, revision, changes.ToArray(), transaction.UndoOf, transaction.Changes.ToArray()));
                candidate = candidate with { Values = values.OrderBy(p => p.Key).Select(p => new ReloadValue(p.Key, p.Value)).ToArray(), Revision = revision };
            }
            long oldRaw = ReloadFormat.Raw(candidate.Values.Single(v => v.FieldId == 1).Raw);
            long stepRaw = ReloadFormat.Raw(candidate.Values.Single(v => v.FieldId == 2).Raw);
            long delta = ReloadFormat.Multiply(stepRaw, inputRaw);
            long nextRaw = gameplay(oldRaw, delta);
            candidate = candidate with { Tick = checked(candidate.Tick + 1), InputCursor = checked(candidate.InputCursor + 1),
                Values = candidate.Values.Select(v => v.FieldId == 1 ? v with { Raw = ReloadFormat.Raw(nextRaw) } : v).ToArray() };
            Validate(candidate); state = candidate; journal.AddRange(transactions); pending.Clear();
            return new(true, null, transactions.ToArray(), CanonicalState, StateSha256, state.Tick);
        }
        catch (Exception error) when (error is ReloadException or OverflowException)
        {
            string code = error is ReloadException known ? known.Code : "GAMEPLAY_OVERFLOW";
            var rejected = pending.Select(t => new TransactionResult(t.TxId, false, code, t.Reason, state.Tick + 1, state.Revision, state.Revision,
                t.Changes.Where(c => state.Values.Any(v => v.FieldId == c.FieldId)).Select(c => new AppliedChange(c.FieldId, state.Values.Single(v => v.FieldId == c.FieldId).Raw, c.NewRaw)).ToArray(), t.UndoOf, t.Changes.ToArray())).ToArray();
            journal.AddRange(rejected); pending.Clear();
            return new(false, code, rejected, CanonicalState, StateSha256, state.Tick);
        }
        finally { insideTick = false; }
    }
    public void CommitCode(string codeHash, string reason)
    {
        Outside();
        if (!ReloadFormat.ValidHash(codeHash) || string.IsNullOrWhiteSpace(reason) || reason.Length > 256) throw new ReloadException("CODE_IDENTITY");
        var candidate = WithCode(state, codeHash, reason); Validate(candidate); state = candidate;
    }
    public MigrationResult Migrate(ReloadDescriptor descriptor, bool reset = false) => MigrateInternal(descriptor, reset, null, null);
    /// <summary>Coordinator validates an already-compiled candidate module before calling this atomic State/schema/code publication.</summary>
    public MigrationResult MigrateAndCommitCode(ReloadDescriptor descriptor, string codeHash, string reason, bool reset = false) => MigrateInternal(descriptor, reset, codeHash, reason);
    private MigrationResult MigrateInternal(ReloadDescriptor descriptor, bool reset, string? codeHash, string? reason)
    {
        Outside(); int oldVersion = state.Descriptor.SchemaVersion;
        try
        {
            // Migration changes revision/layout. A queued edit must be applied or explicitly canceled first;
            // silently rebasing it could lose a removed field or change the caller's expected revision.
            if (pending.Count != 0) throw new ReloadException("MIGRATION_PENDING_TRANSACTION");
            if (descriptor is null || descriptor.SchemaVersion != oldVersion + 1) throw new ReloadException("MIGRATION_SCHEMA");
            ValidateDescriptor(descriptor);
            if (descriptor.EntityId != state.Descriptor.EntityId || descriptor.ComponentId != state.Descriptor.ComponentId) throw new ReloadException("MIGRATION_IDENTITY");
            var prior = state.Values.ToDictionary(v => v.FieldId);
            foreach (var field in descriptor.Fields)
            {
                var old = state.Descriptor.Fields.FirstOrDefault(f => f.FieldId == field.FieldId);
                if (old is not null && old.ValueType != field.ValueType && !reset) throw new ReloadException("MIGRATION_TYPE");
            }
            var values = descriptor.Fields.OrderBy(f => f.FieldId).Select(f => !reset && prior.TryGetValue(f.FieldId, out var old) ? old : new ReloadValue(f.FieldId, f.DefaultRaw)).ToArray();
            var removed = state.Values.Where(v => reset || !descriptor.Fields.Any(f => f.FieldId == v.FieldId)).ToArray();
            var candidate = state with { Descriptor = Copy(descriptor), Values = values, Revision = checked(state.Revision + 1) };
            if (codeHash is not null)
            {
                if (!ReloadFormat.ValidHash(codeHash) || string.IsNullOrWhiteSpace(reason) || reason.Length > 256) throw new ReloadException("CODE_IDENTITY");
                candidate = WithCode(candidate, codeHash, reason);
            }
            Validate(candidate); state = candidate;
            return new(true, null, oldVersion, descriptor.SchemaVersion, removed, reset, CanonicalState, StateSha256);
        }
        catch (Exception error) when (error is ReloadException or OverflowException)
        { return new(false, error is ReloadException e ? e.Code : "MIGRATION_OVERFLOW", oldVersion, descriptor?.SchemaVersion ?? 0, [], reset, CanonicalState, StateSha256); }
    }
    public ReloadSnapshot Snapshot()
    {
        EnsureOwner();
        var snapshot = new ReloadSnapshot(1, ReloadFormat.ContractId, Capture(), pending.Select(Copy).ToArray(), Journal, StateSha256, "");
        return snapshot with { ContentSha256 = ReloadFormat.SnapshotHash(snapshot) };
    }
    public void Restore(ReloadSnapshot snapshot, bool allowCodeChange = false, string? newCodeHash = null)
    {
        Outside();
        ValidateSnapshot(snapshot, state.InputSha256);
        if (snapshot.State.Descriptor.EntityId != state.Descriptor.EntityId || snapshot.State.Descriptor.ComponentId != state.Descriptor.ComponentId) throw new ReloadException("SNAPSHOT_IDENTITY");
        if (!allowCodeChange && snapshot.State.CodeHash != state.CodeHash) throw new ReloadException("SNAPSHOT_CODE");
        if (allowCodeChange && !ReloadFormat.ValidHash(newCodeHash)) throw new ReloadException("SNAPSHOT_NEW_CODE");
        var candidate = Copy(snapshot.State);
        if (allowCodeChange) candidate = WithCode(candidate, newCodeHash!, "actual-runner-rebuild-restart-restore");
        Validate(candidate);
        var nextPending = snapshot.Pending.Select(Copy).ToArray(); var nextJournal = snapshot.Journal.Select(Copy).ToArray();
        state = candidate; pending.Clear(); pending.AddRange(nextPending); journal.Clear(); journal.AddRange(nextJournal);
    }
    public static void ValidateSnapshot(ReloadSnapshot snapshot, string inputSha256)
    {
        if (snapshot is null || snapshot.SchemaVersion != 1 || snapshot.ContractId != ReloadFormat.ContractId || snapshot.State is null || snapshot.Pending is null || snapshot.Journal is null ||
            snapshot.Pending.Length > 64 || snapshot.Journal.Length > 10000 || snapshot.State.InputSha256 != inputSha256) throw new ReloadException("SNAPSHOT_BINDING");
        Validate(snapshot.State);
        if (snapshot.StateSha256 != ReloadFormat.Hash(ReloadFormat.Canonical(snapshot.State)) || snapshot.ContentSha256 != ReloadFormat.SnapshotHash(snapshot)) throw new ReloadException("SNAPSHOT_HASH");
        var txIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var transaction in snapshot.Pending)
        {
            if (transaction is null || !ReloadFormat.Uuid(transaction.TxId) || !txIds.Add(transaction.TxId) || transaction.ExpectedRevision < 0 || string.IsNullOrWhiteSpace(transaction.Reason) ||
                transaction.Reason.Length > 256 || transaction.Changes is null || transaction.Changes.Length is < 1 or > 16) throw new ReloadException("SNAPSHOT_TRANSACTION");
            var fields = new HashSet<int>();
            foreach (var change in transaction.Changes)
                if (change is null || !fields.Add(change.FieldId) || !snapshot.State.Descriptor.Fields.Any(f => f.FieldId == change.FieldId)) throw new ReloadException("SNAPSHOT_TRANSACTION");
                else _ = ReloadFormat.Raw(change.NewRaw);
        }
        foreach (var entry in snapshot.Journal)
        {
            if (entry is null || !ReloadFormat.Uuid(entry.TxId) || !txIds.Add(entry.TxId) || entry.Changes is null || entry.Changes.Length > 16 || entry.BeforeRevision < 0 || entry.AfterRevision < entry.BeforeRevision || entry.AppliedTick < 0 ||
                string.IsNullOrWhiteSpace(entry.Reason) || entry.Reason.Length > 256 || entry.Reason.Any(char.IsControl) || entry.RequestedChanges is null || entry.RequestedChanges.Length is < 1 or > 16 || entry.RequestedChanges.Any(c => c is null))
                throw new ReloadException("SNAPSHOT_JOURNAL");
            foreach (var change in entry.Changes)
            {
                if (change is null || change.FieldId <= 0) throw new ReloadException("SNAPSHOT_JOURNAL");
                _ = ReloadFormat.Raw(change.OldRaw);
                // Rejected transactions deliberately preserve invalid attempted raw values as evidence.
                if (entry.Applied) _ = ReloadFormat.Raw(change.NewRaw);
            }
        }
    }
    private void EnsureOwner() { if (Environment.CurrentManagedThreadId != ownerManagedThreadId) throw new ReloadException("RELOAD_WRONG_EXECUTION_THREAD"); }
    private void Outside() { EnsureOwner(); if (insideTick) throw new ReloadException("RELOAD_NOT_QUIESCENT"); }
    private static void Validate(ReloadState candidate)
    {
        if (candidate.SchemaVersion != 1 || candidate.ContractId != ReloadFormat.ContractId || candidate.Tick < 0 || candidate.InputCursor != candidate.Tick || candidate.Revision < 0 ||
            candidate.CodeEpoch < 0 || candidate.SimEpoch != candidate.CodeEpoch || !ReloadFormat.ValidHash(candidate.CodeHash) || !ReloadFormat.ValidHash(candidate.InputSha256) ||
            candidate.Values is null || candidate.Branches is null || candidate.Branches.Length != candidate.CodeEpoch + 1 || candidate.Branches.Length > 10000)
            throw new ReloadException("HOST_SCHEMA");
        ValidateDescriptor(candidate.Descriptor);
        if (candidate.Values.Any(v => v is null) || !candidate.Values.Select(v => v.FieldId).SequenceEqual(candidate.Descriptor.Fields.OrderBy(f => f.FieldId).Select(f => f.FieldId))) throw new ReloadException("HOST_FIELDS");
        foreach (var value in candidate.Values) _ = ReloadFormat.Raw(value.Raw);
        string? parent = null; long previousTick = -1;
        for (int index = 0; index < candidate.Branches.Length; index++)
        {
            var branch = candidate.Branches[index];
            if (branch is null || branch.Id != "branch-" + index.ToString("D6", System.Globalization.CultureInfo.InvariantCulture) || branch.ParentId != parent ||
                branch.ChangeTick < previousTick || branch.ChangeTick > candidate.Tick || !ReloadFormat.ValidHash(branch.CodeHash) || string.IsNullOrWhiteSpace(branch.Reason)) throw new ReloadException("HOST_BRANCH");
            parent = branch.Id; previousTick = branch.ChangeTick;
        }
        if (candidate.BranchId != parent || candidate.Branches[^1].CodeHash != candidate.CodeHash) throw new ReloadException("HOST_BRANCH");
    }
    private static void ValidateDescriptor(ReloadDescriptor descriptor)
    {
        if (descriptor is null || descriptor.SchemaVersion is < 1 or > 1000 || descriptor.NumericContract != ReloadFormat.NumericContract ||
            !ReloadFormat.Uuid(descriptor.EntityId) || !ReloadFormat.Uuid(descriptor.ComponentId) || descriptor.Fields is null || descriptor.Fields.Length is < 2 or > 16 || descriptor.Fields.Any(f => f is null) ||
            !descriptor.Fields.Any(f => f.FieldId == 1) || !descriptor.Fields.Any(f => f.FieldId == 2)) throw new ReloadException("DESCRIPTOR_SCHEMA");
        var ids = new HashSet<int>(); var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in descriptor.Fields)
        {
            if (field is null || field.FieldId <= 0 || !ids.Add(field.FieldId) || string.IsNullOrEmpty(field.Name) || field.Name.Length > 128 || field.Name.Any(char.IsControl) ||
                !names.Add(field.Name) || field.ValueType != "int64-q32.32") throw new ReloadException("DESCRIPTOR_FIELD");
            _ = ReloadFormat.Raw(field.DefaultRaw); _ = ReloadFormat.Utf8.GetByteCount(field.Name);
        }
    }
    private static ReloadState Copy(ReloadState value) => value with { Descriptor = Copy(value.Descriptor), Values = value.Values.ToArray(), Branches = value.Branches.ToArray() };
    private static ReloadState WithCode(ReloadState value, string codeHash, string reason)
    {
        long nextEpoch = checked(value.CodeEpoch + 1), nextSim = checked(value.SimEpoch + 1);
        string branch = "branch-" + nextEpoch.ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        return value with { CodeHash = codeHash, CodeEpoch = nextEpoch, SimEpoch = nextSim, BranchId = branch,
            Branches = [.. value.Branches, new(branch, value.BranchId, value.Tick, codeHash, reason)] };
    }
    private static ReloadDescriptor Copy(ReloadDescriptor value) => value with { Fields = value.Fields.ToArray() };
    private static DataTransaction Copy(DataTransaction value) => value with { Changes = value.Changes.ToArray() };
    private static TransactionResult Copy(TransactionResult value) => value with { Changes = value.Changes.ToArray(), RequestedChanges = value.RequestedChanges?.ToArray() };
}
