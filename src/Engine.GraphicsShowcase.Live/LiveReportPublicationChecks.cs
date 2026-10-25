using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Engine.Rendering.PipelineProbe;

/// <summary>Four small filesystem cases only; no compiler, Shader, Device or window.</summary>
internal static class LiveReportPublicationChecks
{
    internal static int Run(string output)
    {
        output = Path.GetFullPath(output);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        string file = Path.Combine(output, "live.json");
        var checks = new List<string>();
        void Check(bool passed, string name)
        {
            if (!passed) throw new InvalidOperationException(name);
            checks.Add(name);
        }
        try
        {
            var initial = LiveReportPublication.Publish(file, "initial");
            Check(initial.Attempts == 1 && File.ReadAllText(file) == "initial", "first publication creates the exact report");
            using (var reader = new FileStream(file, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete))
            {
                var receipt = LiveReportPublication.Publish(file, "shared-delete");
                Check(receipt.Attempts == 1 && File.ReadAllText(file) == "shared-delete", "delete-sharing reader permits immediate atomic replacement");
                var bytes = new byte[checked((int)reader.Length)]; reader.ReadExactly(bytes);
                Check(Encoding.UTF8.GetString(bytes) == "initial", "old reader retains its original immutable report");
            }

            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("The transient sharing cases require Windows.");
            using (var blocker = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var release = Task.Run(() => { Thread.Sleep(40); blocker.Dispose(); });
                try
                {
                    var receipt = LiveReportPublication.Publish(file, "released-blocker");
                    Check(receipt.Attempts > 1 && File.ReadAllText(file) == "released-blocker", "short sharing blocker is released and the complete new report is published");
                }
                finally { release.GetAwaiter().GetResult(); }
            }

            string retained = File.ReadAllText(file);
            using (var blocker = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                bool failed = false; var clock = Stopwatch.StartNew();
                try { LiveReportPublication.Publish(file, "must-not-appear"); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    failed = true;
                    Check((error.HResult & 0xffff) is 5 or 32 or 33, "persistent blocker preserves its access or sharing error");
                }
                Check(failed && clock.ElapsedMilliseconds >= LiveReportPublication.MaximumRetryMilliseconds
                    && clock.ElapsedMilliseconds < 3000, "persistent sharing blocker fails at the bounded retry deadline");
                Check(File.ReadAllText(file) == retained, "failed publication preserves the previous target bytes");
            }

            var attributes = File.GetAttributes(file);
            File.SetAttributes(file, attributes | FileAttributes.ReadOnly);
            try
            {
                bool failed = false; var clock = Stopwatch.StartNew();
                try { LiveReportPublication.Publish(file, "must-not-replace-readonly"); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    failed = true;
                    Check((error.HResult & 0xffff) == 5, "read-only target preserves AccessDenied rather than classifying it as a lock");
                }
                Check(failed && clock.ElapsedMilliseconds < LiveReportPublication.MaximumRetryMilliseconds,
                    "permanent read-only denial is not retried");
                Check(File.ReadAllText(file) == retained, "read-only denial retains the old target bytes");
            }
            finally { File.SetAttributes(file, attributes); }
            Check(Directory.GetFiles(output, "*.pending").Length == 0, "owned pending reports are reclaimed");
            Save(output, "passed", checks, null);
            Console.WriteLine("report publication checks: " + checks.Count); return 0;
        }
        catch (Exception error)
        {
            Save(output, "failed", checks, error.ToString());
            Console.Error.WriteLine(error); return 1;
        }
    }

    private static void Save(string output, string status, List<string> checks, string? error)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteString("status", status);
            writer.WriteStartArray("checks"); foreach (var check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
            if (error is null) writer.WriteNull("failure"); else writer.WriteString("failure", error);
            writer.WriteEndObject(); writer.Flush();
        }
        File.WriteAllBytes(Path.Combine(output, "checks.json"), stream.ToArray());
    }
}
