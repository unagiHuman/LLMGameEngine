using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace Samples.LearningWalk;

internal static class Program
{
    public static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        Console.InputEncoding = new UTF8Encoding(false);
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args.Length == 0 || args is ["--serve"]) return Serve();
        if (args is ["--verify", "--output", var output]) return Verify(output);
        Console.Error.WriteLine("Use --serve (default), or --verify --output <new-directory>.");
        return 2;
    }

    private static int Serve()
    {
        var protocol = new LearningProtocol(new LearningEnvironment());
        while (Console.ReadLine() is { } line)
        {
            try
            {
                var response = protocol.Dispatch(line);
                Console.WriteLine(JsonSerializer.Serialize(response, LearningJson.Default.ProtocolResponse));
                Console.Out.Flush();
                if (protocol.Closed) return 0;
            }
            catch (Exception error)
            {
                // Unexpected engine failures are fatal rather than pretending a candidate was accepted.
                Console.Error.WriteLine(error);
                Console.WriteLine(JsonSerializer.Serialize(protocol.Response(false,
                    new("ENGINE_FAILURE", "Physics execution failed; this host must be restarted.")), LearningJson.Default.ProtocolResponse));
                Console.Out.Flush();
                return 1;
            }
        }
        return 0;
    }

    private static int Verify(string output)
    {
        output = Path.GetFullPath(output);
        if (Directory.Exists(output) || File.Exists(output))
        {
            Console.Error.WriteLine("Verification output must be a new directory.");
            return 2;
        }
        Directory.CreateDirectory(output);
        var checks = new List<VerificationCheck>();
        string? failure = null;
        try { LearningChecks.Run(output, checks); }
        catch (Exception error) { failure = error.ToString(); Console.Error.WriteLine(error); }
        var report = new VerificationReport(failure is null ? "passed" : "failed", LearningEnvironment.Contract,
            RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", checks.ToArray(), failure,
            "CPU-only two fixed Japanese instructions, deterministic small seed-derived pre-roll, discrete recorded actions, fixed floor, finite horizon, complete PHYWALK1 restore/replay. No model training, general language competence, high-throughput parallel worlds, GPU, Console, or engine capability certification.");
        string json = JsonSerializer.Serialize(report, LearningJson.Default.VerificationReport);
        File.WriteAllText(Path.Combine(output, "report.json"), json + "\n", new UTF8Encoding(false));
        Console.WriteLine(json);
        return failure is null ? 0 : 1;
    }
}
