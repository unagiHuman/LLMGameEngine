using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;
using Engine.Development;

namespace Samples.PhysicsMutable;

// Public ownership and transaction checks shared by baseline/current products.
// No cache reflection, timing, GPU, IL application or source compilation.
internal static class LargeMutableHostCostChecks
{
    private const string Source = "static long Step(long state,long delta)=>checked(state+delta);";
    private static long Logic(long value, long delta) => checked(value + delta);
    private static PhysicsLargeMutableGame Game() => new(PhysicsLargeMutableProfile.Large1000, initialCount: 4);
    private static string Failure(Action action)
    { try { action(); return ""; } catch (Exception error) { return error.Message; } }

    internal static void Verify(string output)
    {
        Directory.CreateDirectory(output);
        var checks = new List<string>(); var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        void Check(bool passed, string name) { if (!passed) throw new InvalidOperationException("large-host-cost: " + name); checks.Add(name); }
        void Equal(byte[] expected, byte[] actual, string name) { Check(expected.AsSpan().SequenceEqual(actual), name); }

        var original = Game(); var owner = new DevelopmentOwner(original, Source); byte[] initial = owner.Save();
        original.Execute(new("step", []), Logic); Equal(initial, owner.Save(), "initial-game-owner-independent");
        var selected = ((PhysicsLargeMutableGame)owner.Game).SelectedBody!.Value;
        var select = PhysicsLargeMutableGame.LifetimeCommand("select", selected);
        owner = owner.Prepare(select, Logic); byte[] saved = owner.Save(); select.Arguments[0] = "caller-mutation";
        Equal(saved, owner.Save(), "incoming-command-journal-owned");
        var exposed = owner.Control; exposed.Branches[0].InitialGame[0] ^= 1;
        exposed.Branches[0].Commands[0].Arguments[0] = "control-arguments";
        exposed.Branches[0].Commands[0] = new("control-command", []);
        exposed.Branches[0] = exposed.Branches[0] with { Source = "control-branch" };
        Equal(saved, owner.Save(), "public-control-all-container-levels-independent");
        Check(owner.Control.Branches[0].Commands[0].Arguments[0] == selected.Entity.ToString(), "public-control-journal-held");
        byte[] publicSave = owner.Save(); publicSave[0] ^= 1; Equal(saved, owner.Save(), "public-save-array-independent");
        var publicGame = (PhysicsLargeMutableGame)owner.Game; publicGame.Execute(new("rng", []), Logic);
        Equal(saved, owner.Save(), "public-game-fork-independent");
        var stepped = owner.Prepare(new("step", []), Logic); Equal(saved, owner.Save(), "prepare-old-owner-held");
        Check(((PhysicsLargeMutableGame)stepped.Game).Tick == 1, "prepare-new-owner-advanced");
        var codeOwner = owner.PrepareCode(Source + " // next source"); Equal(saved, owner.Save(), "prepare-code-old-owner-held");
        Check(codeOwner.Control.SimEpoch == 2 && codeOwner.Control.RunMode == "paused", "prepare-code-new-epoch-paused");
        Equal(saved, DevelopmentOwner.Load(saved, Game(), Logic).Save(), "external-full-load-canonical-replay");
        Equal(saved, owner.Prepare(new("replay", []), Logic).Save(), "accepted-replay-exact");
        hashes.Add("large-owner-selected", DevelopmentFormat.Hash(saved));

        var playing = owner.Prepare(new("play", []), Logic); var manual = playing;
        for (int i = 0; i < 8; i++) manual = manual.Prepare(new("step", []), Logic);
        var batch = playing.PrepareFixedSteps(8, Logic);
        Equal(manual.Save(), batch.Save(), "fixed-eight-manual-full-bytes");
        Check(((PhysicsLargeMutableGame)batch.Game).Tick == 8, "fixed-eight-logical-clock");
        hashes.Add("large-owner-fixed-eight", DevelopmentFormat.Hash(batch.Save()));

        var policy = new FixturePolicy(); var replayOwner = new DevelopmentOwner(new FixtureGame(policy), Source);
        replayOwner = replayOwner.Prepare(new("set", ["7"]), Logic); byte[] replayHeld = replayOwner.Save();
        policy.MutateThenThrow = true;
        Check(Failure(() => replayOwner.Prepare(new("replay", []), Logic)) == "fixture-replay-arguments", "replay-mutating-callback-rejected");
        Equal(replayHeld, replayOwner.Save(), "replay-mutating-callback-old-save-held");
        Check(replayOwner.Control.Branches[0].Commands[0].Arguments[0] == "7", "replay-private-journal-arguments-held");
        policy.MutateThenThrow = false;
        Equal(replayHeld, replayOwner.Prepare(new("replay", []), Logic).Save(), "replay-mutating-callback-retry-exact");
        policy.BadFork = true;
        Check(Failure(() => replayOwner.Prepare(new("step", []), Logic)) == "DEVELOPMENT_FORK_IDENTITY", "custom-bad-fork-still-rejected");
        Equal(replayHeld, replayOwner.Save(), "custom-bad-fork-old-save-held"); policy.BadFork = false;
        hashes.Add("fixture-replay-held", DevelopmentFormat.Hash(replayHeld));

        string capturePath = Path.Combine(output, "isolated-capture"); Directory.CreateDirectory(capturePath);
        using var code = new FixtureCode(); var capture = new FixtureCapture();
        var runner = new DevelopmentRunner(new(Game(), Source), code, capture, capturePath, "host-cost-build", "cpu-fixture", DevelopmentLogLevel.Test);
        var ready = runner.Ready(); byte[] readyState = ready.State.ToArray(), readyImage = ready.Image.ToArray();
        _ = DevelopmentRunner.ReadReply(ready); ready.State[0] ^= 1; ready.Image[0] ^= 1;
        var held = runner.Execute(new(1, "capture", [])); Equal(readyState, held.State, "reply-state-array-independent");
        Equal(readyImage, held.Image, "reply-image-array-independent");
        capture.Fail = true; var rejected = runner.Execute(new(2, "step", []));
        Check(DevelopmentRunner.ReadReply(rejected) is { Status: "rejected", Code: "fixture-isolated-capture" }, "isolated-late-capture-rejected");
        Equal(readyState, rejected.State, "isolated-late-capture-full-owner-held");
        Equal(readyState, File.ReadAllBytes(Path.Combine(capturePath, "last-checkpoint.devhost")), "isolated-late-capture-checkpoint-held");
        Check(capture.Aborts == 1 && capture.Commits == 1 && capture.AcceptedTick == 0, "isolated-late-capture-disposed-unpublished");
        capture.Fail = false; var accepted = runner.Execute(new(3, "step", []));
        Check(DevelopmentRunner.ReadReply(accepted).Tick == 1 && capture.AcceptedTick == 1, "isolated-late-capture-retry-published");
        Equal(accepted.State, File.ReadAllBytes(Path.Combine(capturePath, "last-checkpoint.devhost")), "accepted-reply-checkpoint-exact");
        hashes.Add("large-runner-one-step", DevelopmentFormat.Hash(accepted.State));

        string metadataPath = Path.Combine(output, "metadata-budget"); Directory.CreateDirectory(metadataPath);
        var metadataPolicy = new FixturePolicy { LargeInspector = true }; var metadataCapture = new FixtureCapture();
        var metadataRunner = new DevelopmentRunner(new(new FixtureGame(metadataPolicy), Source), code, metadataCapture, metadataPath, "host-cost-build", "cpu-fixture", DevelopmentLogLevel.Test);
        var metadataReady = metadataRunner.Ready(); int prepared = metadataCapture.Prepares;
        var metadataReject = metadataRunner.Execute(new(1, "set", ["91"]));
        Check(DevelopmentRunner.ReadReply(metadataReject).Code == "DEVELOPMENT_REPLY_SIZE", "escaped-inspector-actual-json-budget-rejected");
        Check(metadataCapture.Prepares == prepared && metadataCapture.Captures == 1, "metadata-budget-before-native-prepare");
        Equal(metadataReady.State, metadataReject.State, "metadata-budget-full-owner-held");
        Check(DevelopmentRunner.ReadReply(metadataRunner.Execute(new(2, "step", []))).Tick == 1, "metadata-budget-rejection-reusable");

        using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteString("mode", "large-mutable-host-cost"); writer.WriteNumber("processId", Environment.ProcessId);
            writer.WriteStartArray("checks"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
            writer.WriteStartObject("semanticHashes"); foreach (var pair in hashes) writer.WriteString(pair.Key, pair.Value); writer.WriteEndObject();
            writer.WriteString("scope", "Small four-body actual Large Game plus owned numeric plugin fixtures. Public Control/Save/Game ownership, accepted and external replay, hostile replay argument mutation followed by failure, bad custom Fork, fixed-eight/manual complete bytes, reply/checkpoint identity, isolated late capture disposal/retry, escaped Inspector budget before capture. Public APIs only, common baseline/current source. No cache internals, timings, GPU, code application, compilation, native resources or general dense/host64Hz certification.");
            writer.WriteEndObject(); writer.Flush();
        }
        File.WriteAllBytes(Path.Combine(output, "report.json"), stream.ToArray());
    }

