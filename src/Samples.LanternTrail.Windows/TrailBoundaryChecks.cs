using System.Globalization;
using System.Text.Json;
using Engine.Rendering.PipelineProbe;

namespace Samples.LanternTrail.Windows;

internal static class TrailBoundaryChecks
{
    internal static void Run(TrailRuntime runtime, TrailWindow window, string output)
    {
        var results = new List<object>(); string status = "failed"; string? failure = null;
        void Check(bool ok, string name) { results.Add(new { name, passed = ok }); if (!ok) throw new InvalidOperationException(name); }
        nint hwnd = (nint)long.Parse(window.View.Window.ParentHandle, NumberStyles.HexNumber);
        void Key(int key, bool down) => NativeDemo.Send(hwnd, down ? 0x100u : 0x101u, (nuint)key, 0);
        void Tap(int key) { Key(key, true); Key(key, false); }
        try
        {
            window.Draw();
            Tap(50); Tap(13); var ordered = window.Draw();
            Check(runtime.Accepted == Samples.LanternTrail.TrailLook.Night && !runtime.Pending && window.Playback.State == "running"
                && ordered.Input!.Events.Where(e => e.Kind == "press").Select(e => e.Key).SequenceEqual([50, 13]), "one batch preserves 2 then Enter and accepts night");
            Tap(32); Tap(32); window.Draw(); Check(window.Playback.State == "running", "two Space taps in one batch toggle twice");
            Key(32, true); NativeDemo.Send(hwnd, 0x100, 32, (nint)(1L << 30)); Key(32, false); window.Draw(); Check(window.Playback.State == "paused", "held-key autorepeat is suppressed");
            Tap(32); window.Draw();
            Tap(32); NativeDemo.Send(hwnd, 0x1c, 0, 0); Tap(32); window.Draw();
            long tick = runtime.Game.World.Tick; window.Advance(new(1, 0));
            Check(window.Playback == ("paused", "focus-lost") && runtime.Game.World.Tick == tick, "Space then focus loss stays paused despite a subsequent stale key");
            Check(window.Apply(new(1, "resume", ExpectedRevision: runtime.Revision)).Reason == "FOCUS_REQUIRED", "JSON cannot resume an inactive window");
            NativeDemo.Send(hwnd, 0x1c, 1, 0); window.Draw();
            Check(window.Playback.State == "paused", "focus regain does not automatically resume");
            Check(window.Apply(new(2, "resume", ExpectedRevision: runtime.Revision)).Status == "applied", "explicit resume after focus regain");
            Tap(50); window.Draw();
            using (var inspect = JsonDocument.Parse(JsonSerializer.Serialize(runtime.Inspect(), TrailRuntime.Json)))
                Check(!runtime.Pending && inspect.RootElement.GetProperty("playbackState").GetString() == "previewing"
                    && inspect.RootElement.GetProperty("pauseReason").GetString() == "preview", "Inspect distinguishes same-look preview from appearance Pending");
            Tap(13); window.Draw();
            byte[] save = runtime.Game.World.Save(); Guid connection = window.View.ConnectionId;
            var before = window.Draw(capture: true); byte[] pixels = File.ReadAllBytes(before.CapturePath!);
            long heartbeats = window.View.Heartbeats;
            using (window.View.Work("preparing"))
            {
                Check(window.View.ConnectionState == "preparing", "Inspect exposes preparing connection state");
                Thread.Sleep(35000); // Deliberately exceeds the unchanged ordinary thirty-second peer timeout.
            }
            Check(window.View.Heartbeats - heartbeats >= 10 && window.View.ConnectionId == connection && runtime.Game.World.Save().SequenceEqual(save), "bounded heartbeats preserve old connection and Save through 35-second preparation");
            var after = window.Draw(capture: true);
            Check(pixels.SequenceEqual(File.ReadAllBytes(after.CapturePath!)), "old shared image survives long preparation exactly");
            foreach (string fault in new[] { "exit-after-adoption", "bad-json-after-adoption", "missing-release", "missing-reply" })
            {
                string folder = Path.Combine(output, fault);
                var view = new TrailGpuView(runtime.Package(), runtime.Frame(), folder, TimeSpan.FromSeconds(3));
                bool disconnected = false;
                try
                {
                    if (fault.Contains("adoption")) view.Replace(runtime.Package(), runtime.Frame(), testFault: fault);
                    else view.Present(runtime.Frame(), "Fault probe", testFault: fault);
                }
                catch (TrailGpuView.DisconnectedException) { disconnected = view.ConsumerExited; }
                finally { view.Dispose(); }
                using var receipt = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "resources.json")));
                var order = receipt.RootElement.GetProperty("retirementOrder").EnumerateArray().Select(e => e.GetString()).ToArray();
                Check(disconnected && Array.IndexOf(order, "consumer-exit-confirmed") >= 0
                    && Array.IndexOf(order, "consumer-exit-confirmed") < Array.IndexOf(order, "producer-retired")
                    && view.Producers.All(p => p.Live == 0 && p.AllocationBytes == 0 && p.Created == p.Destroyed), fault + ": consumer exit precedes producer retirement");
            }
            status = "passed";
        }
        catch (Exception e) { failure = e.ToString(); Console.Error.WriteLine(e); }
        finally
        {
            window.Dispose(); runtime.Dispose();
            File.WriteAllText(Path.Combine(output, "boundary-report.json"), JsonSerializer.Serialize(new { status, failure, results,
                scope = "Ordered input, actual35s lease, fatal protocol fault retirement; killed child resources retire via process exit, not a fabricated native teardown receipt" }, TrailRuntime.Json));
        }
        if (status != "passed") throw new InvalidOperationException("BOUNDARY_VERIFICATION_FAILED: " + failure);
    }
}
