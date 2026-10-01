using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32.SafeHandles;

namespace Engine.Gameplay.Probe;

internal sealed record CachePublicationFile(string Path, long Bytes, string Sha256);
internal sealed record CachePublicationExpectedFile(string Path, long Bytes, string Sha256, string ContentBase64);
internal sealed record CachePublicationSnapshot(string Stage, long ObservedAt, bool TemporaryExists, bool DestinationExists,
    CachePublicationFile[] TemporaryFiles, CachePublicationFile[] DestinationFiles);
internal sealed record CachePublicationHandle(string Path, long RawValue, uint DesiredAccess, uint ShareMode, uint CreationDisposition,
    uint FlagsAndAttributes, int OpenWin32Error, long Opened, long? ReleaseStarted, long? Released, bool Closed);
internal sealed record CachePublicationError(string Type, int HResult, string? Code, string Message);
internal sealed record CachePublicationRefusal(CachePublishAttempt Attempt, long ObservedAt);
internal sealed record CachePublicationControl(string Name, string Status, string Temporary, string Destination,
    long Started, long Completed, long Frequency, CachePublicationHandle? Handle, CachePublicationRefusal? ObservedRefusal,
    CachePublicationError? Exception, CachePublishAttempt[] Attempts, CachePublicationExpectedFile[] ExpectedCandidateFiles,
    CachePublicationExpectedFile[] ExpectedDestinationFiles, CachePublicationSnapshot[] Snapshots, GameCheck[] Checks, string[] Diagnostics);
internal sealed record CacheNormalPublication(string Name, CachePublishAttempt[] Attempts);
internal sealed record CachePublicationReport(int SchemaVersion, string Status, string Scope, string Platform, int ProcessId,
    GameBuildIdentity BuildIdentity, int MaximumAttempts, int[] RetrySleepMilliseconds, int RequestedTotalSleepMilliseconds,
    bool MeasuredElapsedIncludesOperatingSystemScheduling, CachePublicationControl[] Controls, CacheNormalPublication[] NormalCacheAttempts,
    GameCheck[] Checks, string[] Unverified);

/// <summary>Real Windows directory sharing controls. Dynamic receipts stay outside deterministic gameplay raw evidence.</summary>
internal sealed partial class CachePublicationSuite
{
    private const uint FileReadAttributes = 0x80;
    private const uint FileListDirectory = 1;
    // Attribute-only access does not participate in sharing checks; directory read access does.
    private const uint DirectoryReadAccess = FileListDirectory | FileReadAttributes;
    private const uint FileShareReadWrite = 3; // Deliberately excludes FILE_SHARE_DELETE (4).
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const int CoordinationTimeoutMilliseconds = 30_000;
    private readonly string reportPath;
    private CachePublicationReport report;

    private CachePublicationSuite(string path, CachePublicationReport value) { reportPath = path; report = value; }

    internal static CachePublicationSuite Run(string legacyOutput, Action<string, bool, string> check)
    {
        string fullOutput = Path.GetFullPath(legacyOutput);
        string evidence = Path.Combine(Path.GetDirectoryName(fullOutput)!, Path.GetFileName(fullOutput) + "-cache-publication");
        GameFormat.NewDirectory(evidence);
        var observations = new List<GameCheck>();
        CachePublicationControl[] controls = [];
        string[] unverified = [];
        string status;
        if (OperatingSystem.IsWindows())
        {
            controls = [TransientRelease(evidence), HeldExhaustion(evidence), ExistingDestination(evidence)];
            observations.Add(new("cache-publication-attempt-bound", AtomicCachePublication.MaximumAttempts == 6, "Frozen total attempts=6; requested sleeps=25,50,100,200,400 ms; actual elapsed includes scheduling and Move."));
            observations.AddRange(controls.SelectMany(x => x.Checks));
            status = observations.All(x => x.Passed) ? "passed" : "failed";
        }
        else
        {
            status = "unverified";
            unverified = ["Real Windows directory HANDLE controls were not executed on this platform."];
            observations.Add(new("cache-publication-nonwindows-unverified", true, unverified[0]));
        }
        foreach (var observation in observations) check(observation.Name, observation.Passed, observation.Detail);
        var result = new CachePublicationSuite(Path.Combine(evidence, "report.json"), new(1, status,
            "Atomic Directory.Move of the same completed candidate; real directory HANDLE controls, no copy fallback or re-import.",
            OperatingSystem.IsWindows() ? "Windows" : RuntimeInformation.OSDescription, Environment.ProcessId, GameEvidence.Identity(),
            AtomicCachePublication.MaximumAttempts, [25, 50, 100, 200, 400], 775, true, controls, [], observations.ToArray(), unverified));
        result.Save();
        return result;
    }

