using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Engine.Reload.CoreClr;

namespace Engine.SkeletonDevelopment;

// The sole entry point in this SDK tool. Before a claim, it never loads a
// game assembly or reads the game's source, and it has no rendering services.
internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    private static int Main(string[] args)
    {
        if (args is ["--launch-prepared-host", var config, var deps, var pipeName, var proof, var wait])
            return PreparedProcess.Launch(config, deps, pipeName, proof, wait);
        if (args is not ["--prepare-host", var endpoint, var key, var seconds] ||
            !int.TryParse(seconds, out int lifetime) || lifetime is < 1 or > 300)
        {
            Console.Error.WriteLine("This CoreCLR-only component is loaded by the skeleton development host.");
            return 1;
        }

        using var expiry = new CancellationTokenSource(TimeSpan.FromSeconds(lifetime));
        try
        {
            // Reserve the endpoint before doing any warm-up. Two prepares for
            // the same game cannot start competing idle processes.
            using var pipe = new NamedPipeServerStream(endpoint, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
            var runtime = RuntimeEnvironment.GetRuntimeDirectory();
            var references = new[] { typeof(object).Assembly.Location, Path.Combine(runtime, "System.Runtime.dll") };
            // Exercise the actual parse, emit, and baseline path using SDK-owned
            // source. The temporary collectible assembly is disposed before ready.
            using (var warm = new DevelopmentDelta("Engine.SkeletonDevelopment.Warmup",
                new Dictionary<string, string> { ["Warmup.cs"] = "internal static class Warmup { internal static int Value() => 1; }" },
                references)) { }
            var connection = pipe.WaitForConnectionAsync(expiry.Token);
            Console.WriteLine($"GAME_DEV_PREPARED_HOST_READY {Environment.ProcessId}");
            var claim = WaitForClaim(pipe, connection, key, expiry.Token).GetAwaiter().GetResult();
            pipe.Dispose();
            return claim is null ? 0 : RunGame(claim);
        }
        catch (OperationCanceledException) when (expiry.IsCancellationRequested) { return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static async Task<Claim?> WaitForClaim(NamedPipeServerStream pipe, Task connection, string key, CancellationToken expiry)
    {
        while (true)
        {
            await connection.ConfigureAwait(false);
            Claim? claim = null;
            try
            {
                using var request = CancellationTokenSource.CreateLinkedTokenSource(expiry);
                request.CancelAfter(TimeSpan.FromSeconds(2));
                using var reader = new StreamReader(pipe, leaveOpen: true);
                using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
                var line = await reader.ReadLineAsync(request.Token).ConfigureAwait(false);
                if (line == "stop") { writer.WriteLine("stopped"); await AwaitReaderClose(reader, request.Token).ConfigureAwait(false); return null; }
                if (line == "probe") writer.WriteLine("ready");
                else if (line == "status")
                {
                    using var self = Process.GetCurrentProcess();
                    writer.WriteLine(JsonSerializer.Serialize(new
                    {
                        pid = self.Id,
                        cpuMs = self.TotalProcessorTime.TotalMilliseconds,
                        workingSetBytes = self.WorkingSet64,
                        privateBytes = self.PrivateMemorySize64
                    }, JsonOptions));
                }
                else
                {
                    var candidate = line is null ? null : JsonSerializer.Deserialize<Claim>(line, JsonOptions);
                    if (candidate is not null && candidate.Key == key && candidate.Environment is not null &&
                        candidate.Arguments is { Length: 6 } && candidate.Arguments[0] == "--dev-host" &&
                        Path.IsPathFullyQualified(candidate.AssemblyPath) && Path.IsPathFullyQualified(candidate.Arguments[3]))
                    {
                        using var self = Process.GetCurrentProcess();
                        writer.WriteLine(JsonSerializer.Serialize(new { pid = self.Id, startTicks = self.StartTime.ToUniversalTime().Ticks }, JsonOptions));
                        if (await reader.ReadLineAsync(request.Token).ConfigureAwait(false) == "go")
                        {
                            writer.WriteLine("claimed");
                            claim = candidate;
                        }
                    }
                    else if (line is not null) writer.WriteLine("miss");
                }
                // Windows discards unread bytes when the server disconnects a
                // named pipe. Let the client read the reply and close its end.
                if (line is not null) await AwaitReaderClose(reader, request.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or JsonException ||
                error is OperationCanceledException && !expiry.IsCancellationRequested) { claim = null; }
            finally { pipe.Disconnect(); }
            if (claim is not null) return claim;
            connection = pipe.WaitForConnectionAsync(expiry);
        }
    }

    private static async Task AwaitReaderClose(StreamReader reader, CancellationToken cancellation)
    {
        try { _ = await reader.ReadLineAsync(cancellation).ConfigureAwait(false); }
        catch (Exception error) when (error is IOException or OperationCanceledException) { }
    }

    private static int RunGame(Claim claim)
    {
        var control = claim.Arguments[3];
        using var log = OpenLog(Path.Combine(control, "prepared.stdout"));
        using var error = OpenLog(Path.Combine(control, "prepared.stderr"));
        Console.SetOut(log);
        Console.SetError(error);
        try
        {
            using var supervisor = Process.GetProcessById(claim.Parent);
            if (supervisor.StartTime.ToUniversalTime().Ticks != claim.ParentStartTicks || supervisor.HasExited)
                return 1;
            _ = supervisor.WaitForExitAsync().ContinueWith(_ => Environment.Exit(1),
                CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);

            foreach (var (name, value) in claim.Environment)
                Environment.SetEnvironmentVariable(name, value);

            if (claim.Environment.TryGetValue("SKELETON_DEV_STARTUP_INPUTS", out var gate) && gate is not null)
            {
                var start = Stopwatch.StartNew();
                while (!File.Exists(gate))
                {
                    if (start.Elapsed >= TimeSpan.FromSeconds(30)) return 1;
                    Thread.Sleep(5);
                }
            }

            var product = Path.GetDirectoryName(claim.AssemblyPath)!;
            Directory.SetCurrentDirectory(product);
            AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", product + Path.DirectorySeparatorChar);
            var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Where(path => StringComparer.OrdinalIgnoreCase.Equals(Path.GetDirectoryName(path),
                    Path.TrimEndingDirectorySeparator(RuntimeEnvironment.GetRuntimeDirectory())));
            AppContext.SetData("TRUSTED_PLATFORM_ASSEMBLIES", string.Join(Path.PathSeparator, platform));
            var resolver = new AssemblyDependencyResolver(claim.AssemblyPath);
            var context = AssemblyLoadContext.Default;
            context.Resolving += (_, name) => resolver.ResolveAssemblyToPath(name) is { } path ? context.LoadFromAssemblyPath(path) : null;
            context.ResolvingUnmanagedDll += (_, name) => resolver.ResolveUnmanagedDllToPath(name) is { } path ? NativeLibrary.Load(path) : 0;
            var entry = context.LoadFromAssemblyPath(claim.AssemblyPath).EntryPoint
                ?? throw new InvalidOperationException("GAME_DEV_PREPARED_HOST_ENTRY");
            File.WriteAllText(Path.Combine(control, "prepared.attached"), "attached");
            return entry.Invoke(null, [claim.Arguments]) is int exitCode ? exitCode : Environment.ExitCode;
        }
        catch (Exception failure)
        {
            Console.Error.WriteLine(failure);
            return 1;
        }
    }

    private static StreamWriter OpenLog(string path)
        => new(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { AutoFlush = true };

    private sealed record Claim(string Key, string AssemblyPath, string[] Arguments, int Parent, long ParentStartTicks,
        Dictionary<string, string?> Environment);
}
