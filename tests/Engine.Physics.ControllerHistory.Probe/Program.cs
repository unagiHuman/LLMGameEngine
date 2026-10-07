using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Development;
using Samples.PhysicsController;

internal sealed record HistoryCheck(string Name, bool Passed);
internal sealed record HistoryReport(string Status, string? Failure, int ProcessId, int Checks,
    long FinalTick, long HistoryStartTick, long RetainedTicks, int SaveBytes, HistoryCheck[] Results);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(HistoryReport))]
internal partial class HistoryJson : JsonSerializerContext;

internal static class Program
{
    private static readonly List<HistoryCheck> checks = [];
    private static long Add(long state, long delta) => checked(state + delta);
    private static DevelopmentCommand Command(string action) => new(action, []);
    private static void Execute(PhysicsControllerGame game, string action) => game.Execute(Command(action), Add);
    private static void Check(string name, bool condition)
    { checks.Add(new(name, condition)); if (!condition) throw new InvalidOperationException(name); }
    private static void Equal(string name, byte[] a, byte[] b) => Check(name, a.AsSpan().SequenceEqual(b));
    private static void Rehash(byte[] bytes) => SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32), bytes.AsSpan(bytes.Length - 32));
    private static void RejectHeld(string name, PhysicsControllerGame game, Action action)
    {
        byte[] before = game.Save(); bool rejected = false;
        try { action(); } catch (DevelopmentException) { rejected = true; }
        Equal(name + "-held", before, game.Save()); Check(name + "-refused", rejected);
    }
    public static int Main(string[] args)
    {
        string? output = null, resume = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--output") output = Path.GetFullPath(args[++i]);
            else if (args[i] == "--resume") resume = Path.GetFullPath(args[++i]);
            else throw new ArgumentException("Unknown option");
        }
        if (output is null || Path.Exists(output)) throw new ArgumentException("Use --output <new> [--resume <pending.game>]");
        Directory.CreateDirectory(output); PhysicsControllerGame? result = null; string? failure = null;
        try
        {
            if (resume is not null)
            {
                var bytes = File.ReadAllBytes(resume); result = PhysicsControllerGame.FromSave(bytes);
                Equal("resume-exact", bytes, result.Save());
                Check("resume-after-old-limit-pending", result.Tick > 4096 && result.PendingCount == 1);
                for (int i = 0; i < 8; i++) Execute(result, "step");
                Equal("separate-process-resume", File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(resume)!, "expected.game")), result.Save());
                File.WriteAllBytes(Path.Combine(output, "resumed.game"), result.Save());
            }
            else result = Verify(output);
        }
        catch (Exception e) { failure = e.ToString(); Console.Error.WriteLine(failure); }
        var report = new HistoryReport(failure is null ? "passed" : "failed", failure, Environment.ProcessId,
            checks.Count, result?.Tick ?? 0, result?.HistoryStartTick ?? 0, result?.RetainedHistoryTicks ?? 0,
            result?.Save().Length ?? 0, checks.ToArray());
        File.WriteAllBytes(Path.Combine(output, "report.json"), JsonSerializer.SerializeToUtf8Bytes(report, HistoryJson.Default.HistoryReport));
        Console.WriteLine($"{report.Status}: {report.Checks} checks; Tick {report.FinalTick}; save {report.SaveBytes} bytes");
        return failure is null ? 0 : 1;
    }
    private static PhysicsControllerGame Verify(string output)
    {
        foreach (var profile in new[] { PhysicsControllerProfile.Dynamic16, PhysicsControllerProfile.Joint18 })
        {
            var game = new PhysicsControllerGame(profile, stabilized: true);
            var reference = new PhysicsControllerGame(profile, stabilized: true, history: ControllerReplayHistory.Full);
            for (int tick = 1; tick <= 129; tick++)
            {
                Execute(game, "step"); Execute(reference, "step");
                if (tick is 63 or 64 or 127 or 128 or 129)
                {
                    Equal(profile + "-numeric-" + tick, reference.NumericBytes, game.NumericBytes);
                    Equal(profile + "-roundtrip-" + tick, game.Save(), PhysicsControllerGame.FromSave(game.Save()).Save());
                }
            }
            Check(profile + "-window", game.HistoryStartTick == 64 && game.RetainedHistoryTicks == 65);
            Execute(game, "right"); Equal(profile + "-pending", game.Save(), PhysicsControllerGame.FromSave(game.Save()).Save());
            RejectHeld(profile + "-logic-failure", game, () => game.Execute(Command("step"), (_, _) => throw new DevelopmentException("fixture")));
            long sequence = game.AcceptedCommandSequence; Execute(game, "reset");
            Check(profile + "-reset", game.Tick == 0 && game.Score == 0 && game.TapeCount == 0 && game.AcceptedCommandSequence == sequence + 1);
            Equal(profile + "-reset-roundtrip", game.Save(), PhysicsControllerGame.FromSave(game.Save()).Save());
        }
        foreach (var history in new[] { ControllerReplayHistory.Recent5Seconds, ControllerReplayHistory.Recent10Seconds })
        {
            var game = new PhysicsControllerGame(PhysicsControllerProfile.Yaw17, history: history);
            for (int i = 0; i <= 2 * game.ReplayWindowTicks; i++) Execute(game, "step");
            Check(history + "-window", game.HistoryStartTick == game.ReplayWindowTicks && game.RetainedHistoryTicks == game.ReplayWindowTicks + 1);
            Equal(history + "-save", game.Save(), PhysicsControllerGame.FromSave(game.Save()).Save());
            RejectHeld(history + "-live-policy", new(PhysicsControllerProfile.Yaw17), () => _ = new PhysicsControllerGame(PhysicsControllerProfile.Yaw17).Load(game.Save()));
        }
        var full = new PhysicsControllerGame(PhysicsControllerProfile.Yaw17, history: ControllerReplayHistory.Full);
        Execute(full, "clear-target"); Execute(full, "step");
        Check("full-keeps-start", full.HistoryStartSequence == 0 && full.TapeCount == 2);
        Equal("full-canonical", full.Save(), PhysicsControllerGame.FromSave(full.Save()).Save());
        Execute(full, "reset");
        Check("full-reset-clears-history", full.TapeCount == 0 && full.History == ControllerReplayHistory.Full);
        Equal("full-reset-canonical", full.Save(), PhysicsControllerGame.FromSave(full.Save()).Save());

        var longGame = new PhysicsControllerGame(PhysicsControllerProfile.Yaw17);
        int shortLength = 0;
        for (int tick = 1; tick <= 4097; tick++)
        {
            Execute(longGame, "step"); if (tick == 129) shortLength = longGame.Save().Length;
        }
        Check("actual-old-limit-crossed", longGame.Tick == 4097);
        Check("history-bounded-after-long-run", longGame.RetainedHistoryTicks == 65 && longGame.TapeCount == 65);
        Check("save-size-independent-of-session-age", longGame.Save().Length == shortLength);
        Equal("long-roundtrip", longGame.Save(), PhysicsControllerGame.FromSave(longGame.Save()).Save());
        var scoreCorrupt = longGame.Save(); BinaryPrimitives.WriteInt64LittleEndian(scoreCorrupt.AsSpan(21), longGame.Score + 1); Rehash(scoreCorrupt);
        RejectHeld("rehashed-current-score", longGame, () => _ = longGame.Load(scoreCorrupt));
        var sequenceCorrupt = longGame.Save(); BinaryPrimitives.WriteInt64LittleEndian(sequenceCorrupt.AsSpan(29), longGame.AcceptedCommandSequence + 1); Rehash(sequenceCorrupt);
        RejectHeld("rehashed-sequence", longGame, () => _ = longGame.Load(sequenceCorrupt));
        var checkpointCorrupt = longGame.Save(); BinaryPrimitives.WriteInt64LittleEndian(checkpointCorrupt.AsSpan(65), longGame.HistoryStartTick + 1); Rehash(checkpointCorrupt);
        RejectHeld("rehashed-latest-checkpoint", longGame, () => _ = longGame.Load(checkpointCorrupt));
        var versionCorrupt = longGame.Save(); "PHYCGM20"u8.CopyTo(versionCorrupt); BinaryPrimitives.WriteInt32LittleEndian(versionCorrupt.AsSpan(8), 20); Rehash(versionCorrupt);
        RejectHeld("old-codec-refused", longGame, () => _ = longGame.Load(versionCorrupt));

        longGame.Execute(PhysicsControllerGame.YawTargetCommand(new(new Engine.Physics.PhysicsQuaternion(0, ControllerScene.S, 0, ControllerScene.S).NormalizeForFixture(), 64)), Add);
        File.WriteAllBytes(Path.Combine(output, "pending.game"), longGame.Save());
        var expected = (PhysicsControllerGame)longGame.Fork(); for (int i = 0; i < 8; i++) Execute(expected, "step");
        File.WriteAllBytes(Path.Combine(output, "expected.game"), expected.Save());
        Equal("pending-long-save", longGame.Save(), PhysicsControllerGame.FromSave(longGame.Save()).Save());

        const string source = "public static class ReloadGameplay { public static long Step(long s,long d)=>checked(s+d); }";
        var host = new DevelopmentOwner(new PhysicsControllerGame(PhysicsControllerProfile.Yaw17), source);
        for (int i = 0; i < 129; i++) host = host.Prepare(Command("step"), Add);
        Check("actual-host-rebased", host.Control.Version == 2 && host.Control.Branches.Single().Commands.Length == 1);
        host = host.PrepareCode(source.Replace("s+d", "s+2*d", StringComparison.Ordinal));
        host = host.Prepare(Command("step"), (s, d) => checked(s + 2 * d));
        var hostBytes = host.Save();
        Equal("host-method-boundary-external-replay", hostBytes,
            DevelopmentOwner.Load(hostBytes, new PhysicsControllerGame(PhysicsControllerProfile.Yaw17), (s, d) => checked(s + 2 * d)).Save());
        Equal("host-method-boundary-cached-replay", hostBytes, host.Prepare(Command("replay"), (s, d) => checked(s + 2 * d)).Save());
        return longGame;
    }
    private static Engine.Physics.PhysicsQuaternion NormalizeForFixture(this Engine.Physics.PhysicsQuaternion value)
    { if (!value.TryNormalize(out var normalized)) throw new InvalidOperationException(); return normalized.Canonicalize(); }
}
