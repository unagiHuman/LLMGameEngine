using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Gameplay.Development;

namespace Engine.DebugConsole;

internal sealed record DevelopmentConfiguration(string Root, string Dotnet, string Project, string Runtime,
    string Input, string Shaders, string DevelopmentShaders, string Output, string SourceRevision, bool Cpu);
internal sealed record DevelopmentExchange(int Sequence, string Action, long Started, long Completed, long Frequency,
    string RequestFile, string ReplyFile, string Status, string BeforeStateSha256, string AfterStateSha256);
internal sealed record DevelopmentLaunch(int ProcessId,string RunId,int RunnerGeneration,string Launcher,string LauncherSha256,string Runner,string BuildHash,string SourceScopeSha256,string GoalCompiledSourceSha256,string? SnapshotPath,string RestoreMode);
internal sealed record DevelopmentProcessObservation(int ProcessId,long Started,long Completed,long Frequency,bool Exited,int? ExitCode,string? StateSha256,string Operation);

/// <summary>The child owns Simulation and GPU. Only a complete validated reply becomes the accepted pair.</summary>
internal sealed class DevelopmentClient : IDisposable
{
    private readonly Process child;
    private readonly Task<string> stderr;
    private readonly Stream replies;
    private readonly string output, launcher, launcherHash, buildHash, sourceHash;
    private readonly BuildFile[] files;
    private readonly bool cpu;
    private readonly string expectedRuntime, expectedRevision, expectedGoalHash;
    private int sequence, inFlight;
    private readonly long launchStarted;
    private bool disconnected, disposed;
    internal string RunId { get; }
    internal int Generation { get; }
    internal int ProcessId => child.Id;
    internal bool Exited => child.HasExited;
    internal DevReply Accepted { get; private set; } = null!;
    internal List<DevelopmentExchange> Exchanges { get; } = [];
    internal string RunnerOutput { get; }
    private DevelopmentClient(DevelopmentConfiguration config, string runner, string scopeHash, string goalHash, int generation,
        string runId, string output, string? snapshot, string restoreMode, string? transportControl)
    {
        this.output = output; cpu = config.Cpu; sourceHash = scopeHash; RunId = runId; Generation = generation;
        expectedRuntime=config.Runtime;expectedRevision=config.SourceRevision;expectedGoalHash=goalHash;
        GameFormat.NewDirectory(output); RunnerOutput = Path.Combine(output, "runner");
        bool core = config.Runtime == "CoreCLR";
        launcher = core ? config.Dotnet : runner; launcherHash = GameFormat.Hash(File.ReadAllBytes(launcher));
        files = Directory.EnumerateFiles(Path.GetDirectoryName(runner)!).Where(p => new[] {".exe", ".dll", ".json"}.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal).Select(p => new BuildFile(Path.GetFileName(p), GameFormat.Hash(File.ReadAllBytes(p)), new FileInfo(p).Length)).ToArray();
        buildHash = GameFormat.Hash(string.Join("\n", files.Select(f => f.Path + "=" + f.Sha256)));
        var start = new ProcessStartInfo(launcher) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        if (core) start.ArgumentList.Add(runner);
        foreach (string value in new[] {"--serve-development", "--run-id", RunId, "--generation", generation.ToString(System.Globalization.CultureInfo.InvariantCulture), "--input", config.Input,
            "--output", RunnerOutput, "--source-revision", config.SourceRevision, "--source-scope-sha", scopeHash, "--shaders", config.Shaders, "--development-shaders", config.DevelopmentShaders}) start.ArgumentList.Add(value);
        if (cpu) start.ArgumentList.Add("--cpu");
        if (snapshot is not null) foreach (string value in new[] {"--snapshot", snapshot, "--restore-mode", restoreMode}) start.ArgumentList.Add(value);
        if(transportControl is not null){start.ArgumentList.Add("--development-transport-control");start.ArgumentList.Add(transportControl);}
        start.Environment["DOTNET_MODIFIABLE_ASSEMBLIES"] = "debug";
        launchStarted=Stopwatch.GetTimestamp();child = Process.Start(start) ?? throw new GameException("DEV_CONSOLE_START"); stderr = child.StandardError.ReadToEndAsync(); replies = new BufferedStream(child.StandardOutput.BaseStream, 65536);
        File.WriteAllText(Path.Combine(output,"launch.json"),JsonSerializer.Serialize(new DevelopmentLaunch(child.Id,runId,generation,launcher,launcherHash,runner,buildHash,scopeHash,goalHash,snapshot,restoreMode),DevelopmentConsoleJson.Default.DevelopmentLaunch)+"\n",DevelopmentFormat.Utf8);
    }
    internal static async Task<DevelopmentClient> Start(DevelopmentConfiguration config, string runner, string scopeHash, string goalHash,
        int generation, string runId, string output, string? snapshot = null, string restoreMode = "exact")
        => await StartControl(config,runner,scopeHash,goalHash,generation,runId,output,snapshot,restoreMode,null);
    internal static async Task<DevelopmentClient> StartControl(DevelopmentConfiguration config,string runner,string scopeHash,string goalHash,int generation,string runId,string output,string? snapshot,string restoreMode,string? control)
    {
        var client = new DevelopmentClient(config, runner, scopeHash, goalHash, generation, runId, output, snapshot, restoreMode,control);
        try { client.Accepted = await client.Read(0, true);client.ObserveProcess("ready-observation.json",client.launchStarted,"ready"); return client; } catch(Exception error) { File.WriteAllText(Path.Combine(output,"startup-failure.log"),error.ToString(),DevelopmentFormat.Utf8);client.Dispose(); throw; }
    }
    internal async Task<DevReply> Request(string action, DevDataTransaction? transaction = null, string? undo = null,
        DevMethodCandidate? method = null, DevAssetCandidate? asset = null, int? ticks = null)
    {
        if (disconnected || child.HasExited) throw new GameException("DEV_CONSOLE_DISCONNECTED");
        if (Interlocked.CompareExchange(ref inFlight, 1, 0) != 0) throw new GameException("DEV_CONSOLE_BUSY");
        try
        {
            int next = checked(++sequence); var request = new DevRequest(1, next, RunId, Generation, action, transaction, undo, method, asset, ticks);
            string json = JsonSerializer.Serialize(request, DevelopmentJson.Default.DevRequest);
            byte[] bytes = DevelopmentFormat.Utf8.GetBytes(json + "\n"); if (bytes.Length > DevelopmentFormat.MaximumBytes) throw new GameException("DEV_CONSOLE_REQUEST_SIZE");
            string requestName = "request-" + next.ToString("D6", System.Globalization.CultureInfo.InvariantCulture) + ".json";
            File.WriteAllBytes(Path.Combine(output, requestName), bytes); string before = Accepted.StateSha256; long started = Stopwatch.GetTimestamp();
            await child.StandardInput.BaseStream.WriteAsync(bytes); await child.StandardInput.BaseStream.FlushAsync();
            var reply = await Read(next, false); long completed = Stopwatch.GetTimestamp();
            Exchanges.Add(new(next, action, started, completed, Stopwatch.Frequency, requestName, "reply-" + next.ToString("D6", System.Globalization.CultureInfo.InvariantCulture) + ".json", reply.Status, before, reply.StateSha256));
            File.WriteAllText(Path.Combine(output, "exchanges.json"), JsonSerializer.Serialize(Exchanges.ToArray(), DevelopmentConsoleJson.Default.DevelopmentExchangeArray) + "\n", DevelopmentFormat.Utf8);
            Accepted = reply; return reply;
        }
        catch { disconnected = true; Kill(); throw; }
        finally { Volatile.Write(ref inFlight, 0); }
    }
    private async Task<DevReply> Read(int expected, bool ready)
    {
        byte[] bytes = await ReadLine(replies,Path.Combine(output,"reply-"+expected.ToString("D6",System.Globalization.CultureInfo.InvariantCulture)+".failed.raw")).WaitAsync(TimeSpan.FromSeconds(30));
        string name = "reply-" + expected.ToString("D6", System.Globalization.CultureInfo.InvariantCulture) + ".json"; File.WriteAllBytes(Path.Combine(output, name), [..bytes, (byte)'\n']);
        var reply = DevelopmentFormat.Parse(bytes, DevelopmentJson.Default.DevReply);
        Validate(reply, expected, ready); return reply;
    }
    internal static Task<byte[]> ReadLine(Stream stream,string? failedRaw=null) => Task.Run(() =>
    {
        using var data = new MemoryStream();
        try { while (true)
        {
            int value = stream.ReadByte(); if (value < 0) throw new GameException(data.Length == 0 ? "DEV_CONSOLE_EOF" : "DEV_CONSOLE_PARTIAL_EOF");
            if (value == '\n') return data.ToArray(); if (data.Length >= DevelopmentFormat.MaximumBytes) throw new GameException("DEV_CONSOLE_REPLY_SIZE"); data.WriteByte((byte)value);
        } }
        catch { if(failedRaw is not null)File.WriteAllBytes(failedRaw,data.ToArray());throw; }
    });
    private void Validate(DevReply reply, int expected, bool ready)
    {
        if (reply.SchemaVersion != 1 || reply.Sequence != expected || reply.RunId != RunId || reply.RunnerGeneration != Generation || reply.ProcessId != child.Id ||
            reply.Status != (ready ? "ready" : reply.Status) || !ready && reply.Status is not ("ok" or "rejected") || reply.BuildIdentity.ProcessId != child.Id ||
            reply.BuildIdentity.BuildHash != buildHash || reply.BuildIdentity.HostSha256 != launcherHash || !string.Equals(reply.BuildIdentity.HostPath, launcher, StringComparison.OrdinalIgnoreCase) ||
            !reply.BuildIdentity.ApplicationFiles.SequenceEqual(files) || reply.SourceIdentity.SourceScopeSha256 != sourceHash) throw new GameException("DEV_CONSOLE_BINDING");
        if(reply.BuildIdentity.Runtime!=expectedRuntime||reply.BuildIdentity.Architecture!="X64"||reply.BuildIdentity.Framework!=".NET 10.0.12"||reply.SourceIdentity.SourceRevision!=expectedRevision||reply.SourceIdentity.GoalCompiledSourceSha256!=expectedGoalHash||reply.SourceIdentity.GoalSourceFiles is not{Length:1}||GameFormat.Hash(File.ReadAllBytes(reply.SourceIdentity.GoalSourceFiles[0]))!=expectedGoalHash)throw new GameException("DEV_CONSOLE_SOURCE_BUILD_IDENTITY");
        var sealedState = DevelopmentFormat.Seal(reply.Snapshot.State);
        if (sealedState != reply.Snapshot || reply.StateSha256 != sealedState.StateSha256 || reply.CanonicalState != DevelopmentFormat.Canonical(reply.Snapshot.State)) throw new GameException("DEV_CONSOLE_STATE");
        // Record equality includes the same State reference, so compare envelope hashes explicitly as well.
        if (reply.Snapshot.StateSha256 != sealedState.StateSha256 || reply.Snapshot.ContentSha256 != sealedState.ContentSha256) throw new GameException("DEV_CONSOLE_SNAPSHOT");
        if (reply.Capabilities.ActualGpuFrame != !cpu || reply.Capabilities.AssetReload != !cpu) throw new GameException("DEV_CONSOLE_CAPABILITY");
        if (cpu) { if (reply.Frame is not null) throw new GameException("DEV_CONSOLE_CPU_FRAME"); return; }
        var frame = reply.Frame ?? throw new GameException("DEV_CONSOLE_FRAME_MISSING");
        DevelopmentServer.ValidateFrame(frame, new(RunId, Generation, child.Id, frame.Key.RequestSequence, frame.Key.FrameSequence, reply.BuildIdentity, reply.SourceIdentity), reply.Snapshot);
        ValidatePlanesAndSource(frame);
        if (frame.Key.RequestSequence > expected || frame.Key.RequestSequence < 0) throw new GameException("DEV_CONSOLE_FRAME_SEQUENCE");
        if (Accepted is not null && Accepted.Frame is not null)
        {
            bool held = reply.StateSha256 == Accepted.StateSha256;
            if (held ? JsonSerializer.Serialize(frame, DevelopmentJson.Default.DevFrameBundle) != JsonSerializer.Serialize(Accepted.Frame, DevelopmentJson.Default.DevFrameBundle) :
                frame.Key.FrameSequence != Accepted.Frame.Key.FrameSequence + 1 || frame.Key.RequestSequence != expected) throw new GameException("DEV_CONSOLE_FRAME_PAIR");
        }
    }
    internal void ValidateControl(DevReply candidate)=>Validate(candidate,Accepted.Sequence,false);
    internal static void ValidatePlanesAndSource(DevFrameBundle frame)
    {
        byte[] depth = Convert.FromBase64String(frame.DepthFloat32LittleEndianBase64), ids = Convert.FromBase64String(frame.ObjectIdsUInt32LittleEndianBase64);
        var valid = frame.Objects.Select(o => o.ObjectId).ToHashSet(); if (valid.Count != frame.Objects.Length || valid.Contains(0)) throw new GameException("DEV_CONSOLE_OBJECTS");
        for (int offset = 0; offset < depth.Length; offset += 4)
        {
            float value = BinaryPrimitives.ReadSingleLittleEndian(depth.AsSpan(offset)); uint id = BinaryPrimitives.ReadUInt32LittleEndian(ids.AsSpan(offset));
            if (!float.IsFinite(value) || value < 0 || value > 1 || id != 0 && !valid.Contains(id)) throw new GameException("DEV_CONSOLE_PLANES");
        }
        foreach (var item in frame.Objects)
        {
            byte[] source = File.ReadAllBytes(item.SourcePath); if (source.Length > 1024 * 1024 || GameFormat.Hash(source) != item.SourceSha256) throw new GameException("DEV_CONSOLE_SOURCE_HASH");
            string[] lines = DevelopmentFormat.Utf8.GetString(source).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            if (item.SourceLine < 1 || item.SourceLine > lines.Length || string.Join("\n", lines.Skip(item.SourceLine - 1).Take(5)) != item.SourceSnippet) throw new GameException("DEV_CONSOLE_SOURCE_SPAN");
            using var provenance = JsonDocument.Parse(item.FieldProvenanceJson); if (provenance.RootElement.GetProperty("snapshotSha256").GetString() != frame.Key.FullStateSha256) throw new GameException("DEV_CONSOLE_FIELD_PROVENANCE");
        }
    }
    internal void Capture(string directory)
    {
        GameFormat.NewDirectory(directory); var reply = Accepted;
        DevelopmentFormat.WriteSnapshot(Path.Combine(directory, "snapshot.json"), reply.Snapshot);
        File.WriteAllText(Path.Combine(directory, "reply.json"), JsonSerializer.Serialize(reply, DevelopmentJson.Default.DevReply) + "\n", DevelopmentFormat.Utf8);
        if (reply.Frame is not null)
        {
            File.WriteAllText(Path.Combine(directory, "bundle.json"), JsonSerializer.Serialize(reply.Frame, DevelopmentJson.Default.DevFrameBundle) + "\n", DevelopmentFormat.Utf8);
            File.WriteAllBytes(Path.Combine(directory, "color.rgba"), Convert.FromBase64String(reply.Frame.ColorRgbaBase64));
            File.WriteAllBytes(Path.Combine(directory, "depth.f32"), Convert.FromBase64String(reply.Frame.DepthFloat32LittleEndianBase64));
            File.WriteAllBytes(Path.Combine(directory, "object-ids.u32"), Convert.FromBase64String(reply.Frame.ObjectIdsUInt32LittleEndianBase64));
        }
    }
    internal void Kill() { disconnected = true; if (!child.HasExited) { child.Kill(true); if (!child.WaitForExit(5000)) throw new GameException("DEV_CONSOLE_KILL_TIMEOUT"); } }
    private void ObserveProcess(string file,long started,string operation)=>File.WriteAllText(Path.Combine(output,file),JsonSerializer.Serialize(new DevelopmentProcessObservation(child.Id,started,Stopwatch.GetTimestamp(),Stopwatch.Frequency,child.HasExited,child.HasExited?child.ExitCode:null,Accepted?.StateSha256,operation),DevelopmentConsoleJson.Default.DevelopmentProcessObservation)+"\n",DevelopmentFormat.Utf8);
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        try
        {
            long shutdownStarted=Stopwatch.GetTimestamp();
            if(!disconnected&&!child.HasExited&&Accepted is not null)
            {
                try{if(Accepted.Snapshot.State.RunMode!="stopped")Request("exit").GetAwaiter().GetResult();if(!child.WaitForExit(5000))Kill();}
                catch{Kill();}
            }
            else Kill();
            File.WriteAllText(Path.Combine(output, "runner.stderr.log"), stderr.GetAwaiter().GetResult(), DevelopmentFormat.Utf8);
            ObserveProcess("shutdown.json",shutdownStarted,disconnected?"kill or disconnected":"graceful exit");
        }
        finally { replies.Dispose(); child.Dispose(); }
    }
}