    internal void RecordNormal(List<CachePublishAttempt> cacheA, List<CachePublishAttempt> cacheB)
    {
        report = report with { NormalCacheAttempts = [new("cache-a", CopyAttempts(cacheA)), new("cache-b", CopyAttempts(cacheB))] };
        Save();
    }

    private void Save() => File.WriteAllText(reportPath, JsonSerializer.Serialize(report, CachePublicationJson.Default.CachePublicationReport) + "\n", new UTF8Encoding(false));

    private static CachePublicationControl TransientRelease(string evidence)
    {
        var context = CreateControl(evidence, "transient-release", false);
        SafeFileHandle? held = null;
        Thread? publisher = null;
        Exception? publicationFailure = null;
        bool joined = false;
        try
        {
            held = OpenDirectory(context);
            context.Snapshot("before");
            publisher = new Thread(() =>
            {
                try { AtomicCachePublication.Publish(context.Temporary, context.Destination, context.Attempts); }
                catch (Exception error) { publicationFailure = error; }
            }) { IsBackground = true, Name = "real-cache-publication" };
            publisher.Start();
            long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * (CoordinationTimeoutMilliseconds / 1000);
            while (Stopwatch.GetTimestamp() < deadline)
            {
                CachePublishAttempt[] observed = CopyAttempts(context.Attempts);
                CachePublishAttempt? refused = observed.FirstOrDefault(x => x.Status == "retry");
                if (refused is not null)
                {
                    context.ObservedRefusal = new(refused, Stopwatch.GetTimestamp());
                    context.Snapshot("refusal-while-held");
                    break;
                }
                if (!publisher.IsAlive) break;
                Thread.Sleep(1);
            }
            context.Check("actual-refusal-observed-before-release", context.ObservedRefusal is not null && IsTransient(context.ObservedRefusal.Attempt));
            Release(context, held);
            joined = publisher.Join(CoordinationTimeoutMilliseconds);
            context.Check("publisher-joined", joined);
            if (joined) context.Exception = Error(publicationFailure);
            else context.Diagnostics.Add("Publisher did not join within the coordination timeout after releasing HANDLE; no cleanup of candidate/destination was attempted.");
            if (joined) context.Snapshot("after-publication");
            CachePublishAttempt[] attempts = CopyAttempts(context.Attempts);
            context.Check("retry-then-published", joined && publicationFailure is null && attempts.Length is >= 2 and <= 6 &&
                attempts[^1].Status == "published" && attempts[^1].HResult == 0 && attempts[..^1].All(x => x.Status == "retry" && IsTransient(x)));
            context.Check("attempt-clocks-and-sequence", ValidAttempts(attempts));
            var refusal = context.Snapshots.FirstOrDefault(x => x.Stage == "refusal-while-held");
            context.Check("pending-held-final-absent-until-release", refusal is not null && refusal.TemporaryExists && !refusal.DestinationExists && Equal(refusal.TemporaryFiles, context.ExpectedCandidateFiles));
            var after = context.Snapshots.FirstOrDefault(x => x.Stage == "after-publication");
            context.Check("exact-atomic-published-bytes", after is not null && !after.TemporaryExists && after.DestinationExists && Equal(after.DestinationFiles, context.ExpectedCandidateFiles));
            context.Check("handle-release-after-actual-refusal", context.Handle is { Closed: true, ReleaseStarted: not null } &&
                context.ObservedRefusal is not null && context.Handle.ReleaseStarted >= context.ObservedRefusal.ObservedAt &&
                context.ObservedRefusal.ObservedAt >= context.ObservedRefusal.Attempt.Completed);
        }
        catch (Exception error) { context.Exception = Error(error); context.Check("control-execution", false, error.ToString()); }
        finally
        {
            if (held is not null && !held.IsClosed) Release(context, held);
            if (publisher is not null && !joined && publisher.IsAlive)
            {
                joined = publisher.Join(CoordinationTimeoutMilliseconds);
                context.Diagnostics.Add(joined ? "Publisher joined during HANDLE-release cleanup." : "Publisher remained live after bounded cleanup join; process termination will end this background control.");
            }
        }
        return context.Finish();
    }

