using System.Globalization;
using System.Text;

namespace Engine.Rendering.Vulkan;

// Opt-in process receipt for standard distribution verification. This tracks only
// these engine owners, not arbitrary game allocations or third-party GPU objects.
internal static class DistributionResourceAudit
{
    private static readonly string? PathName = Environment.GetEnvironmentVariable("ENGINE_DISTRIBUTION_RESOURCE_RECEIPT");
    private static string? firstPresentPath = Environment.GetEnvironmentVariable("ENGINE_DISTRIBUTION_FIRST_PRESENT");
    private static readonly object Gate = new();
    private static long rendererCreated, rendererLive, presenterCreated, presenterLive, failures;
    static DistributionResourceAudit()
    {
        if (!string.IsNullOrWhiteSpace(PathName)) AppDomain.CurrentDomain.ProcessExit += (_, _) => WriteReceipt();
    }
    internal static bool Enabled => !string.IsNullOrWhiteSpace(PathName);
    internal static void FirstPresent()
    {
        if (!Enabled || Interlocked.Exchange(ref firstPresentPath, null) is not { } path) return;
        // Stopwatch uses the same performance counter as the Windows verification process.
        long timestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        File.WriteAllText(path + ".tmp", timestamp.ToString(CultureInfo.InvariantCulture));
        File.Move(path + ".tmp", path);
    }
    internal static void RendererStarted() { if (!Enabled) return; lock (Gate) { rendererCreated++; rendererLive++; } }
    internal static void PresenterStarted() { if (!Enabled) return; lock (Gate) { presenterCreated++; presenterLive++; } }
    internal static void RendererFinished(long live, long bytes, bool poisoned)
    { if (!Enabled) return; lock (Gate) { if (live != 0 || bytes != 0 || poisoned) failures++; rendererLive--; } }
    internal static void PresenterFinished(long live, long bytes, long opened, long closed, bool deviceDestroyed, int idleResult)
    { if (!Enabled) return; lock (Gate) { if (live != 0 || bytes != 0 || opened != closed || !deviceDestroyed || idleResult != 0) failures++; presenterLive--; } }
    private static void WriteReceipt()
    {
        if (!Enabled) return;
        try
        {
            lock (Gate)
            {
                string json=FormattableString.Invariant($"{{\"schemaVersion\":1,\"rendererCreated\":{rendererCreated},\"rendererLive\":{rendererLive},\"presenterCreated\":{presenterCreated},\"presenterLive\":{presenterLive},\"failures\":{failures}}}");
                using var file=new FileStream(PathName!,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
                file.Write(Encoding.UTF8.GetBytes(json));
            }
        }
        catch (Exception) { /* The verifier rejects an absent or invalid receipt. */ }
    }
}
