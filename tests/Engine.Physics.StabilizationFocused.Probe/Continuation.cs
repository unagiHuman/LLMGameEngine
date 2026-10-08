using System.Runtime.InteropServices;
using System.Text.Json;

namespace Engine.Physics.StabilizationFocused.Probe;

internal static class Continuation
{
    internal static void Produce()
    {
        foreach (string id in new[] { "D", "J" }) Program.Run("resume-producer-" + id, () => ProduceLane(id));
    }
    private static void ProduceLane(string id)
    {
        const uint seed = 1; string dir = Path.Combine(Program.Output, "resume-" + id);
        var lane = new Lane(id, seed);
        using (var prefix = new Trace(Path.Combine(dir, "prefix")))
            for (int tick = 1; tick <= 64; tick++)
            {
                var r = lane.Step(dir); prefix.Add(id, seed, lane.Save(), lane.World, r.Dynamics, r.Hits);
                Program.Check($"resume-{id}-prefix-{tick}-clock", lane.Tick == tick);
            }
        lane.Prepare(); byte[] input = lane.Save();
        Directory.CreateDirectory(dir); File.WriteAllBytes(Path.Combine(dir, "pending.bin"), input);
        Program.Check("resume-" + id + "-pending64", lane.Tick == 64 && lane.Pending);
        var replay = Lane.Load(id, seed, input);
        string expected = Path.Combine(dir, "expected"), local = Path.Combine(dir, "local");
        Run128(lane, expected); Run128(replay, local);
        Trace.Compare("resume-" + id + "-same-PID-full", expected, local);
        var receipt = Make("producer", id, null, input, lane);
        Program.WriteJson(Path.Combine(dir, "producer.json"), receipt, ProbeJson.Default.Receipt);
    }
    internal static void Consume(string inputPath)
    {
        byte[] input = File.ReadAllBytes(inputPath); string parent = Path.GetDirectoryName(inputPath)!;
        string receiptPath = Path.Combine(parent, "producer.json"); byte[] receiptBytes = File.ReadAllBytes(receiptPath);
        var receipt = JsonSerializer.Deserialize(receiptBytes, ProbeJson.Default.Receipt)
            ?? throw new InvalidDataException("Missing receipt.");
        Program.Check("consumer-producer-binding", receipt.SchemaVersion == 1 && receipt.Mode == "producer" && receipt.Phase == "pending64"
            && (receipt.Lane is "D" or "J") && receipt.StartTick == 64 && receipt.EndTick == 192 && receipt.Ticks == 128
            && receipt.ProcessId > 0 && receipt.ProcessId != Environment.ProcessId
            && (receipt.Runtime is "CoreCLR" or "NativeAOT") && receipt.Architecture == "X64"
            && receipt.InputSha256 == Program.Hash(input) && receipt.Contract == Program.Contract && receipt.ExecutionContract == Program.Execution);
        // Accepted main producer is required, rather than inheriting a partial
        // receipt from a producer whose other fixtures failed.
        string root = Directory.GetParent(parent)!.FullName;
        string reportPath = Path.Combine(root, "report.json"); byte[] reportBytes = File.ReadAllBytes(reportPath);
        var report = JsonSerializer.Deserialize(reportBytes, ProbeJson.Default.Report)
            ?? throw new InvalidDataException("Missing main producer report.");
        Program.Check("consumer-main-producer-passed", report.Status == "passed" && report.Mode == "producer"
            && report.ProcessId == receipt.ProcessId && report.Runtime == receipt.Runtime && report.Failures.Length == 0
            && report.Checks.All(c => c.Passed) && report.Contract == Program.Contract && report.ExecutionContract == Program.Execution
            && (report.SelectedCase is null or "resume") && !report.FormalAcceptance && !report.G5Certificate);
        Program.Check("consumer-producer-final-binding", receipt.FinalSha256 == Program.Hash(File.ReadAllBytes(Path.Combine(parent, "expected", "final.bin"))));
        byte[][] pins = Trace.RawFiles.Select(f => File.ReadAllBytes(Path.Combine(parent, "expected", f))).ToArray();
        var lane = Lane.Load(receipt.Lane, 1, input);
        Program.Check("consumer-public-loaded-pending64", lane.Tick == 64 && lane.Pending);
        Run128(lane, Program.Output);
        Trace.Compare("consumer-128-full", Path.Combine(parent, "expected"), Program.Output);
        for (int i = 0; i < Trace.RawFiles.Length; i++) Program.Equal("consumer-parent-held-" + Trace.RawFiles[i], pins[i], File.ReadAllBytes(Path.Combine(parent, "expected", Trace.RawFiles[i])));
        Program.Equal("consumer-input-held", input, File.ReadAllBytes(inputPath));
        Program.Equal("consumer-producer-receipt-held", receiptBytes, File.ReadAllBytes(receiptPath));
        Program.Equal("consumer-producer-report-held", reportBytes, File.ReadAllBytes(reportPath));
        Program.WriteJson(Path.Combine(Program.Output, "consumer.json"), Make("consumer", receipt.Lane, receipt.ProcessId, input, lane), ProbeJson.Default.Receipt);
    }
    private static void Run128(Lane lane, string dir)
    {
        long start = lane.Tick; using var trace = new Trace(dir);
        for (int step = 1; step <= 128; step++)
        {
            var r = lane.Step(dir); var world = lane.World;
            trace.Add(lane.Id, lane.Seed, lane.Save(), world, r.Dynamics, r.Hits);
            Program.Check($"{Path.GetRelativePath(Program.Output, dir).Replace('\\', '/')}-{step}-consecutive-tick", lane.Tick == start + step && !lane.Pending && world.StabilizationV19Enabled);
        }
        Program.Check(Path.GetRelativePath(Program.Output, dir).Replace('\\', '/') + "-exact128", lane.Tick == start + 128);
    }
    private static Receipt Make(string mode, string id, int? producerPid, byte[] input, Lane lane)
        => new(1, mode, id, "pending64", Environment.ProcessId, Program.Runtime, RuntimeInformation.ProcessArchitecture.ToString(), producerPid,
            64, lane.Tick, 128, Program.Hash(input), Program.Hash(lane.Save()), Program.Contract, Program.Execution);
}
