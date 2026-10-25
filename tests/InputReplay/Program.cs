using System.Numerics;
using System.Text;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Rendering;
using Engine.Simulation;
using Engine.Simulation.Authoring;
using Samples.InputReplay;

int checks = 0;
void Check(bool valid, string name) { if (!valid) throw new Exception("FAILED " + name); checks++; Console.WriteLine("PASS " + name); }
void Reject<T>(Action action, string name) where T : Exception
{
    try { action(); } catch (T) { checks++; Console.WriteLine("PASS " + name); return; }
    throw new Exception("Expected " + typeof(T).Name + ": " + name);
}
var bindings = InputLogicGame.Bindings;
var map = new InputActionMap(bindings);
var recording = new InputRecording(bindings);
var firstCursor = recording.CreatePlayback();
var pointer = new PointerKey(InputSource.Mouse, "mouse0");
long sequence = 0;
PointerSample P(PointerEventKind kind, Vector2 position, int width = 640, int height = 480, PointerKey? key = null)
    => new(++sequence, key ?? pointer, kind, position, SurfaceWidth: width, SurfaceHeight: height);
Vector2 center = new(319.5f, 239.5f);
var snapshots = new List<InputActionSnapshot>();
for (int frame = 1; frame <= 10; frame++)
{
    if (frame == 1)
    {
        map.Submit(new(InputSource.Keyboard, "keyboard0", "Key.D", 1));
        map.Submit(new(InputSource.Keyboard, "keyboard0", "Space", 1));
        map.Submit(new(InputSource.Keyboard, "keyboard0", "Space", 0));
        map.Submit(new(InputSource.Mouse, "mouse0", "DeltaX", 23));
    }
    if (frame == 3) map.Cancel();
    if (frame == 4) map.Submit(new(InputSource.Gamepad, "pad0", "LeftX", -32768));
    if (frame == 5) map.Release(InputSource.Gamepad, "pad0");
    if (frame == 6) map.Submit(new(InputSource.Mouse, "mouse0", "DeltaX", -7));
    int width = frame == 8 ? 800 : 640;
    PointerSample[] samples = frame switch
    {
        1 => [P(PointerEventKind.Down, center), P(PointerEventKind.Up, center), P(PointerEventKind.Down, center), P(PointerEventKind.Up, center)],
        2 => [P(PointerEventKind.Down, center)],
        3 => [P(PointerEventKind.Move, center + new Vector2(60, 10))],
        4 => [P(PointerEventKind.Move, center), P(PointerEventKind.Up, center + new Vector2(30, 0))],
        5 => [P(PointerEventKind.Down, center)],
        6 => [new(sequence += 4500, pointer, PointerEventKind.CancelAll, Vector2.Zero, SurfaceWidth: 640, SurfaceHeight: 480)],
        7 => [P(PointerEventKind.Down, center)],
        8 => [P(PointerEventKind.Up, center, 800)],
        9 => [P(PointerEventKind.Down, center, key: new(InputSource.Touch, "touch0", 11)),
              P(PointerEventKind.Down, center, key: new(InputSource.Touch, "touch0", 12))],
        10 => [P(PointerEventKind.Up, center, key: new(InputSource.Touch, "touch0", 11)),
               P(PointerEventKind.Up, center, key: new(InputSource.Touch, "touch0", 12))],
        _ => []
    };
    var snapshot = map.TakeSnapshot(); snapshots.Add(snapshot);
    recording.Append(snapshot, frame == 4 ? -0f : 1f / 60f, samples, width, 480, frame >= 6 ? 4500 : 0);
    if (frame == 1) samples[0] = default; // recording must own the pointer storage
}
byte[] bytes = recording.ToUtf8(); string json = Encoding.UTF8.GetString(bytes);
var loaded = InputRecording.FromUtf8(bytes);
Check(bytes.Length == recording.EncodedByteCount, "exact encoded byte accounting");
Check(bytes.SequenceEqual(loaded.ToUtf8()), "canonical Unicode / exact-bit recording roundtrip");
Check(loaded.BindingSha256 == recording.BindingSha256, "binding identity retained");
Check(!firstCursor.TryRead(out _) && firstCursor.Count == 0, "playback cursor owns its frame list");
Check(recording.Frames[0].Pointers[0].Sequence == 1, "pointer arrays are owned");
Check(loaded.Frames[0].Actions["決定"] is { Pressed: true, Released: true, Active: false }, "same-frame tap retained");
Check(loaded.Frames[2].Actions["move.x"] is { Cancelled: true, Released: true, ValueRaw: 0 }, "focus cancellation retained");
Check(loaded.Frames[3].Actions["move.x"].ValueRaw == -Fix64.Scale, "negative fixed-point axis retained");
Check(loaded.Frames[0].Actions["look.x"].ValueRaw == 23 * Fix64.Scale && loaded.Frames[1].Actions["look.x"].ValueRaw == 0, "delta resets at frame boundary");
Check(BitConverter.SingleToInt32Bits(loaded.Frames[3].DeltaSeconds) == int.MinValue, "negative-zero time step bits retained");
Check(loaded.Frames[5].Pointers[0].Kind == PointerEventKind.CancelAll && loaded.Frames[5].DroppedPointerSamples == 4500, "overflow cancellation and loss counter retained");
Check(loaded.Frames[7].SurfaceWidth == 800 && loaded.Frames[7].Pointers[0].SurfaceWidth == 800, "frame and message-time viewport retained");
Check(loaded.Frames[8].Pointers.Select(p => p.Pointer.Id).SequenceEqual(new[] { 11, 12 }), "simultaneous pointer identity retained");
loaded.RequireBindings(bindings); checks++;
Reject<GameException>(() => loaded.RequireBindings(bindings.Reverse()), "binding order mismatch rejected");
var returnedBindings = loaded.Bindings; returnedBindings[0] = returnedBindings[0] with { Action = "changed" };
Check(loaded.Bindings[0].Action == "move.x", "binding storage is owned");
Reject<NotSupportedException>(() => ((IList<RecordedInputFrame>)loaded.Frames).Clear(), "frame collection is read-only");
Reject<NotSupportedException>(() => ((IDictionary<string, InputActionState>)loaded.Frames[0].Actions.Actions).Clear(), "action dictionary is read-only");
var cursor = loaded.CreatePlayback(); cursor.Seek(9);
Check(cursor.TryRead(out var last) && last!.Actions.Frame == 10 && !cursor.TryRead(out _), "cursor seek and end");
cursor.Seek(0); Check(cursor.TryRead(out var first) && first!.Actions.Frame == 1, "cursor rewind");
Reject<ArgumentOutOfRangeException>(() => cursor.Seek(11), "cursor bounds");

