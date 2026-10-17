using System.Numerics;
using System.Diagnostics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.PipelineProbe;
using Engine.Rendering.Vulkan;
using Engine.Simulation.Authoring;
using Samples.LanternTrail;

namespace Samples.LanternTrail.Windows;

internal static class TrailChecks
{
    internal static void Run(TrailRuntime runtime, string output)
    {
        var results = new List<object>();
        void Check(bool ok, string name)
        {
            results.Add(new { name, passed = ok });
            if (!ok) throw new InvalidOperationException(name);
        }
        string status = "failed"; string? failure = null;
        try
        {
            var walking = new TrailGame(false); var dashing = new TrailGame(true);
            for (int i = 0; i < 8; i++) { walking.Step(new(1, 0, true)); dashing.Step(new(1, 0, true)); }
            Check(dashing.Capture().Get("player").Read(dashing.State.X) == 2 * walking.Capture().Get("player").Read(walking.State.X), "movement slot alone adds dash");
            Check(walking.Recipe.Describe().Rules.Skip(1).Select(r => r.Id).SequenceEqual(dashing.Recipe.Describe().Rules.Skip(1).Select(r => r.Id)), "collection and goal rules are unchanged by movement replacement");
            var blocked = new TrailGame(); Drive(blocked, 0, 3500, stopAtBlocked: true);
            Check(blocked.Capture().Get("player").Read(blocked.State.Z) <= 2600 && !blocked.Capture().Get("progress").Read(blocked.State.Won), "closed gate blocks exit");
            byte[] saved = walking.World.Save(); var frozen = walking.Capture();
            walking.Step(new(-1, 0)); walking.World.Restore(saved);
            Check(saved.SequenceEqual(walking.World.Save()) && frozen.Get("player").Read(walking.State.X) == 512, "save replay and independent typed capture");
            walking.Step(new(1, 0));
            Check(walking.Capture().Get("player").Read(walking.State.X) == 576, "host input resolves logical identity after Restore");
            byte[] beforeBadInput = walking.World.Save();
            try { walking.Step(new(2, 0)); throw new InvalidOperationException("invalid input accepted"); }
            catch (ArgumentOutOfRangeException) { Check(beforeBadInput.SequenceEqual(walking.World.Save()), "invalid input does not advance or mutate game"); }

            var game = runtime.Game; var s = game.State;
            var initial = game.World.Save();
            runtime.Capture("day-overview", native1080: true);
            runtime.Capture("day-close", close: true, native1080: true);
            var day = runtime.Capture("before");
            long tick = game.World.Tick;
            Check(runtime.Preview(TrailLook.Night), "night common plan applies to GPU");
            var night = runtime.Capture("candidate");
            runtime.Capture("night-overview", native1080: true);
            runtime.Capture("night-close", close: true, native1080: true);
            Check(!day.SequenceEqual(night) && initial.SequenceEqual(game.World.Save()) && game.World.Tick == tick, "look changes actual pixels without changing simulation");
            Check(runtime.Revert() && day.SequenceEqual(runtime.Capture("reverted")), "revert restores exact same-frame image");
            Check(runtime.Preview(TrailLook.Night), "preview can be retried"); runtime.Commit();
            Check(runtime.Accepted == TrailLook.Night && !runtime.Pending, "accept commits the selected appearance");
            byte[] accepted = runtime.Package(); long revision = runtime.Session.Revision;
            var rejectedLook = TrailLook.Day with { Id = "invalid-tint", Tint = new(float.NaN, 1, 1, 1) };
            Check(!runtime.Preview(rejectedLook) && runtime.Shown == TrailLook.Night && runtime.Session.Revision == revision
                && accepted.SequenceEqual(runtime.Package()) && initial.SequenceEqual(game.World.Save()), "invalid look retains accepted renderer and game");
            Check(night.SequenceEqual(runtime.Capture("after-rejection")), "rejected candidate retains exact accepted pixels");
            int cooks = runtime.CookCount;
            runtime.Session.Draw(runtime.Frame());
            Check(runtime.CookCount == cooks && runtime.Session.LastReadbackObservation() is { HostMappedBytes: 0 }, "game-state Draw needs no Cook or image readback");
            var frame = runtime.Frame(); var declaration = runtime.Plan(runtime.Shown);
            Check(RenderSceneDocument.Check(frame.Scene, declaration, "windows", shadowEnabled: true).CanExecute, "game scene uses the common plan contract");
            var ios = RenderTargetSupport.Check(declaration, "ios");
            Check(!ios.CanExecute && ios.Diagnostics.Length > 0, "unsupported target returns explicit diagnostics");
            File.WriteAllText(Path.Combine(output, "target-ios.json"), JsonSerializer.Serialize(ios.Diagnostics, TrailRuntime.Json));

            var samples = new List<object>();
            var near = TrailScene.Camera(runtime.Shown, close: true); var far = TrailScene.Camera(runtime.Shown);
            for (int i = 0; i < 16; i++)
            {
                float t = i / 15f;
                var camera = far with { Eye = Vector3.Lerp(near.Eye, far.Eye, t),
                    ViewDirection = Vector3.Normalize(Vector3.Lerp(near.ViewDirection, far.ViewDirection, t)),
                    ViewProjection = Matrix4x4.Lerp(near.ViewProjection, far.ViewProjection, t) };
                var moving = frame with { Scene = frame.Scene with { Camera = camera } };
                var clock = Stopwatch.StartNew(); var moved = runtime.Session.Capture(moving);
                double wall = clock.Elapsed.TotalMilliseconds;
                var gpu = moved.PassTimings.Select(p => p.GpuMilliseconds).ToArray();
                samples.Add(new { frame = i, cameraT = t, wallMilliseconds = wall, readbackBytes = moved.ColorRgba.Length,
                    gpuMilliseconds = gpu.All(v => v.HasValue) ? gpu.Sum(v => v!.Value) : (double?)null,
                    gpuUnavailable = moved.PassTimings.Where(p => !p.GpuMilliseconds.HasValue).Select(p => p.GpuUnavailableReason).Distinct().ToArray(),
                    nativePeakBytes = moved.Resources.PeakAllocationBytes, sceneInstances = moving.Scene.Instances.Length,
                    cpuRecordMilliseconds = moved.PassTimings.Sum(p => p.CpuRecordMilliseconds) });
                if (i == 8) PngCapture.Write(Path.Combine(output, "middle-distance.png"), moved.ColorRgba, 512, 288);
            }
            Check(runtime.CookCount == cooks && game.World.Save().SequenceEqual(initial), "short camera movement neither recooks nor advances game state");
            File.WriteAllText(Path.Combine(output, "representative-profile.json"), JsonSerializer.Serialize(new {
                scope = "16 same-state 512x288 Capture frames, camera interpolation; includes CPU readback, not a 60FPS benchmark", samples }, TrailRuntime.Json));

            var trace = new List<TrailInput>(); int collected = 0;
            foreach (var target in TrailGame.ItemPositions)
            {
                Drive(game, target.X, target.Z, trace: trace);
                // Target steering is ordinary host input, never a direct world-position write.
                Check(game.Capture().Query(s.Item).Count(a => a.Read(s.Collected)) == ++collected,
                    "scripted input reaches the next lantern");
            }
            Check(game.Capture().Get("progress").Read(s.Count) == 3 && game.Capture().Get("progress").Read(s.Open), "all pickups open the logical gate");
            runtime.Capture("gate-open", native1080: true);
            Drive(game, 0, 3500, trace: trace);
            Check(game.Capture().Get("progress").Read(s.Won), "input tape reaches the victory condition");
            var p = game.Capture().Get("player"); long x = p.Read(s.X), z = p.Read(s.Z);
            for (int i = 0; i < 4; i++) { var input = new TrailInput(1, -1, true); game.Step(input); trace.Add(input); }
            Check(game.Capture().Get("player").Read(s.X) == x && game.Capture().Get("player").Read(s.Z) == z, "victory freezes movement");
            runtime.Capture("victory", native1080: true);
            var repeat = new TrailGame();
            foreach (var input in trace) repeat.Step(input);
            Check(repeat.World.Save().SequenceEqual(game.World.Save()), "same seed and input tape reproduce exact save");
            File.WriteAllText(Path.Combine(output, "input-trace.json"), JsonSerializer.Serialize(trace, TrailRuntime.Json));
            File.WriteAllText(Path.Combine(output, "inspect.json"), JsonSerializer.Serialize(runtime.Inspect(), TrailRuntime.Json));
            Check(runtime.Teardowns.All(t => t.Live == 0 && t.AllocationBytes == 0 && t.Created == t.Destroyed), "retired GPU owners reclaim native resources");
            status = "passed";
        }
        catch (Exception e) { failure = e.ToString(); Console.Error.WriteLine(e); }
        finally
        {
            runtime.Dispose();
            bool reclaimed = runtime.Teardowns.All(t => t.Live == 0 && t.AllocationBytes == 0 && t.Created == t.Destroyed);
            if (!reclaimed) { status = "failed"; failure ??= "NATIVE_RESOURCES_REMAIN"; }
            var report = new { status, failure, checks = results, reclaimed, gpuOwners = runtime.Teardowns.Count,
                runtime.CaptureCount, scope = "Windows CoreCLR Lantern Trail public-API authoring experience", nativeAot = false, otherTargetsExecuted = false,
                interactivePreview = "Separate --play/--smoke-window uses shared GPU presentation; this run verifies offscreen authoring and Capture only" };
            File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, TrailRuntime.Json));
            Console.WriteLine(JsonSerializer.Serialize(report, TrailRuntime.Json));
            if (status != "passed") throw new InvalidOperationException("Lantern Trail verification failed: " + failure);
        }
    }
    internal static void Drive(TrailGame game, long targetX, long targetZ, bool stopAtBlocked = false, List<TrailInput>? trace = null)
    {
        var s = game.State;
        for (int i = 0; i < 256; i++)
        {
            if (game.Capture().Get("progress").Read(s.Won) && targetZ >= 3300) return;
            var p = game.Capture().Get("player"); long dx = targetX - p.Read(s.X), dz = targetZ - p.Read(s.Z);
            if (Math.Abs(dx) <= 64 && Math.Abs(dz) <= 64) return;
            var input = new TrailInput(Math.Abs(dx) <= 64 ? 0 : Math.Sign(dx), Math.Abs(dz) <= 64 ? 0 : Math.Sign(dz));
            game.Step(input); trace?.Add(input);
            if (stopAtBlocked && game.Capture().Get("player").Read(s.Z) >= 2600) return;
        }
        if (!stopAtBlocked) throw new InvalidOperationException("SCRIPTED_INPUT_TARGET_UNREACHABLE");
    }
}
