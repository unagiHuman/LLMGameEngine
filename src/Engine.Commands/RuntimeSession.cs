using System.Collections.ObjectModel;
using System.Globalization;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Simulation;

namespace Engine.Commands;

/// <summary>Common runtime control Handler. Selection uses stable identity; saves use SceneCommands.</summary>
public sealed class RuntimeSession
{
    private DeterministicWorld world;
    public SceneIr SavedScene { get; private set; }
    public bool IsPlaying { get; private set; }
    public EntityId? Selection { get; private set; }
    public long Tick => world.Tick;
    public RuntimeSession(SceneIr scene) { SavedScene = scene; world = new(scene); }
    public void Play() => IsPlaying = true;
    public void Pause() => IsPlaying = false;
    public CanonicalWorldState Step() => world.Step();
    public bool Advance() { if (!IsPlaying) return false; world.Step(); return true; }
    public void Reset() { IsPlaying = false; world.Reset(); }
    public void Select(EntityId entity)
    {
        if (!world.QueryCanonical().Any(body => body.Id == entity)) throw new WorldValidationException("SELECTION_ENTITY_UNRESOLVED");
        Selection = entity;
    }
    public void Reload(SceneIr scene)
    {
        var candidate = new DeterministicWorld(scene);
        EntityId? selection = Selection.HasValue && candidate.TryGetHandle(Selection.Value, out _) ? Selection : null;
        SavedScene = scene; world = candidate; IsPlaying = false; Selection = selection;
    }
    public RuntimeEditResult EditSelected(string expectedTick, RuntimeEditValues values, EntityHandle? expectedHandle = null) =>
        Edit(Selection?.ToString() ?? "", expectedTick, values, expectedHandle);
    /// <summary>UI and CLI share this decimal/identity validation and candidate World update.</summary>
    public RuntimeEditResult Edit(string entityId, string expectedTick, RuntimeEditValues values, EntityHandle? expectedHandle = null)
    {
        CanonicalWorldState before = world.CaptureState();
        EntityId target = default;
        try
        {
            if (!EntityId.TryParse(entityId, out target)) throw new WorldValidationException("RUNTIME_ENTITY_ID");
            if (!long.TryParse(expectedTick, NumberStyles.None, CultureInfo.InvariantCulture, out long tick) || tick < 0 ||
                tick.ToString(CultureInfo.InvariantCulture) != expectedTick) throw new WorldValidationException("RUNTIME_EXPECTED_TICK_FORMAT");
            if (values is null) throw new WorldValidationException("RUNTIME_EDIT_EMPTY");
            var edit = new RuntimeBodyEdit(Parse(values.Position, "position"), Parse(values.Velocity, "velocity"), Parse(values.Radius, "radius"));
            if (!world.TryGetHandle(target, out EntityHandle current)) throw new WorldValidationException("RUNTIME_ENTITY_UNRESOLVED");
            EntityHandle handle = expectedHandle ?? current;
            // A valid handle for another UUID must not turn a targeted edit into a different entity edit.
            if (world.Get(handle).Id != target) throw new WorldValidationException("RUNTIME_HANDLE_TARGET_MISMATCH");
            CanonicalWorldState after = world.EditRuntime(handle, tick, edit);
            return Result(true, "applied", [], after);
        }
        catch (WorldValidationException e)
        { return Result(false, "rejected", [new(e.Code, "", "Runtime edit was rejected: " + e.Code)], world.CaptureState()); }

        RuntimeEditResult Result(bool success, string status, AuthoringDiagnostic[] diagnostics, CanonicalWorldState state) => new()
        {
            Success = success, Status = status, EntityId = target.IsValid ? target.ToString() : entityId,
            ExpectedTick = expectedTick, CurrentTick = state.Tick.ToString(CultureInfo.InvariantCulture),
            SavedRevision = SavedScene.Revision.ToString(CultureInfo.InvariantCulture),
            BeforeStateSha256 = before.Sha256, State = state, Diagnostics = diagnostics
        };
    }
    private static long? Parse(string? value, string field)
    {
        if (value is null) return null;
        try { return Fix64.Parse(value).Raw; }
        catch (Exception e) when (e is FormatException or OverflowException)
        { throw new WorldValidationException("RUNTIME_" + field.ToUpperInvariant() + "_DECIMAL"); }
    }
    public ReadOnlyCollection<BodyState> QueryCanonical() => world.QueryCanonical();
    public CanonicalWorldState CaptureState() => world.CaptureState();
    public AuthoringEntityIr? SelectedSaved => Selection.HasValue ? SavedScene.Entities.FirstOrDefault(body => body.Id == Selection.Value) : null;
    public BodyState? SelectedRuntime => Selection.HasValue ? world.QueryCanonical().FirstOrDefault(body => body.Id == Selection.Value) : null;
    public static HeadlessRunResult Run(SceneIr scene, int ticks)
    {
        if (ticks is < 0 or > 600) throw new WorldValidationException("TICK_COUNT_RANGE");
        var session = new RuntimeSession(scene); var states = new List<CanonicalWorldState> { session.CaptureState() };
        for (int i = 0; i < ticks; i++) states.Add(session.Step());
        return new(Array.AsReadOnly(states.ToArray()));
    }
}

public sealed record RuntimeEditValues(string? Position = null, string? Velocity = null, string? Radius = null);
public sealed class RuntimeEditResult
{
    public string Event { get; set; } = "engine.runtime.edit";
    public string ContractId { get; set; } = "w10-runtime-only-edit-v1";
    public string Handler { get; set; } = "Engine.Commands.RuntimeSession.Edit";
    public bool Success { get; set; }
    public string Status { get; set; } = "rejected";
    public string EntityId { get; set; } = "";
    public string ExpectedTick { get; set; } = "";
    public string CurrentTick { get; set; } = "";
    public string SavedRevision { get; set; } = "";
    public string BeforeStateSha256 { get; set; } = "";
    public CanonicalWorldState State { get; set; } = null!;
    public AuthoringDiagnostic[] Diagnostics { get; set; } = [];
}