// Actual picking is rerun from saved screen-space samples, never from saved derived hits or native handles.
(InputLogicGame Game, Dictionary<PointerInteractionKind, int> Counts) Run(InputRecording tape)
{
    var builder = new RenderSceneBuilder().AddCamera("main", ForwardCamera.Create(new(0, 0, 5), Vector3.Zero, new(5, 7, 4), Vector3.Zero));
    var geometry = builder.CreateGeometry(PrimitiveFactory.Box("box", Fix64.One, Fix64.One, Fix64.One).Mesh);
    var material = builder.CreateMaterial(new ForwardMaterial("white", Vector4.One, 0, .5f, [255, 255, 255, 255], new string('0', 64), "replay-test"));
    builder.CreateInstance("target", geometry, material, Matrix4x4.Identity, 7, false);
    string hash = GameFormat.Hash("{}");
    var picker = builder.BuildFrame(new("input-replay", hash, "{}", hash, hash, 0, 1, 1), "main", shadowEnabled: false).CreatePicker();
    var interaction = new PointerInteraction(); var game = new InputLogicGame(); var counts = new Dictionary<PointerInteractionKind, int>();
    var playback = tape.CreatePlayback();
    while (playback.TryRead(out var frame))
    {
        var events = new List<PointerInteractionEvent>();
        foreach (var sample in frame!.Pointers)
            events.AddRange(interaction.Process(sample, picker, new(0, 0, sample.SurfaceWidth, sample.SurfaceHeight)));
        events.AddRange(interaction.Refresh(picker, new(0, 0, frame.SurfaceWidth, frame.SurfaceHeight)));
        foreach (var item in events) counts[item.Kind] = counts.GetValueOrDefault(item.Kind) + 1;
        game.Step(frame.Actions, events);
    }
    return (game, counts);
}
var original = Run(recording); var replayed = Run(loaded);
byte[] state = original.Game.World.Save();
Check(state.SequenceEqual(replayed.Game.World.Save()), "fresh-world pointer replay produces identical ECS state bytes");
Check(original.Game.Player.Read(original.Game.X) == Fix64.Scale && original.Game.Player.Read(original.Game.LookTotal) == 16 * Fix64.Scale, "arbitrary actions drive a real LogicRule");
Check(original.Game.Player.Read(original.Game.Score) == 5, "same-frame and simultaneous pointer clicks retain counts");
Check(original.Game.Player.Read(original.Game.HeldTicks) == 3 && original.Game.Player.Read(original.Game.Cancels) == 1, "active and cancellation signals bridge to Logic");
Check(original.Counts.GetValueOrDefault(PointerInteractionKind.Click) == 4 && original.Counts.GetValueOrDefault(PointerInteractionKind.DragStart) == 1
    && original.Counts.GetValueOrDefault(PointerInteractionKind.DragEnd) == 1 && original.Counts.GetValueOrDefault(PointerInteractionKind.Cancel) == 2, "drag return / final-Up / overflow / resize replay semantics");
