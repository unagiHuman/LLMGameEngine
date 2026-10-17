using System.Diagnostics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.PipelineProbe;
using Engine.Rendering.Vulkan;

namespace Samples.LanternTrail.Windows;

// Game producer adapter for the existing Showcase consumer and SharedGpuPresenter.
internal sealed class TrailGpuView : IDisposable
{
    private readonly Process child;
    private readonly Task<string> stderr;
    private readonly string output;
    private ForwardRenderer? active;
    private readonly List<ForwardRenderer> deferred = [];
    private long sequence;
    private bool disposed;
    internal readonly List<ForwardNativeResources> Producers = [];
    internal readonly List<SharedGpuProducerObservation> Sharing = [];
    internal SharedGpuResources? Consumer { get; private set; }
    internal SharedGpuPresentObservation? Presented { get; private set; }
    internal ShowcaseWindowInfo Window { get; private set; } = null!;
    internal Guid ConnectionId { get; private set; }
    internal int Replacements { get; private set; }
    internal long OrdinaryFrames { get; private set; }
    internal ulong OrdinaryMappedBytes { get; private set; }
    internal long OrdinaryCopyCount { get; private set; }
    internal long ConsumerImageBytes { get; private set; }
    internal ForwardNativeResources Resources => active!.Resources();
    internal TrailGpuView(byte[] package, ForwardFrameInput input, string output)
    {
        this.output = output; Directory.CreateDirectory(output);
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        if (string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(TrailGpuView).Assembly.Location);
        start.ArgumentList.Add("--consumer"); start.ArgumentList.Add(output);
        child = Process.Start(start) ?? throw new IOException("GPU_VIEW_START"); stderr = child.StandardError.ReadToEndAsync();
        try { Replace(package, input); }
        catch { Dispose(); throw; }
    }
    internal void Replace(byte[] package, ForwardFrameInput input, bool rejectImport = false)
    {
        ForwardRenderer? candidate = DevelopmentPipelinePackage.Load(package).CreateGpuPresentationRenderer();
        try
        {
            candidate.DrawPipeline(input); // Validate the candidate without reading pixels or retiring the current view.
            var connection = candidate.ConfigureGpuSharing(child.Id);
            Write(new(active is null ? "connect" : "reconnect", Connection: rejectImport ? connection with { DeviceUuid = "rejected-test-device" } : connection)
                { Title = "LANTERN TRAIL" });
            Require(Read(), "handles-adopted"); candidate.ConnectionImported(connection.Id);
            var ready = Read();
            if (ready.Kind == "rejected") throw new RenderContractException("GPU_VIEW_IMPORT_REJECTED: " + ready.Failure);
            Require(ready, "ready"); Window = ready.Window ?? throw new IOException("GPU_VIEW_WINDOW");
            var previous = active; active = candidate; candidate = null; ConnectionId = connection.Id;
            if (previous is not null) { Replacements++; Retire(previous); }
        }
        catch (Exception e) when (e is IOException or TimeoutException)
        {
            // The peer may have imported the candidate. Confirm its exit before freeing either owner.
            try { StopChild(); }
            catch
            {
                if (candidate is not null) { deferred.Add(candidate); candidate = null; }
                throw;
            }
            throw new DisconnectedException("GPU_VIEW_RESTART_REQUIRED", e);
        }
        finally { if (candidate is not null) Retire(candidate); }
    }
    internal ShowcaseMessage Present(ForwardFrameInput input, string title, bool capture = false)
    {
        var frame = active!.DrawSharedGpuFrame(input, ++sequence);
        var readback = active.LastReadbackObservation() ?? throw new InvalidOperationException("GPU_VIEW_READBACK_OBSERVATION");
        if (!capture) { OrdinaryFrames++; OrdinaryMappedBytes += readback.HostMappedBytes; OrdinaryCopyCount += readback.Copies.Length; }
        Write(new("frame", Frame: frame, Capture: capture) { Title = title });
        var reply = Read(); Require(reply, "presented");
        var release = reply.Release ?? throw new IOException("GPU_VIEW_RELEASE"); active.AcknowledgeSharedGpuRelease(release);
        Presented = reply.Present ?? throw new IOException("GPU_VIEW_PRESENT");
        ConsumerImageBytes = Presented.ImageReadbackBytes + Presented.CpuImageTransferBytes;
        return reply;
    }
    private void Write(ShowcaseMessage message)
    { child.StandardInput.WriteLine(JsonSerializer.Serialize(message, ShowcaseJson.Default.ShowcaseMessage)); child.StandardInput.Flush(); }
    private ShowcaseMessage Read()
    {
        var read = child.StandardOutput.ReadLineAsync();
        if (!read.Wait(TimeSpan.FromSeconds(45))) throw new TimeoutException("GPU_VIEW_REPLY_TIMEOUT");
        var reply = JsonSerializer.Deserialize(read.Result ?? throw new IOException("GPU_VIEW_EOF"), ShowcaseJson.Default.ShowcaseMessage)
            ?? throw new IOException("GPU_VIEW_MESSAGE");
        if (reply.Kind == "failed") throw new IOException(reply.Failure); return reply;
    }
    private static void Require(ShowcaseMessage reply, string kind)
    { if (reply.Kind != kind) throw new IOException("GPU_VIEW_EXPECTED_" + kind + ": " + reply.Kind); }
    private void Retire(ForwardRenderer renderer)
    { renderer.Dispose(); Producers.Add(renderer.Resources()); Sharing.Add(renderer.SharedGpuProducerObservation()); }
    private void StopChild()
    {
        if (!child.HasExited) { child.Kill(entireProcessTree: true); if (!child.WaitForExit(10000)) throw new IOException("GPU_VIEW_EXIT_UNCONFIRMED"); }
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        try
        {
            if (!child.HasExited)
            {
                Write(new("close")); var closed = Read(); Require(closed, "closed");
                Consumer = closed.Resources; Presented = closed.Present;
                if (!child.WaitForExit(10000) || child.ExitCode != 0) throw new IOException("GPU_VIEW_CLOSE_FAILED");
            }
        }
        finally
        {
            StopChild();
            if (active is not null) { Retire(active); active = null; }
            foreach (var renderer in deferred) Retire(renderer);
            deferred.Clear();
            File.WriteAllText(Path.Combine(output, "consumer.stderr.log"), stderr.GetAwaiter().GetResult());
            File.WriteAllText(Path.Combine(output, "resources.json"), JsonSerializer.Serialize(new { Producers, Sharing, Consumer, Presented,
                OrdinaryFrames, OrdinaryMappedBytes, OrdinaryCopyCount, ConsumerImageBytes, Replacements, consumerExitConfirmed = child.HasExited }, TrailRuntime.Json));
            child.Dispose();
        }
    }
    internal sealed class DisconnectedException(string message, Exception inner) : Exception(message, inner);
}
