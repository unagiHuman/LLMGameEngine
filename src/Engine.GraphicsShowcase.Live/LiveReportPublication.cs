using System.Diagnostics;
using System.Text;

namespace Engine.Rendering.PipelineProbe;

internal sealed record LiveReportPublicationReceipt(int Attempts, double Milliseconds);

/// <summary>Publish one immutable report in its destination directory. Only a demonstrated
/// Windows sharing collision is retried; permission, read-only and disk failures stay failures.</summary>
internal static class LiveReportPublication
{
    internal const int MaximumRetryMilliseconds = 500;
    private static readonly UTF8Encoding Utf8 = new(false);

    internal static LiveReportPublicationReceipt Publish(string file, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        ArgumentNullException.ThrowIfNull(text);
        file = Path.GetFullPath(file);
        string pending = file + "." + Guid.NewGuid().ToString("N") + ".pending";
        var clock = Stopwatch.StartNew();
        int attempts = 0;
        try
        {
            // A fresh name prevents readers of an earlier pending report from blocking this write.
            File.WriteAllText(pending, text, Utf8);
            for (;;)
            {
                attempts++;
                try
                {
                    if (File.Exists(file)) File.Replace(pending, file, null);
                    else File.Move(pending, file, overwrite: false);
                    return new(attempts, clock.Elapsed.TotalMilliseconds);
                }
                catch (Exception error) when (SharingCollision(error, file))
                {
                    long remaining = MaximumRetryMilliseconds - clock.ElapsedMilliseconds;
                    if (remaining <= 0) throw;
                    Thread.Sleep((int)Math.Min(10, remaining));
                }
            }
        }
        finally
        {
            // Keep the publication error if even deletion of our own pending file is blocked.
            // Successful replacement consumes pending; it never rewrites or deletes the old target.
            try { File.Delete(pending); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static bool SharingCollision(Exception error, string file)
    {
        if (error is not (IOException or UnauthorizedAccessException)) return false;
        int code = error.HResult & 0xffff;
        if (code is 32 or 33) return true;
        if (code != 5 || !OperatingSystem.IsWindows()) return false;
        // Move/Replace can surface AccessDenied for a held destination. Do not infer a
        // collision from AccessDenied alone: a real access/read-only failure must escape.
        try
        {
            if ((File.GetAttributes(file) & FileAttributes.ReadOnly) != 0) return false;
            using var probe = new FileStream(file, FileMode.Open, FileAccess.ReadWrite,
                FileShare.ReadWrite | FileShare.Delete);
            return false;
        }
        catch (Exception probeError) when (probeError is IOException or UnauthorizedAccessException)
        {
            return (probeError.HResult & 0xffff) is 32 or 33;
        }
    }
}
