using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.PipelineProbe;
using Engine.Rendering.Vulkan;

namespace Samples.LanternTrail.Windows;

internal static class TrailShadowChecks
{
    internal static void Run(TrailRuntime runtime, string output, string? legacyContent = null)
    {
        var reports = new List<object>(); byte[] save = runtime.Game.World.Save();
        foreach (var look in new[] { TrailLook.Day, TrailLook.Night })
        {
            if (!runtime.Preview(look)) throw new InvalidOperationException(runtime.Error);
            foreach (bool close in new[] { false, true })
                runtime.Capture(look.Id + (close ? "-close" : "-overview"), close, native1080: true);
            if (legacyContent is not null)
            {
                using var legacy = DevelopmentPipelinePackage.Load(File.ReadAllBytes(Path.Combine(legacyContent, look.Id + ".pipeline"))).CreateGpuPresentationRenderer();
                try
                {
                    foreach (bool close in new[] { false, true })
                    {
                        var input = runtime.Frame(close); legacy.DrawPipeline(input); legacy.DrawPipeline(input);
                        var captured = legacy.CapturePipeline(input);
                        PngCapture.Write(Path.Combine(output, "legacy-" + look.Id + (close ? "-close" : "-overview") + ".png"), captured.ColorRgba, 1920, 1080);
                    }
                }
                finally { legacy.Dispose(); runtime.Teardowns.Add(legacy.Resources()); }
            }
            using var renderer = DevelopmentPipelinePackage.Load(runtime.Package()).CreateGpuPresentationRenderer();
            try
            {
                var frame = runtime.Frame(close: true);
                var shadow = renderer.CapturePipeline(frame);
                var unshadowed = renderer.CapturePipeline(frame with { ShadowEnabled = false });
                int changed = 0; long difference = 0;
                for (int i = 0; i < shadow.ColorRgba.Length; i += 4)
                {
                    int d = Math.Abs(shadow.ColorRgba[i] - unshadowed.ColorRgba[i]) + Math.Abs(shadow.ColorRgba[i + 1] - unshadowed.ColorRgba[i + 1]) + Math.Abs(shadow.ColorRgba[i + 2] - unshadowed.ColorRgba[i + 2]);
                    if (d > 6) changed++; difference += d;
                }
                if (changed < 500) throw new InvalidOperationException("SHADOW_OCCLUSION_MISSING");
                PngCapture.Write(Path.Combine(output, look.Id + "-no-shadow.png"), unshadowed.ColorRgba, 1920, 1080);
                var far = TrailScene.Camera(look); var near = TrailScene.Camera(look, true);
                for (int i = 0; i < 25; i++)
                {
                    float t = i / 24f;
                    var moving = frame with { Scene = frame.Scene with { Camera = far with {
                        Eye = Vector3.Lerp(near.Eye, far.Eye, t), ViewDirection = Vector3.Normalize(Vector3.Lerp(near.ViewDirection, far.ViewDirection, t)),
                        ViewProjection = Matrix4x4.Lerp(near.ViewProjection, far.ViewProjection, t) } } };
                    var capture = renderer.CapturePipeline(moving);
                    PngCapture.Write(Path.Combine(output, $"{look.Id}-move-{i:D2}.png"), capture.ColorRgba, 1920, 1080);
                }
                if (!save.SequenceEqual(runtime.Game.World.Save())) throw new InvalidOperationException("SHADOW_CHANGED_GAME");
                reports.Add(new { look.Id, changedPixels = changed, rgbDifference = difference, cameraFrames = 25, resolution = new[] { 1920, 1080 }, histories = 0, warmup = 2 });
            }
            finally { renderer.Dispose(); runtime.Teardowns.Add(renderer.Resources()); }
        }
        runtime.Dispose();
        bool reclaimed = runtime.Teardowns.All(x => x.Live == 0 && x.AllocationBytes == 0 && x.Created == x.Destroyed);
        File.WriteAllText(Path.Combine(output, "shadow-report.json"), JsonSerializer.Serialize(new { status = reclaimed ? "passed" : "failed", reports, reclaimed, legacyContent,
            scope = "Fixed native day/night close/overview and 25 camera frames each; pixel difference proves shadows remain, not visual acceptance or an FPS benchmark" }, TrailRuntime.Json));
        if (!reclaimed) throw new InvalidOperationException("SHADOW_NATIVE_LEAK");
    }
}
