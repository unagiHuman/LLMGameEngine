using System.Security.Cryptography;
using System.Text;
using Engine.Simulation.Authoring;

namespace Engine.Gameplay.Scene;

public enum GameplayPhase { Title, Play, Pause, GameOver }

/// <summary>A scene owns the state included in Save. Its factory must clean up construction failures before returning.</summary>
public interface IGameplayScene : IDisposable
{
    byte[] Save();
}

/// <summary>Version identifies the game's payload and construction contract. Factories return a fresh, isolated owner.</summary>
public sealed class GameplaySceneDefinition<T> where T : class, IGameplayScene
{
    public string Key { get; }
    public int Version { get; }
    internal Func<T> Create { get; }
    internal Func<ReadOnlyMemory<byte>, T> Restore { get; }
    internal Action<T>? Validate { get; }
    public GameplaySceneDefinition(string key, int version, Func<T> create, Func<ReadOnlyMemory<byte>, T> restore, Action<T>? validate = null)
    {
        GameplaySceneFlow<T>.Key(key);
        if (version < 1) throw new GameException("SCENE_FLOW_VERSION");
        ArgumentNullException.ThrowIfNull(create); ArgumentNullException.ThrowIfNull(restore);
        Key = key; Version = version; Create = create; Restore = restore; Validate = validate;
    }
}

/// <summary>Single-thread scene ownership. Candidate construction/validation precedes publication; retirement errors never undo a committed switch.</summary>
public sealed partial class GameplaySceneFlow<T> : IDisposable where T : class, IGameplayScene
{
    private readonly Dictionary<string, GameplaySceneDefinition<T>> definitions;
    private readonly string initialScene, contract;
    private readonly LogicState state = new("engine.scene-flow");
    private readonly LogicField<long> phase;
    private readonly LogicField<string> scene, signature;
    private readonly int thread = Environment.CurrentManagedThreadId;
    private LogicWorld world;
    private LogicActor actor;
    private T current;
    private bool busy, disposed;
    private long activation = 1;
    public T Current { get { Own(); return current; } }
    public string SceneKey { get { Own(); return actor.Read(scene); } }
    public GameplayPhase Phase { get { Own(); return (GameplayPhase)actor.Read(phase); } }
    public long Revision { get { Own(); return world.Tick; } }
    /// <summary>Local lifetime token. Changes on every replacement, including Restore. Never rewinds with saved metadata.</summary>
    public long Activation { get { Own(); return activation; } }
    public Exception? LastCleanupError { get; private set; }