    private static CachePublicationControl HeldExhaustion(string evidence)
    {
        var context = CreateControl(evidence, "held-exhaustion", false);
        SafeFileHandle? held = null;
        try
        {
            held = OpenDirectory(context);
            context.Snapshot("before");
            try { AtomicCachePublication.Publish(context.Temporary, context.Destination, context.Attempts); }
            catch (Exception error) { context.Exception = Error(error); }
            context.Snapshot("after-failure-while-held");
            var attempts = CopyAttempts(context.Attempts);
            context.Check("six-attempt-exhaustion", attempts.Length == 6 && attempts[..^1].All(x => x.Status == "retry" && IsTransient(x)) && attempts[^1].Status == "exhausted" && IsTransient(attempts[^1]));
            context.Check("exhaustion-structured-error", context.Exception?.Code == "CACHE_PUBLISH_FAILED");
            context.Check("attempt-clocks-and-sequence", ValidAttempts(attempts));
            var whileHeld = context.Snapshots[^1];
            context.Check("pending-bytes-held-final-absent", !held.IsClosed && whileHeld.TemporaryExists && !whileHeld.DestinationExists && Equal(whileHeld.TemporaryFiles, context.ExpectedCandidateFiles));
            Release(context, held);
            context.Snapshot("after-release");
            var after = context.Snapshots[^1];
            context.Check("pending-still-held-after-release", after.TemporaryExists && !after.DestinationExists && Equal(after.TemporaryFiles, context.ExpectedCandidateFiles));
            context.Check("handle-held-through-last-refusal", context.Handle is { Closed: true, ReleaseStarted: not null } && attempts.Length == 6 && context.Handle.ReleaseStarted >= attempts[^1].Completed);
        }
        catch (Exception error) { context.Exception = Error(error); context.Check("control-execution", false, error.ToString()); }
        finally { if (held is not null && !held.IsClosed) Release(context, held); }
        return context.Finish();
    }

    private static CachePublicationControl ExistingDestination(string evidence)
    {
        var context = CreateControl(evidence, "existing-destination", true);
        try
        {
            context.Snapshot("before");
            try { AtomicCachePublication.Publish(context.Temporary, context.Destination, context.Attempts); }
            catch (Exception error) { context.Exception = Error(error); }
            context.Snapshot("after-rejection");
            var attempts = CopyAttempts(context.Attempts);
            context.Check("single-nontransient-rejection", attempts.Length == 1 && attempts[0].Status == "rejected" && !IsTransient(attempts[0]));
            context.Check("original-error-propagated", context.Exception is not null && context.Exception.Code is null &&
                context.Exception.Type is "System.IO.IOException" or "System.UnauthorizedAccessException" && attempts.Length == 1 && context.Exception.HResult == attempts[0].HResult);
            context.Check("attempt-clocks-and-sequence", ValidAttempts(attempts));
            var after = context.Snapshots[^1];
            context.Check("both-original-byte-sets-held", after.TemporaryExists && after.DestinationExists &&
                Equal(after.TemporaryFiles, context.ExpectedCandidateFiles) && Equal(after.DestinationFiles, context.ExpectedDestinationFiles));
        }
        catch (Exception error) { context.Exception = Error(error); context.Check("control-execution", false, error.ToString()); }
        return context.Finish();
    }

    private static ControlContext CreateControl(string evidence, string name, bool destinationExists)
    {
        string directory = Path.Combine(evidence, name);
        GameFormat.NewDirectory(directory);
        var context = new ControlContext(name, Path.Combine(directory, ".pending"), Path.Combine(directory, "published"));
        context.ExpectedCandidateFiles = WriteCompleted(context.Temporary, name, "candidate", 1025, 37, 11);
        if (destinationExists) context.ExpectedDestinationFiles = WriteCompleted(context.Destination, name, "existing", 513, 19, 7);
        return context;
    }

    private static CachePublicationExpectedFile[] WriteCompleted(string directory, string name, string label, int length, int multiplier, int offset)
    {
        Directory.CreateDirectory(Path.Combine(directory, "nested"));
        (string Path, byte[] Bytes)[] files =
        [
            ("manifest.json", Encoding.UTF8.GetBytes($"{{\"schemaVersion\":1,\"control\":\"{name}\",\"payload\":\"{label}\"}}\n")),
            ("cooked.bin", Enumerable.Range(0, length).Select(x => unchecked((byte)(x * multiplier + offset))).ToArray()),
            ("nested/dependency.txt", Encoding.UTF8.GetBytes($"immutable-dependency-for-{name}-{label}\n"))
        ];
        foreach (var file in files) File.WriteAllBytes(Path.Combine(directory, file.Path.Replace('/', Path.DirectorySeparatorChar)), file.Bytes);
        return files.OrderBy(x => x.Path, StringComparer.Ordinal).Select(x => new CachePublicationExpectedFile(x.Path, x.Bytes.LongLength, GameFormat.Hash(x.Bytes), Convert.ToBase64String(x.Bytes))).ToArray();
    }

