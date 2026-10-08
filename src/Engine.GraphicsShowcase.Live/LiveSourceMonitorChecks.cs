using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Engine.Rendering.PipelineProbe;

internal static class LiveSourceMonitorChecks
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    internal static int Run(string directory)
    {
        directory = Path.GetFullPath(directory);
        if (Directory.Exists(directory) || File.Exists(directory)) return 2;
        // All fixture filesystem mutations are confined to this new artifact directory.
        Directory.CreateDirectory(directory);
        var report = new LiveSourceMonitorCheckReport();
        try
        {
            EventChanges(Path.Combine(directory, "events"), report);
            RescanChanges(Path.Combine(directory, "rescan"), report);
            MissingDirectory(Path.Combine(directory, "directory"), report);
            ForceAndDispose(Path.Combine(directory, "force"), report);
            AmbientContext(Path.Combine(directory, "ambient"), report);
            Legacy(Path.Combine(directory, "legacy"), report);
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); }
        File.WriteAllText(Path.Combine(directory, "report.json"),
            JsonSerializer.Serialize(report, LiveJson.Default.LiveSourceMonitorCheckReport));
        Console.WriteLine($"Live source monitor: {report.Status}, {report.Checks.Count} checks");
        return report.Status == "passed" ? 0 : 1;
    }

    private static void Check(LiveSourceMonitorCheckReport report, bool condition, string name, string detail)
    {
        report.Checks.Add(new(name, condition, detail));
        if (!condition) throw new InvalidOperationException("VERIFY_SOURCE_MONITOR_" + name);
    }

    private static string PathFor(string directory)
    { Directory.CreateDirectory(directory); return Path.Combine(directory, "Module.cs"); }

    // Independent reference is precisely the former synchronous fingerprint for stable files.
    private static string PreviousFingerprint(string[] files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string file in files)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(file));
            try
            {
                if (new FileInfo(file).Length > 1024 * 1024) hash.AppendData("oversize"u8);
                else hash.AppendData(File.ReadAllBytes(file));
            }
            catch (IOException) { hash.AppendData("unavailable"u8); }
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static LiveSourceVersion Fresh(LiveSourceMonitor monitor)
    { long ticket = monitor.RequestRefresh(); return monitor.WaitForRefresh(ticket, Timeout); }

    private static void EventChanges(string directory, LiveSourceMonitorCheckReport report)
    {
        string file = PathFor(directory); File.WriteAllText(file, "first source");
        using var monitor = new LiveSourceMonitor([file], legacyPoll: false, rescanInterval: TimeSpan.FromMinutes(1));
        var initial = monitor.ReadCurrent();
        Check(report, monitor.Mode == "background-events" && initial.Fingerprint == PreviousFingerprint([file])
            && initial.HashThreadId == Environment.CurrentManagedThreadId && monitor.Inspect().Hashes == 1,
            "startup-exact-single-main-hash", "Only startup hashes synchronously; ordered path and content match the previous fingerprint.");
        File.WriteAllText(file, "edited source");
        var edited = monitor.WaitForChange(initial.Fingerprint, Timeout);
        Check(report, edited.Fingerprint == PreviousFingerprint([file]) && edited.HashThreadId != Environment.CurrentManagedThreadId
            && monitor.Inspect().Events > 0 && monitor.Inspect().Rescans == 0,
            "actual-event-edit-background", "An actual FileSystemWatcher event publishes the edit on the dedicated worker, without a timer or Main hash.");
        File.Delete(file);
        var missing = monitor.WaitForChange(edited.Fingerprint, Timeout);
        Check(report, missing.Fingerprint == PreviousFingerprint([file]) && missing.Error is null,
            "delete-unavailable-sentinel", "Deletion preserves the ordered path plus unavailable sentinel rather than inventing an empty source.");
        File.WriteAllText(file, "recreated source");
        var recreated = monitor.WaitForChange(missing.Fingerprint, Timeout);
        Check(report, recreated.Fingerprint == PreviousFingerprint([file]), "recreate-event",
            "Recreation at the declared path is detected without replacing the monitor.");
        string renamed = Path.Combine(directory, "Moved.cs"); File.Move(file, renamed);
        var moved = monitor.WaitForChange(recreated.Fingerprint, Timeout);
        Check(report, moved.Fingerprint == PreviousFingerprint([file]), "rename-away",
            "A rename involving the old declared path publishes its unavailable fingerprint.");
        File.Move(renamed, file);
        var restored = monitor.WaitForChange(moved.Fingerprint, Timeout);
        Check(report, restored.Fingerprint == recreated.Fingerprint, "rename-back",
            "Restoring identical bytes at the declared path restores the exact prior fingerprint.");
        File.WriteAllBytes(file, new byte[1024 * 1024 + 1]);
        var oversized = Fresh(monitor);
        Check(report, oversized.Fingerprint == PreviousFingerprint([file]) && oversized.Fingerprint != restored.Fingerprint,
            "oversize-sentinel", "A source above the existing 1MiB limit hashes the oversize sentinel before loading its payload.");
        File.WriteAllText(file, "available again"); Fresh(monitor);
        long priorErrors = monitor.Inspect().Errors;
        using (var held = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var unavailable = Fresh(monitor);
            Check(report, unavailable.Fingerprint == PreviousFingerprint([file]) && unavailable.Error is null
                && monitor.Inspect().Errors > priorErrors,
                "exclusive-io-unavailable", "An actual sharing violation uses the former unavailable sentinel and increments the diagnostic error counter.");
        }
        var available = Fresh(monitor);
        Check(report, available.Fingerprint == PreviousFingerprint([file]) && available.Error is null,
            "io-recovery", "A later successful worker hash restores the available fingerprint; the monitor remains usable.");
        report.Observations.Add(monitor.Inspect());
        monitor.Dispose();
        CheckClosed(monitor, report, "events");
    }

    private static void RescanChanges(string directory, LiveSourceMonitorCheckReport report)
    {
        string file = PathFor(directory); File.WriteAllText(file, "AAAA");
        // Disable event transport only in this fixture: the same periodic worker must recover
        // a completely missed notification and a same-length/same-mtime content replacement.
        using var monitor = new LiveSourceMonitor([file], legacyPoll: false,
            rescanInterval: TimeSpan.FromMilliseconds(100), enableEvents: false);
        var initial = monitor.ReadCurrent(); DateTime mtime = File.GetLastWriteTimeUtc(file);
        File.WriteAllText(file, "BBBB"); File.SetLastWriteTimeUtc(file, mtime);
        var rescanned = monitor.WaitForChange(initial.Fingerprint, Timeout);
        Check(report, rescanned.Fingerprint == PreviousFingerprint([file]) && monitor.Inspect().Events == 0
            && monitor.Inspect().Rescans > 0 && rescanned.HashThreadId != Environment.CurrentManagedThreadId,
            "missed-event-same-mtime-rescan", "Periodic full content hashing finds an edit even when no event, length or mtime change is available.");
        // ReadCurrent returns one existing immutable reference; the measured loop has no I/O.
        // A long rescan interval in the next monitor isolates this check from publications.
        monitor.Dispose(); CheckClosed(monitor, report, "rescan");
        using var quiet = new LiveSourceMonitor([file], legacyPoll: false,
            rescanInterval: TimeSpan.FromMinutes(1), enableEvents: false);
        LiveSourceVersion reference = quiet.ReadCurrent();
        for (int i = 0; i < 64; i++) _ = quiet.ReadCurrent();
        long before = GC.GetAllocatedBytesForCurrentThread(); bool same = true;
        for (int i = 0; i < 10000; i++) same &= ReferenceEquals(reference, quiet.ReadCurrent());
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(report, same && allocated == 0 && quiet.Inspect().Hashes == 1,
            "main-read-no-hash-no-allocation", "10,000 warmed reads return the same immutable snapshot with zero current-thread allocation and no new hashes.");
        quiet.Dispose(); CheckClosed(quiet, report, "quiet");
    }

    private static void MissingDirectory(string directory, LiveSourceMonitorCheckReport report)
    {
        string sourceDirectory = Path.Combine(directory, "not-yet-created");
        Directory.CreateDirectory(directory); string file = Path.Combine(sourceDirectory, "Module.cs");
        using var monitor = new LiveSourceMonitor([file], legacyPoll: false, rescanInterval: TimeSpan.FromMilliseconds(100));
        var initial = monitor.ReadCurrent();
        Check(report, initial.Fingerprint == PreviousFingerprint([file]) && monitor.Inspect().Errors > 0,
            "missing-directory-reported", "An initially unavailable directory is observable and does not prevent a bounded background monitor.");
        Directory.CreateDirectory(sourceDirectory); File.WriteAllText(file, "created directory source");
        var created = monitor.WaitForChange(initial.Fingerprint, Timeout);
        Check(report, created.Fingerprint == PreviousFingerprint([file]) && monitor.Inspect().WatchedDirectories == 1,
            "missing-directory-rescan-recovers-watcher", "Periodic reconciliation hashes new content and installs a watcher after the directory becomes available.");
        File.Delete(file); Directory.Delete(sourceDirectory);
        var removed = monitor.WaitForChange(created.Fingerprint, Timeout);
        Check(report, removed.Fingerprint == PreviousFingerprint([file]), "directory-removal-unavailable",
            "Removing the previously watched directory preserves the unavailable source fingerprint.");
        Directory.CreateDirectory(sourceDirectory); File.WriteAllText(file, "recreated directory source");
        var recreated = monitor.WaitForChange(removed.Fingerprint, Timeout);
        Check(report, recreated.Fingerprint == PreviousFingerprint([file]), "directory-recreation",
            "Full rescan still detects a recreated directory even if native watcher notification was lost.");
        monitor.Dispose(); CheckClosed(monitor, report, "directory");
    }

    private static void ForceAndDispose(string directory, LiveSourceMonitorCheckReport report)
    {
        string file = PathFor(directory); File.WriteAllText(file, "force initial");
        using var monitor = new LiveSourceMonitor([file], legacyPoll: false, rescanInterval: TimeSpan.FromMinutes(1));
        var initial = monitor.ReadCurrent(); long first = monitor.RequestRefresh();
        var firstResult = monitor.WaitForRefresh(first, Timeout);
        Check(report, monitor.TryReadRefresh(first, out var published) && ReferenceEquals(firstResult, published)
            && published.CompletedRequest >= first && published.Version > initial.Version
            && published.HashThreadId != Environment.CurrentManagedThreadId && published.Fingerprint == PreviousFingerprint([file]),
            "forced-real-new-hash", "A force ticket completes only after a new worker hash; the initial snapshot is insufficient.");
        long last = first;
        for (int i = 0; i < 256; i++) last = monitor.RequestRefresh();
        var latest = monitor.WaitForRefresh(last, Timeout);
        var forcedObservation = monitor.Inspect();
        Check(report, latest.CompletedRequest >= last && monitor.TryReadRefresh(last, out _)
            && forcedObservation.MaximumPendingRequests == 1 && forcedObservation.RequestedVersion == last,
            "force-storm-latest-one", "256 force requests retain one latest scalar request, not one Task or queued work item per request.");
        long eventsBefore = monitor.Inspect().Events;
        for (int i = 0; i < 256; i++) File.WriteAllText(file, "event " + i);
        var stormFinal = Fresh(monitor);
        Check(report, stormFinal.Fingerprint == PreviousFingerprint([file]) && monitor.Inspect().Events > eventsBefore
            && monitor.Inspect().MaximumPendingRequests == 1,
            "actual-event-storm-bounded", "Actual filesystem event bursts remain one pending hash plus one running hash and publish the final source bytes.");
        // The remaining refresh is real work. Dispose signals stop and joins any running hash;
        // it need not fabricate completion for pending requests that never began.
        monitor.RequestRefresh(); monitor.Dispose();
        var closed = monitor.Inspect(); CheckClosed(monitor, report, "force");
        File.WriteAllText(file, "after joined shutdown");
        using (var exclusive = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Check(report, exclusive.Length > 0 && monitor.Inspect().Hashes == closed.Hashes && monitor.Inspect().Events == closed.Events,
                "shutdown-no-reader-or-callback-work", "Joined shutdown leaves no source reader, installed watcher or new hash after subsequent filesystem edits.");
        try { monitor.RequestRefresh(); throw new InvalidOperationException("VERIFY_SOURCE_CLOSED_REQUEST"); }
        catch (ObjectDisposedException)
        { Check(report, true, "closed-refresh-rejected", "A retired monitor never restarts a worker or accepts another request."); }
        report.Observations.Add(closed);
    }

    private static void Legacy(string directory, LiveSourceMonitorCheckReport report)
    {
        string file = PathFor(directory); File.WriteAllText(file, "legacy initial");
        string? previous = Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_LEGACY_SOURCE_POLL");
        try
        {
            Environment.SetEnvironmentVariable("ENGINE_SHOWCASE_LEGACY_SOURCE_POLL", "1");
            using var monitor = new LiveSourceMonitor([file]);
            Environment.SetEnvironmentVariable("ENGINE_SHOWCASE_LEGACY_SOURCE_POLL", "0");
            Check(report, monitor.Mode == "legacy-poll" && monitor.Inspect().Hashes == 1 && monitor.Inspect().WorkerThreadId == 0,
                "legacy-policy-fixed", "The comparison flag is captured at construction; no worker exists and later environment changes do not change policy.");
            File.WriteAllText(file, "legacy edited"); long ticket = monitor.RequestRefresh();
            Check(report, !monitor.TryReadRefresh(ticket, out _), "legacy-force-awaits-poll",
                "Even a legacy force requires a real scheduled Main hash rather than reusing startup state.");
            var changed = monitor.PollLegacy();
            Check(report, changed.Fingerprint == PreviousFingerprint([file]) && changed.HashThreadId == Environment.CurrentManagedThreadId
                && monitor.TryReadRefresh(ticket, out _) && monitor.Inspect().Hashes == 2,
                "legacy-main-poll-exact", "The legacy caller retains its 100ms/force schedule and executes the same fingerprint on Main.");
            report.Observations.Add(monitor.Inspect()); monitor.Dispose(); CheckClosed(monitor, report, "legacy");
        }
        finally { Environment.SetEnvironmentVariable("ENGINE_SHOWCASE_LEGACY_SOURCE_POLL", previous); }
        string duplicate = Path.Combine(directory, "SameBytesOtherPath.cs"); File.Copy(file, duplicate);
        Check(report, PreviousFingerprint([file]) != PreviousFingerprint([duplicate])
            && LiveSourceMonitor.Fingerprint([duplicate, file]) == PreviousFingerprint([duplicate, file])
            && LiveSourceMonitor.Fingerprint([file, duplicate]) != LiveSourceMonitor.Fingerprint([duplicate, file]),
            "source-path-and-order-exact", "Source path spelling and declared order remain part of the fingerprint, even for identical file bytes.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference PlaceAmbientValue(AsyncLocal<object?> ambient)
    { var value = new object(); ambient.Value = value; return new WeakReference(value); }

    private static void AmbientContext(string directory, LiveSourceMonitorCheckReport report)
    {
        string file = PathFor(directory); File.WriteAllText(file, "ambient source");
        var ambient = new AsyncLocal<object?>(); WeakReference value = PlaceAmbientValue(ambient);
        using var monitor = new LiveSourceMonitor([file], legacyPoll: false, rescanInterval: TimeSpan.FromMinutes(1));
        ambient.Value = null; Fresh(monitor);
        for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
        Check(report, !value.IsAlive && !ExecutionContext.IsFlowSuppressed(), "ambient-context-not-retained",
            "The active watcher and worker do not retain a caller AsyncLocal object; startup restores the caller's context-flow state. This is not a full candidate/ALC unload suite.");
        monitor.Dispose(); CheckClosed(monitor, report, "ambient");
    }

    private static void CheckClosed(LiveSourceMonitor monitor, LiveSourceMonitorCheckReport report, string prefix)
    {
        var value = monitor.Inspect();
        Check(report, value.Closed && !value.Pending && !value.Running && value.WatchedDirectories == 0,
            prefix + "-closed-joined", "Dispose joins the worker and disposes watcher resources; the final scalar receipt remains available.");
    }
}

internal sealed record LiveSourceMonitorCheck(string Name, bool Passed, string Detail);
internal sealed class LiveSourceMonitorCheckReport
{
    public string Status { get; set; } = "failed";
    public string? Failure { get; set; }
    public List<LiveSourceMonitorCheck> Checks { get; set; } = [];
    public List<LiveSourceMonitorObservation> Observations { get; set; } = [];
}
