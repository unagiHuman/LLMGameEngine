using System.Diagnostics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.PipelineProbe;
using Engine.Rendering.Vulkan;

namespace Samples.LanternTrail.Windows;

// Only the owner thread touches GPU objects. The transport worker renews bounded work leases.
internal sealed class TrailGpuView : IDisposable
{
    private readonly Process child;
    private readonly Task<string> stderr;
    private readonly string output;
    private readonly object wire = new();
    private readonly CancellationTokenSource heartbeatStop = new();
    private Task? heartbeat;
    private ShowcaseWork? work, leased;
    private Exception? transportFailure;
    private ForwardRenderer? active;
    private readonly List<ForwardRenderer> deferred = [];
    private readonly List<string> retirementOrder = [];
    private long sequence;
    private bool disposed;
    private readonly TimeSpan replyTimeout;
    internal readonly List<ForwardNativeResources> Producers = [];
    internal readonly List<SharedGpuProducerObservation> Sharing = [];
    internal SharedGpuResources? Consumer { get; private set; }
    internal SharedGpuPresentObservation? Presented { get; private set; }
    internal ShowcaseWindowInfo Window { get; private set; } = null!;
    internal Guid ConnectionId { get; private set; }
    internal string ConnectionState => transportFailure is not null || disposed ? "disconnected" : Volatile.Read(ref work) is not null ? "preparing" : "connected";
    internal int ConsumerProcessId => child.Id;
    internal bool ConsumerExited => child.HasExited;
    internal long Heartbeats { get; private set; }
    internal int Replacements { get; private set; }
    internal long OrdinaryFrames { get; private set; }
    internal ulong OrdinaryMappedBytes { get; private set; }
    internal long OrdinaryCopyCount { get; private set; }
    internal long ConsumerImageBytes { get; private set; }
    internal ForwardNativeResources Resources => active!.Resources();
    internal TrailGpuView(byte[] package, ForwardFrameInput input, string output, TimeSpan? replyTimeout = null)
    {
        this.output = output; this.replyTimeout = replyTimeout ?? TimeSpan.FromSeconds(45); Directory.CreateDirectory(output);
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        if (string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "dotnet", StringComparison.OrdinalIgnoreCase)) start.ArgumentList.Add(typeof(TrailGpuView).Assembly.Location);
        start.ArgumentList.Add("--consumer"); start.ArgumentList.Add(output);
        child = Process.Start(start) ?? throw new IOException("GPU_VIEW_START"); stderr = child.StandardError.ReadToEndAsync();
        try { Replace(package, input); heartbeat = Task.Run(KeepAliveLoop); }
        catch { Dispose(); throw; }
    }
    internal IDisposable Work(string kind, bool immediate = true)
    {
        if (Volatile.Read(ref work) is not null) return new Scope(() => { });
        var current = new ShowcaseWork(Guid.NewGuid(), kind);
        lock (wire)
        {
            CheckTransport(); Volatile.Write(ref work, current);
            if (immediate)
            {
                try { Pulse(current); }
                catch (Exception e) when (ProtocolFailure(e)) { Volatile.Write(ref work, null); Disconnect(e); }
            }
        }
        return new Scope(() =>
        {
            lock (wire)
            {
                try
                {
                    CheckTransport();
                    if (leased?.Id == current.Id) { Write(new("work-end") { Work = current }); Require(Read(), "working"); leased = null; }
                }
                catch (Exception e) when (ProtocolFailure(e)) { Disconnect(e); }
                finally { Volatile.Write(ref work, null); }
            }
        });
    }
    private void KeepAliveLoop()
    {
        try
        {
            while (!heartbeatStop.Token.WaitHandle.WaitOne(1000))
                lock (wire) { if (Volatile.Read(ref work) is { } current) Pulse(current); }
        }
        catch (Exception e) { Volatile.Write(ref transportFailure, e); }
    }
    private void Pulse(ShowcaseWork current)
    {
        Write(new(leased is null ? "work-begin" : "work-pulse") { Work = current });
        var reply = Read(); Require(reply, "working");
        if (reply.Work?.Id != current.Id) throw new IOException("GPU_VIEW_WORK_ACK"); leased = current; Heartbeats++;
    }
    private void CheckTransport() { if (Volatile.Read(ref transportFailure) is { } e) Disconnect(e); }
    private static bool ProtocolFailure(Exception e) => e is IOException or TimeoutException or JsonException or System.ComponentModel.Win32Exception;
    private void Disconnect(Exception e)
    {
        Volatile.Write(ref transportFailure, e); StopChild();
        throw new DisconnectedException("GPU_VIEW_RESTART_REQUIRED", e);
    }
    internal void Replace(byte[] package, ForwardFrameInput input, bool rejectImport = false, string? testFault = null)
    {
        ForwardRenderer? candidate = null;
        try
        {
            CheckTransport(); candidate = DevelopmentPipelinePackage.Load(package).CreateGpuPresentationRenderer();
            candidate.DrawPipeline(input);
            lock (wire)
            {
                CheckTransport(); var connection = candidate.ConfigureGpuSharing(child.Id);
                Write(new(active is null ? "connect" : "reconnect", Connection: rejectImport ? connection with { DeviceUuid = "rejected-test-device" } : connection)
                    { Title = "LANTERN TRAIL", TestFault = testFault });
                Require(Read(), "handles-adopted"); candidate.ConnectionImported(connection.Id);
                var ready = Read();
                if (ready.Kind == "rejected") throw new RenderContractException("GPU_VIEW_IMPORT_REJECTED: " + ready.Failure);
                Require(ready, "ready"); Window = ready.Window ?? throw new IOException("GPU_VIEW_WINDOW");
                var previous = active; active = candidate; candidate = null; ConnectionId = connection.Id;
                if (previous is not null) { Replacements++; Retire(previous); }
            }
        }
        catch (Exception e) when (ProtocolFailure(e))
        {
            try { StopChild(); }
            catch { if (candidate is not null) { deferred.Add(candidate); candidate = null; } throw; }
            Volatile.Write(ref transportFailure, e); throw new DisconnectedException("GPU_VIEW_RESTART_REQUIRED", e);
        }
        finally { if (candidate is not null) Retire(candidate); }
    }
    internal ShowcaseMessage Present(ForwardFrameInput input, string title, bool capture = false, string? testFault = null)
    {
        using var drawWork = Work("drawing", immediate: false);
        var frame = active!.DrawSharedGpuFrame(input, ++sequence);
        var readback = active.LastReadbackObservation() ?? throw new InvalidOperationException("GPU_VIEW_READBACK_OBSERVATION");
        if (!capture) { OrdinaryFrames++; OrdinaryMappedBytes += readback.HostMappedBytes; OrdinaryCopyCount += readback.Copies.Length; }
        lock (wire)
        {
            try
            {
                CheckTransport(); Write(new("frame", Frame: frame, Capture: capture) { Title = title, TestFault = testFault });
                var reply = Read(); Require(reply, "presented");
                var release = reply.Release ?? throw new IOException("GPU_VIEW_RELEASE");
                try { active.AcknowledgeSharedGpuRelease(release); } catch (RenderContractException e) { throw new IOException("GPU_VIEW_RELEASE_CONTRACT", e); }
                Presented = reply.Present ?? throw new IOException("GPU_VIEW_PRESENT"); ConsumerImageBytes = Presented.ImageReadbackBytes + Presented.CpuImageTransferBytes;
                return reply;
            }
            catch (Exception e) when (ProtocolFailure(e)) { Disconnect(e); throw; }
        }
    }
    private void Write(ShowcaseMessage message)
    { child.StandardInput.WriteLine(JsonSerializer.Serialize(message, ShowcaseJson.Default.ShowcaseMessage)); child.StandardInput.Flush(); }
    private ShowcaseMessage Read()
    {
        var read = child.StandardOutput.ReadLineAsync();
        if (!read.Wait(replyTimeout)) throw new TimeoutException("GPU_VIEW_REPLY_TIMEOUT");
        var reply = JsonSerializer.Deserialize(read.GetAwaiter().GetResult() ?? throw new IOException("GPU_VIEW_EOF"), ShowcaseJson.Default.ShowcaseMessage)
            ?? throw new IOException("GPU_VIEW_MESSAGE");
        if (reply.Kind == "failed") throw new IOException(reply.Failure); return reply;
    }
    private static void Require(ShowcaseMessage reply, string kind)
    { if (reply.Kind != kind) throw new IOException("GPU_VIEW_EXPECTED_" + kind + ": " + reply.Kind); }
    private void Retire(ForwardRenderer renderer)
    { renderer.Dispose(); retirementOrder.Add("producer-retired"); Producers.Add(renderer.Resources()); Sharing.Add(renderer.SharedGpuProducerObservation()); }
    private void StopChild()
    {
        if (!child.HasExited) { child.Kill(entireProcessTree: true); if (!child.WaitForExit(10000)) throw new IOException("GPU_VIEW_EXIT_UNCONFIRMED"); }
        retirementOrder.Add("consumer-exit-confirmed");
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true; heartbeatStop.Cancel();
        try
        {
            if (heartbeat is not null && !heartbeat.Wait(2000)) { StopChild(); if (!heartbeat.Wait(5000)) throw new IOException("GPU_VIEW_TRANSPORT_EXIT_UNCONFIRMED"); }
            lock (wire)
                if (!child.HasExited)
                {
                    Write(new("close")); var closed = Read(); Require(closed, "closed"); Consumer = closed.Resources; Presented = closed.Present;
                    if (!child.WaitForExit(10000) || child.ExitCode != 0) throw new IOException("GPU_VIEW_CLOSE_FAILED");
                }
        }
        finally
        {
            StopChild();
            if (active is not null) { Retire(active); active = null; }
            foreach (var renderer in deferred) Retire(renderer); deferred.Clear();
            File.WriteAllText(Path.Combine(output, "consumer.stderr.log"), stderr.GetAwaiter().GetResult());
            File.WriteAllText(Path.Combine(output, "resources.json"), JsonSerializer.Serialize(new { Producers, Sharing, Consumer, Presented, retirementOrder,
                OrdinaryFrames, OrdinaryMappedBytes, OrdinaryCopyCount, ConsumerImageBytes, Replacements, Heartbeats, consumerExitConfirmed = child.HasExited }, TrailRuntime.Json));
            child.Dispose(); heartbeatStop.Dispose();
        }
    }
    private sealed class Scope(Action action) : IDisposable { private Action? end = action; public void Dispose() => Interlocked.Exchange(ref end, null)?.Invoke(); }
    internal sealed class DisconnectedException(string message, Exception inner) : Exception(message, inner);
}