    private sealed class FixturePolicy { internal bool MutateThenThrow, BadFork, LargeInspector; }
    private sealed class FixtureGame(FixturePolicy policy) : IDevelopmentGameFork
    {
        private long value, tick;
        public string Profile => "host-cost-fixture-v1";
        public string Contract => "host-cost-owned-numeric16-v1";
        public int TickHz => 64;
        public long Tick => tick;
        public byte[] Save() { var bytes = new byte[16]; BinaryPrimitives.WriteInt64LittleEndian(bytes, value); BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(8), tick); return bytes; }
        public IDevelopmentGame Load(byte[] bytes)
        { if (bytes.Length != 16) throw new DevelopmentException("fixture-game-size"); return new FixtureGame(policy) { value = BinaryPrimitives.ReadInt64LittleEndian(bytes), tick = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(8)) }; }
        public IDevelopmentGame Fork() => policy.BadFork ? this : new FixtureGame(policy) { value = value, tick = tick };
        public void Execute(DevelopmentCommand command, Func<long, long, long> logic)
        {
            if (policy.MutateThenThrow && command.Arguments.Length != 0)
            { command.Arguments[0] = "callback-mutation"; throw new DevelopmentException("fixture-replay-arguments"); }
            if (command.Action == "set" && command.Arguments.Length == 1) value = long.Parse(command.Arguments[0], CultureInfo.InvariantCulture);
            else if (command.Action == "step" && command.Arguments.Length == 0) { value = logic(value, 1); tick++; }
            else throw new DevelopmentException("fixture-game-command");
        }
        public DevelopmentEntity[] Inspect() => policy.LargeInspector && value == 91
            ? [new("host-fixture", 0, 1, "ActualEscapedMetadata", [new("counter", "large", "large", "String", new string('"', 100000), false)])] : [];
    }
    private sealed class FixtureCode : IDevelopmentCode
    {
        public string Source => LargeMutableHostCostChecks.Source;
        public string ModuleVersionId => "host-cost-fixture";
        public int Generation => 0;
        public bool MethodSupported => false;
        public long Step(long value, long delta) => Logic(value, delta);
        public DevelopmentCodeResult Apply(string source, string output) => throw new NotSupportedException("fixture-no-il");
        public void Dispose() { }
    }
    private sealed class FixtureCapture : IDevelopmentCapture
    {
        internal bool Fail;
        internal int Prepares, Captures, Commits, Aborts;
        internal long AcceptedTick = -1;
        public IDevelopmentCaptureCandidate Prepare(IDevelopmentGame game, string canonical, long epoch)
        { Prepares++; return new Lease(this, game.Tick); }
        private sealed class Lease(FixtureCapture owner, long tick) : IDevelopmentCaptureCandidate
        {
            private bool committed, disposed;
            public bool Isolated => true;
            public byte[] Capture()
            { owner.Captures++; if (owner.Fail) throw new DevelopmentException("fixture-isolated-capture"); var image = new byte[DevelopmentWire.MaximumImageBytes]; image[0] = checked((byte)tick); return image; }
            public void Commit() { owner.AcceptedTick = tick; owner.Commits++; committed = true; }
            public void Dispose() { if (disposed) return; disposed = true; if (!committed) owner.Aborts++; }
        }
    }
}
