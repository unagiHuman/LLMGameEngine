using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Engine.Rendering.PipelineProbe;

internal sealed record LiveSourceVersion(string Fingerprint, long Version, long CompletedRequest,
    string? Error, int HashThreadId);

// All retained inputs are private path strings, bytes and scalar observations. No authoring
// module, candidate, compiler, renderer, Type or collectible-ALC object enters this service.
internal sealed record LiveSourceMonitorObservation(string Mode, int MainThreadId, int WorkerThreadId,
    int LastHashThreadId, long Hashes, long Events, long Rescans, long Errors, bool Pending, bool Running,
    bool Closed, long RequestedVersion, long CompletedVersion, int WatchedDirectories, string? LastError,
    long HashTicks, long HashBytes, long MaximumHashTicks, int MaximumPendingRequests = 1, long ClockFrequency = 0);

internal sealed class LiveSourceMonitor : IDisposable
{
    private const int MaximumSourceBytes = Engine.Rendering.Live.RenderLiveCompiler.MaximumSourceBytes;
    private readonly object gate = new();
    private readonly string[] files;
    private readonly HashSet<string> watchedFiles;
    private readonly string[] directories;
    private readonly Dictionary<string, FileSystemWatcher> watchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool legacyPoll, enableEvents;
    private readonly int mainThreadId = Environment.CurrentManagedThreadId;
    private readonly long rescanTicks;
    private readonly Thread? worker;
    private byte[] sourceBuffer = new byte[MaximumSourceBytes + 1];
    private LiveSourceVersion current;
    private bool pending, running, stopping, closed, repairWatchers;
    private long pendingSince, pendingAt, requested, completed, hashes, events, rescans, errors;
    private long hashTicks, hashBytes, maximumHashTicks;
    private int workerThreadId, watchedDirectories;
    private string? lastError;

