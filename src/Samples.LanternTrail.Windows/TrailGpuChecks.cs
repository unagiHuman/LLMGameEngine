using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.PipelineProbe;
using Samples.LanternTrail;

namespace Samples.LanternTrail.Windows;

internal static class TrailGpuChecks
{
    internal static void Run(TrailRuntime runtime, TrailWindow window, string output)
    {
        var checks = new List<object>(); var samples = new List<object>(); string status = "failed"; string? failure = null;
        long seq = 0;
        void Check(bool ok, string name) { checks.Add(new { name, passed = ok }); if (!ok) throw new InvalidOperationException(name); }
        TrailWindow.Response Edit(string action, TrailLook? look = null, long? revision = null) =>
            window.Apply(new(++seq, action, look, ExpectedRevision: revision ?? runtime.Revision));
        void Key(int key, bool down) => NativeDemo.Send((nint)long.Parse(window.View.Window.ParentHandle, NumberStyles.HexNumber), down ? 0x100u : 0x101u, (nuint)key, 0);
        void Press(int key) { Key(key, true); Key(key, false); window.Draw(); }
        string CaptureView()
        {
            var reply = window.Draw(capture: true);
            return TrailRuntime.Hash(File.ReadAllBytes(reply.CapturePath ?? throw new IOException("CAPTURE_PATH")));
        }
        try
        {
            byte[] start = runtime.Game.World.Save();
            window.Draw();
            Check(window.View.Window.ParentVisible && window.View.Window.ImageVisible, "existing Showcase GPU window is visible");
            Key(68, true); window.Draw();
            for (int i = 0; i < 8; i++) { window.Advance(); window.Draw(); }
            Key(68, false); window.Draw();
            Check(runtime.Game.Capture().Get("player").Read(runtime.Game.State.X) > 0, "consumer WM_KEYDOWN feeds fixed-tick public Logic input and GPU display");
            runtime.Game.World.Restore(start);
            Check(window.View.OrdinaryMappedBytes == 0 && window.View.OrdinaryCopyCount == 0 && window.View.ConsumerImageBytes == 0,
                "ordinary producer and consumer perform zero image readback or CPU image transfer");
            string day = CaptureView();
            runtime.Capture("shared-reference", native1080: true);
            Check(day == TrailRuntime.Hash(File.ReadAllBytes(Path.Combine(output, "captures/shared-reference/color.png"))),
                "explicit presented 1080p pixels equal the fixed-condition offscreen reference");
            runtime.Capture("day-close", close: true, native1080: true);
            long stale = runtime.Revision;
            Press(50);
            long frozen = runtime.Game.World.Tick; window.Advance(new(1, 0)); window.Draw();
            Check(runtime.Shown == TrailLook.Night && runtime.Game.World.Tick == frozen, "keyboard night preview freezes simulation");
            string night = CaptureView(); Check(day != night, "preview changes real shared-display pixels");
            var save = runtime.Game.World.Save(); int cooks = runtime.CookCount, replacements = window.View.Replacements;
            long revision = runtime.Revision; Guid connection = window.View.ConnectionId;
            foreach (long old in new[] { stale, -1, long.MaxValue })
                Check(Edit("preview", TrailLook.Day, old) is { Status: "rejected", Reason: { } reason } && reason.StartsWith("STALE_REVISION"), "stale or future revision rejected: " + old);
            Check(window.Apply(new(++seq, "accept")) is { Status: "rejected", Reason: "EXPECTED_REVISION_REQUIRED" }, "edit requires expectedRevision");
            Check(Edit("inspect") is { Status: "applied" } && window.Apply(new(seq, "revert", ExpectedRevision: revision)).Status == "duplicate",
                "sequence deduplication remains separate from revision validation");
            Check(runtime.Revision == revision && runtime.CookCount == cooks && window.View.Replacements == replacements && runtime.Game.World.Save().SequenceEqual(save),
                "rejected edits do not cook, reconnect, advance or mutate game and appearance");
            Check(Edit("preview", TrailLook.Day with { Id = "invalid", Tint = new(float.NaN, 1, 1, 1) }).Status == "rejected"
                && runtime.Revision == revision && window.View.ConnectionId == connection && runtime.Game.World.Save().SequenceEqual(save), "invalid candidate retains current display and game");
            try { window.View.Replace(runtime.Package(), runtime.Frame(), rejectImport: true); throw new InvalidOperationException("IMPORT_WAS_ACCEPTED"); }
            catch (RenderContractException e) when (e.Message.StartsWith("GPU_VIEW_IMPORT_REJECTED")) { }
            Check(window.View.ConnectionId == connection && CaptureView() == night && runtime.Revision == revision, "actual consumer import rejection retains exact old pixels and connection");
            Press(8); Check(runtime.Shown == TrailLook.Day && CaptureView() == day, "keyboard revert restores exact original 1080p pixels");

            File.WriteAllText(Path.Combine(output, "request.json"), JsonSerializer.Serialize(new TrailWindow.Request(++seq, "preview", TrailLook.Night, ExpectedRevision: runtime.Revision), TrailRuntime.Json));
            window.ReadRequest();
            Check(runtime.Shown == TrailLook.Night && Edit("accept").Status == "applied" && !runtime.Pending, "JSON preview and accept persist the new appearance");
            File.WriteAllText(Path.Combine(output, "request.json"), JsonSerializer.Serialize(new TrailWindow.Request(++seq, "capture", Name: "request-capture"), TrailRuntime.Json));
            window.ReadRequest(); Check(File.Exists(Path.Combine(output, "captures/request-capture/receipt.json")), "JSON Capture remains explicit and records matching metadata");
            Check(Edit("resume").Status == "applied", "explicit resume after capture");
            Press(32); frozen = runtime.Game.World.Tick; window.Advance(new(1, 0));
            Check(runtime.Game.World.Tick == frozen, "Space pauses the producer"); Press(32);

            var tape = new List<TrailInput>(); var reference = new TrailGame();
            foreach (var target in TrailGame.ItemPositions) TrailChecks.Drive(reference, target.X, target.Z, trace: tape);
            TrailChecks.Drive(reference, 0, 3500, trace: tape);
            runtime.Game.World.Restore(start);
            foreach (var input in tape) { window.Advance(input); window.Draw(); }
            Check(runtime.Game.World.Save().SequenceEqual(reference.World.Save()) && runtime.Game.Capture().Get("progress").Read(runtime.Game.State.Won),
                "input tape reaches collection, open gate and victory through ordinary GPU presentation");
            runtime.Capture("victory", native1080: true);
            File.WriteAllText(Path.Combine(output, "input-trace.json"), JsonSerializer.Serialize(tape, TrailRuntime.Json));

            // Separate short full-loop measurement: restore, then move through the game, without Capture or edits.
            runtime.Game.World.Restore(start);
            const int warmup = 24, measured = 120;
            for (int i = 0; i < warmup + measured; i++)
            {
                var clock = Stopwatch.StartNew();
                window.Advance(tape[i % tape.Count]); double logic = clock.Elapsed.TotalMilliseconds;
                var reply = window.Draw(); double total = clock.Elapsed.TotalMilliseconds;
                if (i >= warmup) samples.Add(new { frame = i - warmup, sequence = reply.Release!.Sequence, connectionId = reply.Release.ConnectionId,
                    tick = runtime.Game.World.Tick, totalMilliseconds = total, logicMilliseconds = logic,
                    drawShareIpcPresentMilliseconds = total - logic, consumerTiming = reply.FrameTiming, native = window.View.Resources });
            }
            Check(window.View.OrdinaryMappedBytes == 0 && window.View.OrdinaryCopyCount == 0 && window.View.ConsumerImageBytes == 0,
                "ordinary frames still transfer zero CPU image bytes after Capture and reconnects");
            File.WriteAllText(Path.Combine(output, "ordinary-profile.json"), JsonSerializer.Serialize(new { width = 1920, height = 1080, warmup, measured,
                scope = "Fixed64Hz one input step per frame, scene binding, GPU draw/share, IPC and consumer Present retirement receipt; no pacing or Capture. Startup/edits excluded. Not physical scanout or a sustained60FPS certification.", samples }, TrailRuntime.Json));
            File.WriteAllText(Path.Combine(output, "inspect.json"), JsonSerializer.Serialize(runtime.Inspect(), TrailRuntime.Json));
            status = "passed";
        }
        catch (Exception e) { failure = e.ToString(); Console.Error.WriteLine(e); }
        finally
        {
            window.Dispose(); runtime.Dispose();
            var view = window.View;
            bool reclaimed = view.Consumer is { Live: 0, AllocationBytes: 0 } consumer && consumer.Created == consumer.Destroyed && consumer.NtHandlesOpened == consumer.NtHandlesClosed
                && view.Producers.Concat(runtime.Teardowns).All(r => r.Live == 0 && r.AllocationBytes == 0 && r.Created == r.Destroyed)
                && view.Sharing.All(r => r.ExportHandlesOpened == r.ExportHandlesClosed && r.ProcessHandlesOpened == r.ProcessHandlesClosed && r.RemoteHandlesDuplicated == r.RemoteHandlesAdopted + r.RemoteHandlesRevoked);
            checks.Add(new { name = "all producer, consumer and duplicated NT resources reclaimed", passed = reclaimed });
            if (!reclaimed) { status = "failed"; failure ??= "GPU_VIEW_RESOURCES_REMAIN"; }
            File.WriteAllText(Path.Combine(output, "gpu-report.json"), JsonSerializer.Serialize(new { status, failure, checks, view.OrdinaryFrames,
                view.OrdinaryMappedBytes, view.OrdinaryCopyCount, view.ConsumerImageBytes, view.Replacements, runtime.CaptureCount }, TrailRuntime.Json));
        }
        if (status != "passed") throw new InvalidOperationException("GPU_GAME_VERIFICATION_FAILED: " + failure);
    }
}