Check(original.Counts.OrderBy(k => k.Key).SequenceEqual(replayed.Counts.OrderBy(k => k.Key)), "derived event counts reproduce after codec");

var live = new InputLogicGame(); var snapshot1 = snapshots[0]; var savedInitial = live.World.Save();
var batch = live.Inputs.CreateInput(snapshot1);
Check(live.World.Save().SequenceEqual(savedInitial) && batch.Tick == 1 && batch.Count == 7, "bridge construction has no world side effects");
live.World.Step(batch);
Reject<LogicAuthoringException>(() => live.World.Step(batch), "committed bridge batch cannot run twice");
var staleMappings = live.Inputs; live.Restore(savedInitial);
Reject<LogicAuthoringException>(() => staleMappings.CreateInput(snapshot1), "old mappings expire on restore");
live.Step(snapshot1);
Check(live.Player.Read(live.Score) == 1 && live.World.Tick == 1, "actor re-resolution and rebinding after restore");
byte[] beforeFailure = live.World.Save();
var duplicate = new LogicInputActions(live.World).BindRaw("move.x", live.Player, live.Move).BindRaw("move.x", live.Player, live.Move);
Reject<LogicAuthoringException>(() => duplicate.CreateInput(snapshot1), "duplicate mapped field rejected by existing batch");
var unknown = new LogicInputActions(live.World).BindRaw("missing", live.Player, live.Move);
Reject<GameException>(() => unknown.CreateInput(snapshot1), "unknown action is not a silent zero");
var other = new InputLogicGame();
Reject<LogicAuthoringException>(() => new LogicInputActions(live.World).BindRaw("move.x", other.Player, other.Move).CreateInput(snapshot1), "cross-world actor rejected");
Check(live.World.Save().SequenceEqual(beforeFailure), "failed mappings preserve accepted world bytes");
live.World.Destroy(live.Player); live.World.Spawn("player", "replacement", live.Move.State.Create());
byte[] beforeStale = live.World.Save();
Reject<EcsException>(() => live.Inputs.CreateInput(snapshot1), "destroyed and recreated actor lifetime rejected");
Check(live.World.Save().SequenceEqual(beforeStale), "stale mapping does not partially write replacement");
live.Restore(beforeFailure);
var limited = new LogicState("limited"); var tiny = limited.Int64("tiny", maximum: 1);
var limitedWorld = new LogicRecipe(limited).Build(); var limitedActor = limitedWorld.Spawn("actor", "Limited", limited.Create());
byte[] limitedBefore = limitedWorld.Save();
Reject<EcsException>(() => new LogicInputActions(limitedWorld).BindRaw("move.x", limitedActor, tiny).CreateInput(snapshot1), "mapped raw field range enforced");
Check(limitedWorld.Save().SequenceEqual(limitedBefore), "range failure has no partial publication");