    internal LiveSourceMonitor(string[] sourcePaths, bool? legacyPoll = null, TimeSpan? rescanInterval = null,
        bool enableEvents = true)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        if (sourcePaths.Length is < 1 or > Engine.Rendering.Live.RenderLiveCompiler.MaximumSourceFiles)
            throw new ArgumentException("LIVE_SOURCE_COUNT", nameof(sourcePaths));
        files = sourcePaths.Select(path =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            // Fingerprint retains supplied spelling and order, as the previous polling path did.
            _ = Path.GetFullPath(path); return path;
        }).ToArray();
        watchedFiles = files.Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        directories = watchedFiles.Select(path => Path.GetDirectoryName(path)!)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        this.legacyPoll = legacyPoll ?? Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_LEGACY_SOURCE_POLL") == "1";
        this.enableEvents = enableEvents;
        TimeSpan interval = rescanInterval ?? TimeSpan.FromSeconds(2);
        if (interval < TimeSpan.FromMilliseconds(20) || interval > TimeSpan.FromMinutes(1))
            throw new ArgumentOutOfRangeException(nameof(rescanInterval));
        rescanTicks = checked((long)(interval.TotalSeconds * Stopwatch.Frequency));
        // Startup is the only synchronous hash in background mode. Watchers are installed
        // first so a change during this hash also leaves one pending background refresh.
        current = new("", 0, 0, null, mainThreadId);
        try
        {
            if (!this.legacyPoll && enableEvents)
            {
                // Ambient AsyncLocal values can hold candidates too. Watcher setup and worker
                // startup must not carry the caller's ExecutionContext into their lifetime.
                if (ExecutionContext.IsFlowSuppressed()) EnsureWatchers();
                else { using (ExecutionContext.SuppressFlow()) EnsureWatchers(); }
            }
            long started = Stopwatch.GetTimestamp();
            string fingerprint = Fingerprint(files, sourceBuffer, out int unavailable, out long readBytes);
            long elapsed = Stopwatch.GetTimestamp() - started;
            InitialFingerprint = fingerprint;
            lock (gate)
            {
                hashes = 1; errors += unavailable; hashBytes = readBytes;
                hashTicks = maximumHashTicks = elapsed;
                current = new(fingerprint, 1, 0, null, mainThreadId);
            }
            if (!this.legacyPoll)
            {
                worker = new Thread(Work) { IsBackground = true, Name = "Live source fingerprint" };
                if (ExecutionContext.IsFlowSuppressed()) worker.Start();
                else { using (ExecutionContext.SuppressFlow()) worker.Start(); }
            }
        }
        catch { DisposeWatchers(); sourceBuffer = []; throw; }
    }

    internal string Mode => legacyPoll ? "legacy-poll" : "background-events";
    internal string InitialFingerprint { get; }
    // Existing immutable reference: no hashing, file metadata lookup or allocation per Frame.
    internal LiveSourceVersion ReadCurrent() { lock (gate) return current; }

    internal long RequestRefresh()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(stopping || closed, this);
            long ticket = checked(++requested);
            Queue(Stopwatch.GetTimestamp(), immediate: true);
            return ticket;
        }
    }

    internal bool TryReadRefresh(long ticket, out LiveSourceVersion version)
    {
        lock (gate)
        {
            if (ticket < 1 || ticket > requested) throw new ArgumentOutOfRangeException(nameof(ticket));
            version = current;
            return completed >= ticket && current.Error is null;
        }
    }

    // Compatibility mode only. The caller keeps the former 100ms/forced polling schedule.
    internal LiveSourceVersion PollLegacy()
    {
        if (!legacyPoll) throw new InvalidOperationException("LIVE_SOURCE_BACKGROUND_POLL");
        if (Environment.CurrentManagedThreadId != mainThreadId) throw new InvalidOperationException("LIVE_SOURCE_MAIN_THREAD");
        long ticket;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(stopping || closed, this);
            ticket = requested; pending = false; running = true;
        }
        Refresh(ticket);
        return ReadCurrent();
    }

    internal LiveSourceMonitorObservation Inspect()
    {
        lock (gate) return new(Mode, mainThreadId, workerThreadId, current.HashThreadId, hashes, events,
            rescans, errors, pending, running, closed, requested, completed, watchedDirectories, lastError,
            hashTicks, hashBytes, maximumHashTicks, ClockFrequency: Stopwatch.Frequency);
    }

    // Focused CPU fixtures wait on actual worker publication rather than sleeping/re-reading files.
    // Production Frame code uses only ReadCurrent/TryReadRefresh and never enters these waits.
    internal LiveSourceVersion WaitForRefresh(long ticket, TimeSpan timeout)
        => Wait(version => version.CompletedRequest >= ticket && version.Error is null, timeout);
    internal LiveSourceVersion WaitForChange(string fingerprint, TimeSpan timeout)
        => Wait(version => version.Fingerprint != fingerprint && version.Error is null, timeout);
    private LiveSourceVersion Wait(Func<LiveSourceVersion, bool> ready, TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromSeconds(30)) throw new ArgumentOutOfRangeException(nameof(timeout));
        long deadline = Stopwatch.GetTimestamp() + checked((long)(timeout.TotalSeconds * Stopwatch.Frequency));
        lock (gate)
        {
            while (!ready(current))
            {
                if (closed) throw new ObjectDisposedException(nameof(LiveSourceMonitor));
                long remaining = deadline - Stopwatch.GetTimestamp();
                if (remaining <= 0) throw new TimeoutException("LIVE_SOURCE_MONITOR_TIMEOUT");
                Monitor.Wait(gate, TimeSpan.FromSeconds((double)remaining / Stopwatch.Frequency));
            }
            return current;
        }
    }

    private void Work()
    {
        long nextRescan = Stopwatch.GetTimestamp() + rescanTicks;
        lock (gate) { workerThreadId = Environment.CurrentManagedThreadId; Monitor.PulseAll(gate); }
        try
        {
            while (true)
            {
                long ticket; bool reconcile;
                lock (gate)
                {
                    while (true)
                    {
                        if (stopping) return;
                        long now = Stopwatch.GetTimestamp();
                        reconcile = now >= nextRescan;
                        if (reconcile || pending && now >= pendingAt) break;
                        long due = pending ? Math.Min(pendingAt, nextRescan) : nextRescan;
                        Monitor.Wait(gate, TimeSpan.FromSeconds((double)Math.Max(1, due - now) / Stopwatch.Frequency));
                    }
                    if (reconcile) { rescans++; nextRescan = Stopwatch.GetTimestamp() + rescanTicks; }
                    ticket = requested; pending = false; running = true;
                }
                if (enableEvents) EnsureWatchers();
                Refresh(ticket);
            }
        }
        catch (Exception error)
        {
            lock (gate)
            {
                errors++; lastError = Describe(error);
                current = current with { Version = current.Version + 1, Error = lastError, HashThreadId = workerThreadId };
                Monitor.PulseAll(gate);
            }
        }
        finally
        {
            DisposeWatchers();
            lock (gate) { pending = running = false; closed = true; Monitor.PulseAll(gate); }
        }
    }

    private void Refresh(long ticket)
    {
        long started = Stopwatch.GetTimestamp();
        string? fingerprint = null, failure = null; int unavailable = 0; long readBytes = 0;
        try { fingerprint = Fingerprint(files, sourceBuffer, out unavailable, out readBytes); }
        catch (Exception error) { failure = Describe(error); }
        long elapsed = Stopwatch.GetTimestamp() - started;
        lock (gate)
        {
            hashes++; errors += unavailable + (failure is null ? 0 : 1);
            hashTicks += elapsed; hashBytes += readBytes; maximumHashTicks = Math.Max(maximumHashTicks, elapsed);
            if (failure is null) completed = Math.Max(completed, ticket);
            else lastError = failure;
            current = new(fingerprint ?? current.Fingerprint, current.Version + 1, completed, failure,
                Environment.CurrentManagedThreadId);
            running = false; Monitor.PulseAll(gate);
        }
    }

    private void Queue(long now, bool immediate)
    {
        if (!pending) pendingSince = now;
        pending = true;
        // Coalesce editor event bursts for 25ms, but never defer an event run over 100ms.
        // A force received during a running hash remains a latest pending request, and is
        // fulfilled only by a subsequent hash whose captured ticket includes that force.
        pendingAt = immediate || requested > completed ? now
            : Math.Min(now + Stopwatch.Frequency / 40, pendingSince + Stopwatch.Frequency / 10);
        Monitor.PulseAll(gate);
    }

    private void Changed(object sender, FileSystemEventArgs args)
    {
        if (!watchedFiles.Contains(args.FullPath)) return;
        lock (gate) { if (stopping || closed) return; events++; Queue(Stopwatch.GetTimestamp(), immediate: false); }
    }
    private void Renamed(object sender, RenamedEventArgs args)
    {
        if (!watchedFiles.Contains(args.FullPath) && !watchedFiles.Contains(args.OldFullPath)) return;
        lock (gate) { if (stopping || closed) return; events++; Queue(Stopwatch.GetTimestamp(), immediate: false); }
    }
    private void WatcherError(object sender, ErrorEventArgs args)
    {
        lock (gate)
        {
            if (stopping || closed) return;
            events++; errors++; lastError = Describe(args.GetException()); repairWatchers = true;
            Queue(Stopwatch.GetTimestamp(), immediate: true);
        }
    }

    // Only constructor/worker touch the collection. Disposal joins the worker before any
    // caller accesses its final scalar receipt. A missing/failed directory is retried on rescan.
    private void EnsureWatchers()
    {
        bool repair;
        lock (gate) { repair = repairWatchers; repairWatchers = false; }
        if (repair) DisposeWatchers();
        foreach (string directory in directories)
        {
            if (watchers.ContainsKey(directory)) continue;
            FileSystemWatcher? watcher = null;
            try
            {
                watcher = new(directory) { IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
                        | NotifyFilters.CreationTime | NotifyFilters.Attributes };
                watcher.Changed += Changed; watcher.Created += Changed; watcher.Deleted += Changed;
                watcher.Renamed += Renamed; watcher.Error += WatcherError;
                watcher.EnableRaisingEvents = true; watchers.Add(directory, watcher);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            {
                watcher?.Dispose();
                lock (gate) { errors++; lastError = Describe(error); }
            }
        }
        lock (gate) watchedDirectories = watchers.Count;
    }
    private void DisposeWatchers()
    {
        foreach (var watcher in watchers.Values) watcher.Dispose(); watchers.Clear();
        lock (gate) watchedDirectories = 0;
    }

    // Stable inputs produce the identical ordered path+bytes/oversize/unavailable fingerprint
    // as the former Main-thread implementation. The private bounded read also classifies a
    // file that grows past 1MiB during reading as oversize instead of allocating unbounded bytes.
    internal static string Fingerprint(string[] sourcePaths)
        => Fingerprint(sourcePaths, new byte[MaximumSourceBytes + 1], out _, out _);
    private static string Fingerprint(string[] sourcePaths, byte[] buffer, out int unavailable, out long readBytes)
    {
        unavailable = 0; readBytes = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string file in sourcePaths)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(file));
            try
            {
                if (new FileInfo(file).Length > MaximumSourceBytes) { hash.AppendData("oversize"u8); continue; }
                // Monitoring must not lock an editor out of writing or atomically replacing
                // the source. A concurrent change queues another refresh; this is not an
                // atomic multi-file compiler snapshot.
                using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                int count = 0;
                while (count < buffer.Length)
                {
                    int read = input.Read(buffer.AsSpan(count)); if (read == 0) break; count += read;
                }
                readBytes += count;
                if (count > MaximumSourceBytes) hash.AppendData("oversize"u8);
                else hash.AppendData(buffer.AsSpan(0, count));
            }
            catch (IOException) { unavailable++; hash.AppendData("unavailable"u8); }
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static string Describe(Exception error)
    {
        string message = error.GetType().Name + ": " + error.Message;
        return message.Length <= 2048 ? message : message[..2048];
    }

    public void Dispose()
    {
        if (Environment.CurrentManagedThreadId == workerThreadId && worker is not null)
            throw new InvalidOperationException("LIVE_SOURCE_WORKER_DISPOSE");
        lock (gate) { stopping = true; pending = false; Monitor.PulseAll(gate); }
        if (worker is not null) worker.Join();
        else
        {
            DisposeWatchers();
            lock (gate)
            {
                while (running) Monitor.Wait(gate);
                closed = true; Monitor.PulseAll(gate);
            }
        }
        sourceBuffer = [];
    }
}