    private static SafeFileHandle OpenDirectory(ControlContext context)
    {
        long opened = Stopwatch.GetTimestamp();
        SafeFileHandle handle = CreateFile(context.Temporary, DirectoryReadAccess, FileShareReadWrite, 0, OpenExisting, FileFlagBackupSemantics, 0);
        int error = Marshal.GetLastPInvokeError();
        context.Handle = new(context.Temporary, handle.DangerousGetHandle().ToInt64(), DirectoryReadAccess, FileShareReadWrite, OpenExisting, FileFlagBackupSemantics, error, opened, null, null, false);
        if (handle.IsInvalid) { handle.Dispose(); throw new Win32Exception(error, "CreateFileW directory HANDLE failed."); }
        context.Check("real-directory-handle-without-share-delete", !handle.IsInvalid && (FileShareReadWrite & 4) == 0 && context.Handle.RawValue is not (0 or -1));
        return handle;
    }

    private static void Release(ControlContext context, SafeFileHandle handle)
    {
        long started = Stopwatch.GetTimestamp();
        handle.Dispose();
        context.Handle = context.Handle! with { ReleaseStarted = started, Released = Stopwatch.GetTimestamp(), Closed = handle.IsClosed };
    }

    private static CachePublishAttempt[] CopyAttempts(List<CachePublishAttempt> attempts) { lock (attempts) return attempts.ToArray(); }
    private static bool IsTransient(CachePublishAttempt attempt) => (attempt.HResult & unchecked((int)0xffff0000)) == unchecked((int)0x80070000) && (attempt.HResult & 0xffff) is 5 or 32 or 33;
    private static bool ValidAttempts(CachePublishAttempt[] attempts) => attempts.Length is >= 1 and <= 6 && attempts.Select((x, i) =>
        x.Attempt == i + 1 && x.Started > 0 && x.Completed >= x.Started && x.Frequency == Stopwatch.Frequency &&
        (i == 0 || x.Started >= attempts[i - 1].Completed)).All(x => x);
    private static CachePublicationError? Error(Exception? error) => error is null ? null : new(error.GetType().FullName ?? error.GetType().Name, error.HResult, (error as GameException)?.Code, error.Message);
    private static bool Equal(CachePublicationFile[] actual, CachePublicationExpectedFile[] expected) => actual.Length == expected.Length && actual.Zip(expected).All(x => x.First.Path == x.Second.Path && x.First.Bytes == x.Second.Bytes && x.First.Sha256 == x.Second.Sha256);
    private static CachePublicationFile[] Inventory(string directory) => !Directory.Exists(directory) ? [] : Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Select(path =>
        new CachePublicationFile(Path.GetRelativePath(directory, path).Replace('\\', '/'), new FileInfo(path).Length, GameFormat.Hash(File.ReadAllBytes(path)))).OrderBy(x => x.Path, StringComparer.Ordinal).ToArray();

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, nint securityAttributes, uint creationDisposition, uint flagsAndAttributes, nint templateFile);

    private sealed class ControlContext(string name, string temporary, string destination)
    {
        internal string Name { get; } = name;
        internal string Temporary { get; } = temporary;
        internal string Destination { get; } = destination;
        internal long Started { get; } = Stopwatch.GetTimestamp();
        internal List<CachePublishAttempt> Attempts { get; } = [];
        internal List<CachePublicationSnapshot> Snapshots { get; } = [];
        internal List<GameCheck> Checks { get; } = [];
        internal List<string> Diagnostics { get; } = [];
        internal CachePublicationHandle? Handle { get; set; }
        internal CachePublicationRefusal? ObservedRefusal { get; set; }
        internal CachePublicationError? Exception { get; set; }
        internal CachePublicationExpectedFile[] ExpectedCandidateFiles { get; set; } = [];
        internal CachePublicationExpectedFile[] ExpectedDestinationFiles { get; set; } = [];
        internal void Check(string suffix, bool passed, string detail = "") => Checks.Add(new("cache-publication-" + Name + "-" + suffix, passed, detail));
        internal void Snapshot(string stage) => Snapshots.Add(new(stage, Stopwatch.GetTimestamp(), Directory.Exists(Temporary), Directory.Exists(Destination), Inventory(Temporary), Inventory(Destination)));
        internal CachePublicationControl Finish() => new(Name, Checks.All(x => x.Passed) ? "passed" : "failed", Temporary, Destination, Started,
            Stopwatch.GetTimestamp(), Stopwatch.Frequency, Handle, ObservedRefusal, Exception, CopyAttempts(Attempts), ExpectedCandidateFiles,
            ExpectedDestinationFiles, Snapshots.ToArray(), Checks.ToArray(), Diagnostics.ToArray());
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(CachePublicationReport))]
internal partial class CachePublicationJson : JsonSerializerContext;