void Bad(string changed, string name) => Reject<GameException>(() => InputRecording.FromUtf8(Encoding.UTF8.GetBytes(changed)), name);
Bad(json[..^1], "truncated JSON");
Bad(json.Replace("\"schemaVersion\":1", "\"schemaVersion\":1,\"schemaVersion\":1", StringComparison.Ordinal), "duplicate JSON property");
Bad(json.Replace("\"schemaVersion\":1", "\"schemaVersion\":2", StringComparison.Ordinal), "unsupported schema");
Bad(json.Replace("\"schemaVersion\":1", "\"schemaVersion\":1,\"unknown\":0", StringComparison.Ordinal), "unknown JSON property");
Bad(json.Replace(InputRecording.Contract, "other", StringComparison.Ordinal), "unsupported contract");
Bad(json.Replace(loaded.BindingSha256, new string('0', 64), StringComparison.Ordinal), "binding fingerprint mismatch");
Bad(json.Replace("\"raw\":\"98784247808\"", "\"raw\":\"9223372036854775807\"", StringComparison.Ordinal), "delta outside declared recording range");
Bad(json.Replace("\"raw\":\"0\"", "\"raw\":\"00\"", StringComparison.Ordinal), "noncanonical 64-bit integer string");
Bad(json.Replace("\"frame\":\"2\"", "\"frame\":\"3\"", StringComparison.Ordinal), "frame gap");
Bad(json.Replace("\"sequence\":\"2\"", "\"sequence\":\"1\"", StringComparison.Ordinal), "repeated pointer sequence");
Bad(json.Replace("\"kind\":\"Down\"", "\"kind\":\"0\"", StringComparison.Ordinal), "numeric enum string");
Bad(json.Replace("\"kind\":\"Down\"", "\"kind\":\"down\"", StringComparison.Ordinal), "noncanonical enum case");
Bad(json.Replace("\"deltaBits\":1015580809", "\"deltaBits\":2139095040", StringComparison.Ordinal), "nonfinite stored time step");
Bad(json.Replace("\"surfaceWidth\":640", "\"surfaceWidth\":0", StringComparison.Ordinal), "unpaired surface dimensions");
Bad(json.Replace("\"droppedPointers\":\"4500\"", "\"droppedPointers\":\"-1\"", StringComparison.Ordinal), "negative dropped counter");
Reject<GameException>(() => InputRecording.FromUtf8(new byte[InputRecording.MaximumBytes + 1]), "JSON byte cap before parse");
Reject<GameException>(() => new InputRecording([new("\ud800", InputSource.Keyboard, "A")]), "invalid UTF-16 action identity rejected without replacement");
Reject<GameException>(() => new InputRecording([new("a", InputSource.Keyboard, "\udfff")]), "invalid UTF-16 control identity rejected");
var atomic = new InputRecording(bindings); atomic.Append(snapshot1, 0, recording.Frames[0].Pointers, 640, 480);
byte[] beforeAppend = atomic.ToUtf8();
Reject<GameException>(() => atomic.Append(snapshot1, 0), "repeated frame rejected");
Reject<GameException>(() => atomic.Append(snapshots[1], float.NaN), "nonfinite host time rejected");
Reject<GameException>(() => atomic.Append(snapshots[1], 0, [new(99, pointer, PointerEventKind.Move, new(float.PositiveInfinity, 0))]), "nonfinite pointer rejected");
Reject<GameException>(() => atomic.Append(snapshots[1], 0, [new(99, new(InputSource.Mouse, "\ud800"), PointerEventKind.Move, center)]), "invalid UTF-16 device identity rejected");
Reject<GameException>(() => atomic.Append(snapshots[1], 0, [P(PointerEventKind.Move, center) with { Sequence = 1 }]), "out-of-order pointer rejected before mutation");
Reject<GameException>(() => atomic.Append(snapshots[1], 0, Enumerable.Range(1, 4097).Select(n => new PointerSample(n + 100, pointer, PointerEventKind.Move, center))), "pointer count is bounded");
var foreignMap = new InputActionMap([new("unknown", InputSource.Keyboard, "X")]); _ = foreignMap.TakeSnapshot();
Reject<GameException>(() => atomic.Append(foreignMap.TakeSnapshot(), 0), "foreign action set rejected at a valid frame number");
Check(beforeAppend.SequenceEqual(atomic.ToUtf8()), "all failed appends leave recording bytes unchanged");
atomic.Append(snapshots[1], 0); Check(atomic.Frames.Count == 2, "valid append can follow a rejection");
var empty = new InputRecording([new("a", InputSource.Keyboard, "A")]);
Check(InputRecording.FromUtf8(empty.ToUtf8()).Frames.Count == 0, "empty recording roundtrip");
var emoji = new InputRecording([new("選択😀", InputSource.Keyboard, "A")]);
emoji.Append(new InputActionMap(emoji.Bindings).TakeSnapshot(), 0);
Check(InputRecording.FromUtf8(emoji.ToUtf8()).Frames[0].Actions.Actions.ContainsKey("選択😀"), "valid supplementary Unicode identity retained");
var single = new InputRecording([new("a", InputSource.Keyboard, "A")]); single.Append(new InputActionMap(single.Bindings).TakeSnapshot(), 0);
string large = Encoding.UTF8.GetString(single.ToUtf8()).Replace("\"frame\":\"1\"", "\"frame\":\"9223372036854775807\"", StringComparison.Ordinal);
Check(InputRecording.FromUtf8(Encoding.UTF8.GetBytes(large)).Frames[0].Actions.Frame == long.MaxValue, "full Int64 frame precision beyond JavaScript safe integer");
var byteBoundBindings = Enumerable.Range(0, 256).Select(n => new InputActionBinding("action-" + n, InputSource.Keyboard, "key-" + n)).ToArray();
var byteBoundMap = new InputActionMap(byteBoundBindings); var byteBound = new InputRecording(byteBoundBindings);
while (true)
{
    var sample = byteBoundMap.TakeSnapshot();
    try { byteBound.Append(sample, 0); }
    catch (GameException error) when (error.Code == "INPUT_RECORDING_BYTES") { break; }
}
Check(byteBound.EncodedByteCount <= InputRecording.MaximumBytes && byteBound.Frames.Count > 0, "incremental byte cap stops a long recording");
Check(byteBound.ToUtf8().Length == byteBound.EncodedByteCount, "byte cap includes envelope and commas");
if (args.Length > 0)
{
    GameFormat.NewDirectory(args[0]); File.WriteAllBytes(Path.Combine(args[0], "input.json"), bytes);
    File.WriteAllBytes(Path.Combine(args[0], "logic.bin"), state);
    File.WriteAllText(Path.Combine(args[0], "result.txt"), $"checks={checks}\ninputSha256={GameFormat.Hash(bytes)}\nstateSha256={GameFormat.Hash(state)}\nstateBytes={state.Length}\n");
}
Console.WriteLine($"InputReplay passed: {checks}; state={GameFormat.Hash(state)}; input={GameFormat.Hash(bytes)}");