    public GameplaySceneFlow(IEnumerable<GameplaySceneDefinition<T>> definitions, string initialScene)
    {
        ArgumentNullException.ThrowIfNull(definitions); Key(initialScene);
        var captured = definitions.Take(65).ToArray();
        if (captured.Length is < 1 or > 64 || captured.Any(d => d is null) || captured.Select(d => d.Key).Distinct(StringComparer.Ordinal).Count() != captured.Length)
            throw new GameException("SCENE_FLOW_REGISTRY");
        this.definitions = captured.ToDictionary(d => d.Key, StringComparer.Ordinal); this.initialScene = initialScene;
        var first = Definition(initialScene);
        contract = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("scene-flow-v1\n" + initialScene + "\n" + string.Join('\n', captured.OrderBy(d => d.Key, StringComparer.Ordinal).Select(d => d.Key + ":" + d.Version.ToString(System.Globalization.CultureInfo.InvariantCulture))))));
        phase = state.Int64("phase", 0, 0, 3); scene = state.Text("scene", initialScene, 80); signature = state.Text("contract", contract, 64);
        world = NewWorld(); actor = world.Resolve("flow");
        // A constructor's callbacks must not be allowed to observe a half-published owner through re-entry.
        busy = true; current = null!;
        try { current = Candidate(first, null); }
        finally { busy = false; }
    }

    public void Start() => ChangePhase(GameplayPhase.Title, GameplayPhase.Play);
    public void Pause() => ChangePhase(GameplayPhase.Play, GameplayPhase.Pause);
    public void Resume() => ChangePhase(GameplayPhase.Pause, GameplayPhase.Play);
    public void EndGame() => ChangePhase(GameplayPhase.Play, GameplayPhase.GameOver);
    public void Retry()
    {
        Enter(); try { Require(GameplayPhase.GameOver); Replace(actor.Read(scene), GameplayPhase.Play); } finally { busy = false; }
    }
    public void ReturnToTitle()
    {
        Enter(); try { Replace(initialScene, GameplayPhase.Title); } finally { busy = false; }
    }
    /// <summary>Loads a fresh registered scene. New scenes enter Title or Play; Pause/EndGame are explicit transitions.</summary>
    public void Switch(string key, GameplayPhase initialPhase = GameplayPhase.Play)
    {
        Enter(); try
        {
            if (initialPhase is not (GameplayPhase.Title or GameplayPhase.Play)) throw new GameException("SCENE_FLOW_PHASE");
            Replace(key, initialPhase);
        }
        finally { busy = false; }
    }
    /// <summary>Runs the game-owned update only in Play. The callback's own state transaction is its responsibility.</summary>
    public bool Step(Action<T> update)
    {
        ArgumentNullException.ThrowIfNull(update); Enter();
        try { if (actor.Read(phase) != (long)GameplayPhase.Play) return false; update(current); return true; }
        finally { busy = false; }
    }

    private void ChangePhase(GameplayPhase from, GameplayPhase to)
    {
        Enter(); try { Require(from); world.Step(world.CreateInput().With(actor, phase, (long)to)); } finally { busy = false; }
    }
    private void Require(GameplayPhase expected)
    { if (actor.Read(phase) != (long)expected) throw new GameException("SCENE_FLOW_TRANSITION"); }
    private void Replace(string key, GameplayPhase nextPhase)
    {
        var definition = Definition(key); long nextActivation = checked(activation + 1);
        var next = NewWorld(); next.Restore(world.Save()); var owner = next.Resolve("flow");
        next.Step(next.CreateInput().With(owner, phase, (long)nextPhase).With(owner, scene, key));
        T candidate = Candidate(definition, null);
        Publish(candidate, next, nextActivation);
    }
    private T Candidate(GameplaySceneDefinition<T> definition, byte[]? payload)
    {
        T value = payload is null ? definition.Create() : definition.Restore(payload);
        if (value is null) throw new GameException("SCENE_FLOW_FACTORY_NULL");
        // An alias is not ours to retire on a failed candidate operation.
        if (ReferenceEquals(value, current)) throw new GameException("SCENE_FLOW_FACTORY_ALIAS");
        try { definition.Validate?.Invoke(value); return value; }
        catch { Retire(value); throw; }
    }
    private void Publish(T candidate, LogicWorld next, long nextActivation)
    {
        var nextActor = next.Resolve("flow"); T previous = current;
        current = candidate; world = next; actor = nextActor; activation = nextActivation;
        LastCleanupError = null; Retire(previous);
    }
    private LogicWorld NewWorld()
    {
        var value = new LogicRecipe(state).Build(seed: 0);
        value.Spawn("flow", "Scene Flow", state.Create()); return value;
    }
    private GameplaySceneDefinition<T> Definition(string key)
    { Key(key); return definitions.TryGetValue(key, out var definition) ? definition : throw new GameException("SCENE_FLOW_UNKNOWN"); }
    internal static void Key(string key)
    {
        if (key is null || key.Length is < 1 or > 80 || key.Any(c => !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-' or '_')))
            throw new GameException("SCENE_FLOW_KEY");
    }
    private void Own()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Environment.CurrentManagedThreadId != thread) throw new GameException("SCENE_FLOW_THREAD");
    }
    private void Enter() { Own(); if (busy) throw new GameException("SCENE_FLOW_REENTRANT"); busy = true; }
    private void Retire(T value) { try { value.Dispose(); } catch (Exception error) { LastCleanupError = error; } }
    public void Dispose()
    {
        if (disposed) return; Enter(); disposed = true;
        try { Retire(current); } finally { busy = false; }
    }
}
