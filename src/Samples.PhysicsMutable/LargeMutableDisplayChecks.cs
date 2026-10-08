using System.Numerics;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Development;
using Engine.Physics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.PhysicsMutable;

internal static class LargeMutableDisplayChecks
{
    private const string Build = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly List<string> checks = [];
    private static readonly SortedDictionary<string, string> hashes = new(StringComparer.Ordinal);
    private static void Check(bool value, string name)
    { if (!value) throw new InvalidOperationException(name); checks.Add(name); }
    private static void Execute(PhysicsLargeMutableGame game, string action, params string[] args)
        => game.Execute(new(action, args), static (state, delta) => checked(state + delta));
    private static string Canonical(PhysicsLargeMutableGame game)
        => JsonSerializer.Serialize(new DevelopmentFrameCommitment(1, game.Profile, game.Contract,
            DevelopmentFormat.Hash(game.Save()), game.Tick, 1, Build, Environment.ProcessId), DevelopmentJson.Default.DevelopmentFrameCommitment);
    private static ForwardFrameInput Draw(PhysicsLargeMutablePresentation presentation, PhysicsLargeMutableGame game,
        LargeMutableProjectionKind expected, string name)
    {
        using var lease = presentation.Prepare(game, Canonical(game), 1);
        Check(lease.Projection == expected, name + "-route");
        var frame = lease.Frame; lease.Commit();
        Check(ReferenceEquals(presentation.AcceptedToken, game.DisplayToken) && presentation.AcceptedBodyCount == game.BodyCount, name + "-commit");
        return frame;
    }
    private static string SceneHash(ForwardFrameInput frame)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, DevelopmentFormat.Utf8, true);
        foreach (var row in frame.Scene.Instances)
        {
            writer.Write(row.ObjectId); writer.Write(row.MeshIndex); writer.Write(row.MaterialIndex); writer.Write(row.CastShadow);
            writer.Write(row.SourceEntityId); writer.Write(row.MotionIdentity ?? ""); var m = row.World;
            foreach (float value in new[] { m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24,
                m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44 }) writer.Write(value);
        }
        foreach (var quad in frame.Ui)
        { writer.Write(quad.X); writer.Write(quad.Y); writer.Write(quad.Width); writer.Write(quad.Height);
          writer.Write(quad.ColorLinear.X); writer.Write(quad.ColorLinear.Y); writer.Write(quad.ColorLinear.Z); writer.Write(quad.ColorLinear.W); }
        writer.Flush(); return DevelopmentFormat.Hash(stream.ToArray());
    }
    private static void FullOracle(PhysicsLargeMutableGame game, ForwardFrameInput frame, string name)
    {
        var full = new PhysicsLargeMutablePresentation(Build);
        using var lease = full.Prepare(game, Canonical(game), 1);
        string hash = SceneHash(frame); Check(hash == SceneHash(lease.Frame), name); hashes.Add(name, hash);
    }
    private static void Cpu()
    {
        var game = new PhysicsLargeMutableGame(PhysicsLargeMutableProfile.Large1000, initialCount: 4);
        byte[] saved = game.Save(); var token = game.DisplayToken; var presentation = new PhysicsLargeMutablePresentation(Build);
        using (var lease = presentation.Prepare(game, Canonical(game), 1))
        {
            Check(lease.Projection == LargeMutableProjectionKind.Bootstrap && presentation.AcceptedToken is null && presentation.AcceptedBodyCount == 0, "prepare-does-not-publish");
            string before = SceneHash(lease.Frame); var publicFrame = lease.Frame;
            publicFrame.Scene.Instances[0] = publicFrame.Scene.Instances[0] with { World = Matrix4x4.Identity };
            publicFrame.Scene.Meshes[0].Vertices[0] = default; publicFrame.Scene.Materials[0].BaseColorSrgbRgba[0] = 0;
            Check(SceneHash(lease.Frame) == before && !lease.Frame.Scene.Meshes[0].Vertices[0].Equals(default(ForwardVertex))
                && lease.Frame.Scene.Materials[0].BaseColorSrgbRgba[0] == 255, "public-frame-arrays-independent");
        }
        Check(presentation.AcceptedToken is null && saved.AsSpan().SequenceEqual(game.Save()), "discard-retains-cache-and-authority");
        var initial = Draw(presentation, game, LargeMutableProjectionKind.Bootstrap, "initial");
        Check(initial.Scene.Instances.Length == 5 && initial.Scene.Instances[^1].ObjectId == LargeMutableScene.FloorColliderId, "floor-binding-only-extra-instance");
        Execute(game, "rng"); Execute(game, "select-next");
        Check(ReferenceEquals(token, game.DisplayToken), "non-pose-commands-keep-token");
        _ = Draw(presentation, game, LargeMutableProjectionKind.Reuse, "selection-reuse");
        Execute(game, "step");
        Check(ReferenceEquals(token, game.DisplayPredecessorToken) && !ReferenceEquals(token, game.DisplayToken), "step-new-token-exact-predecessor");
        FullOracle(game, Draw(presentation, game, LargeMutableProjectionKind.Delta, "one-step"), "one-step-full-projection-equal");
        var selected = game.SelectedBody!.Value;
        game.Execute(PhysicsLargeMutableGame.ImpulseCommand(selected, new(0, Fix64.Scale / 64, 0)), static (s, d) => s + d);
        Execute(game, "step");
        FullOracle(game, Draw(presentation, game, LargeMutableProjectionKind.Delta, "impulse"), "changed-pose-full-projection-equal");
        token = game.DisplayToken; saved = game.Save();
        bool refused = false; try { game.Execute(new("step", []), static (_, _) => throw new InvalidOperationException("display-failed-logic")); }
        catch (InvalidOperationException e) when (e.Message == "display-failed-logic") { refused = true; }
        Check(refused && ReferenceEquals(token, game.DisplayToken) && saved.AsSpan().SequenceEqual(game.Save()), "failed-step-token-pending-authority-held");
        var fork = (PhysicsLargeMutableGame)game.Fork();
        Check(ReferenceEquals(fork.DisplayToken, game.DisplayToken) && ReferenceEquals(fork.DisplayPredecessorToken, game.DisplayPredecessorToken), "accepted-fork-inherits-proof");
        _ = Draw(presentation, fork, LargeMutableProjectionKind.Reuse, "fork-same-state");
        Execute(fork, "step"); Execute(fork, "step");
        FullOracle(fork, Draw(presentation, fork, LargeMutableProjectionKind.Bootstrap, "missed-two-ticks"), "missed-ticks-full-projection-equal");
        var loaded = PhysicsLargeMutableGame.FromSave(fork.Save());
        Check(!ReferenceEquals(loaded.DisplayToken, fork.DisplayToken) && loaded.DisplayPredecessorToken is null, "external-load-fresh-proof");
        FullOracle(loaded, Draw(presentation, loaded, LargeMutableProjectionKind.Bootstrap, "load"), "loaded-full-projection-equal");

        // Same origin/epoch and consecutive numeric ticks do not prove that the
        // cached frame was the source of another independently advanced Fork.
        var parent = new PhysicsLargeMutableGame(PhysicsLargeMutableProfile.Large1000, initialCount: 4);
        var a = (PhysicsLargeMutableGame)parent.Fork(); var b = (PhysicsLargeMutableGame)parent.Fork();
        var branchDisplay = new PhysicsLargeMutablePresentation(Build); _ = Draw(branchDisplay, parent, LargeMutableProjectionKind.Bootstrap, "branch-origin");
        a.Execute(PhysicsLargeMutableGame.ImpulseCommand(a.SelectedBody!.Value, new(Fix64.Scale / 64, 0, 0)), static (s, d) => s + d);
        Execute(a, "step"); _ = Draw(branchDisplay, a, LargeMutableProjectionKind.Delta, "branch-a");
        Execute(b, "step"); Execute(b, "step");
        Check(a.Tick + 1 == b.Tick && a.SceneEpoch == b.SceneEpoch && !ReferenceEquals(a.DisplayToken, b.DisplayPredecessorToken), "fork-counterexample-consecutive-ticks-different-origin");
        FullOracle(b, Draw(branchDisplay, b, LargeMutableProjectionKind.Bootstrap, "branch-b"), "fork-counterexample-full-pose-equal");
        selected = b.SelectedBody!.Value; b.Execute(PhysicsLargeMutableGame.LifetimeCommand("destroy", selected), static (s, d) => s + d); Execute(b, "step");
        FullOracle(b, Draw(branchDisplay, b, LargeMutableProjectionKind.Delta, "destroy"), "destroy-old-full-handle-equal");
        Execute(b, "spawn-batch", "128"); Execute(b, "step");
        Check(b.CurrentBodies.Single(body => body.ColliderId == selected.ColliderId).Entity != selected.Entity, "same-slot-new-full-lifetime");
        FullOracle(b, Draw(branchDisplay, b, LargeMutableProjectionKind.Delta, "create-reuse"), "create-new-full-handle-equal");
        Execute(b, "reset", "4");
        Check(b.DisplayPredecessorToken is null, "reset-fresh-origin");
        FullOracle(b, Draw(branchDisplay, b, LargeMutableProjectionKind.Bootstrap, "reset"), "reset-full-projection-equal");

        var sleep = new PhysicsLargeMutableGame(PhysicsLargeMutableProfile.Large1000, PhysicsLargeMutableRecipe.NaturalSleep, 3);
        var sleepDisplay = new PhysicsLargeMutablePresentation(Build); _ = Draw(sleepDisplay, sleep, LargeMutableProjectionKind.Bootstrap, "sleep-initial");
        for (int tick = 0; tick < 64; tick++) Execute(sleep, "step");
        var sleepFrame = Draw(sleepDisplay, sleep, LargeMutableProjectionKind.Bootstrap, "sleep-normal64-gap");
        Check(sleep.SleepingBodyCount == 2 && sleepFrame.Scene.Instances.Single(row => row.ObjectId == 3).MaterialIndex == 4, "normal-sleep-color-without-pose-change");
        var sleepLoad = PhysicsLargeMutableGame.FromSave(sleep.Save());
        FullOracle(sleepLoad, sleepFrame, "sleep-load-derived-color-equal");

        foreach (var row in new[] {
            (PhysicsLargeMutableProfile.Large1000, 1000, "cebf1c6c3880c2a1e02384a1924bf4935a650ab3978d9621b7e3e188c51d42d4"),
            (PhysicsLargeMutableProfile.Large4000, 4000, "6c5ab1de3005d987d91fc5291093cc424686882f38b505df21ed7dae457df524") })
        {
            var large = new PhysicsLargeMutableGame(row.Item1); string hash = DevelopmentFormat.Hash(large.Save());
            Check(hash == row.Item3, "large" + row.Item2 + "-previous-authority-bytes-unchanged"); hashes.Add("large" + row.Item2 + "-initial", hash);
            var display = new PhysicsLargeMutablePresentation(Build); var frame = Draw(display, large, LargeMutableProjectionKind.Bootstrap, "large" + row.Item2);
            Check(frame.Scene.Instances.Length == row.Item2 + 1 && frame.Scene.Instances.Length <= 4096 && DevelopmentFormat.Utf8.GetByteCount(frame.Binding.CanonicalState) <= 4096,
                "large" + row.Item2 + "-bounded-frame-small-commitment");
        }
    }
    internal static int Run(string[] args)
    {
        string? output = null, shaders = null; bool gpuOnly = false;
        for (int i = 0; i < args.Length; i++) switch (args[i])
        { case "--large-presentation-verify": break; case "--output": output = args[++i]; break;
          case "--shaders": shaders = args[++i]; break; case "--gpu-only": gpuOnly = true; break;
          default: throw new ArgumentException("Unknown presentation diagnostic option."); }
        if (output is null || Directory.Exists(output) || gpuOnly && shaders is null) throw new ArgumentException("Use a new output and shaders for gpu-only.");
        Directory.CreateDirectory(output); string? failure = null; ForwardNativeResources? resources = null; string? pixelsHash = null;
        try
        {
            if (!gpuOnly) Cpu();
            if (shaders is not null)
            {
                var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "forward.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
                    Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
                var game = new PhysicsLargeMutableGame(PhysicsLargeMutableProfile.Large4000); var capture = new PhysicsLargeMutableCapture(paths, Build);
                try
                {
                    using var candidate = capture.Prepare(game, Canonical(game), 1);
                    Check(candidate.Isolated && capture.AcceptedToken is null, "gpu-first-candidate-isolated-unpublished");
                    byte[] pixels = candidate.Capture(); Check(pixels.Length == DevelopmentWire.MaximumImageBytes && capture.AcceptedToken is null, "gpu-4001-instances-captured-before-commit");
                    candidate.Commit(); Check(ReferenceEquals(capture.AcceptedToken, game.DisplayToken), "gpu-projection-accepted-after-capture"); pixelsHash = DevelopmentFormat.Hash(pixels);
                }
                finally { capture.Dispose(); resources = capture.Resources(); }
                Check(resources.Live == 0 && resources.AllocationBytes == 0 && resources.Created == resources.Destroyed && !resources.Poisoned, "gpu-all-native-resources-released");
            }
        }
        catch (Exception e) { failure = e.ToString(); Console.Error.WriteLine(failure); }
        using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            writer.WriteStartObject(); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteString("checkpoint", "46c272a"); writer.WriteString("runtime", "CoreCLR");
            writer.WriteStartArray("checks"); foreach (string name in checks) writer.WriteStringValue(name); writer.WriteEndArray();
            writer.WriteStartObject("semanticHashes"); foreach (var row in hashes) writer.WriteString(row.Key, row.Value); writer.WriteEndObject();
            if (failure is not null) writer.WriteString("failure", failure); if (pixelsHash is not null) writer.WriteString("pixelsSha256", pixelsHash);
            if (resources is not null) { writer.WriteStartObject("resources"); writer.WriteNumber("created", resources.Created); writer.WriteNumber("destroyed", resources.Destroyed); writer.WriteNumber("live", resources.Live); writer.WriteNumber("allocationBytes", resources.AllocationBytes); writer.WriteNumber("peakBytes", resources.PeakAllocationBytes); writer.WriteEndObject(); }
            writer.WriteString("scope", gpuOnly ? "One 4000 Body plus Plane frame on real Vulkan; full Native resource recovery. No long GPU timing or full old suites." : "CPU derived projection ownership, exact predecessor/Fork counterexample, full lifetime reuse, normal tiny Sleep64 and previous large initial save hashes. Full ECS projection oracle; no physics math/old128Tick/performance rerun."); writer.WriteEndObject();
        }
        File.WriteAllBytes(Path.Combine(output, "report.json"), stream.ToArray()); return failure is null ? 0 : 1;
    }
}
