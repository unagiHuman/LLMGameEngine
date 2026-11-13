#if SHADER_DEVELOPMENT_WORKER
using Engine.Rendering.Live;

namespace Engine.Rendering.PipelineProbe;

internal static class ResidentShaderChecks
{
    internal static int Run(string root, string output, string worker)
    {
        root = Path.GetFullPath(root); output = Path.GetFullPath(output); worker = Path.GetFullPath(worker);
        if (Directory.Exists(output) || File.Exists(output)) throw new IOException("SHADER_DEV_OUTPUT_EXISTS");
        Directory.CreateDirectory(output);
        foreach (var (kind, name, fixture) in new[] {
            (ShaderDevelopmentKind.Color, "PostModule", "PostModule.cs.txt"),
            (ShaderDevelopmentKind.Material, "MaterialModule", "MaterialModule.cs.txt") })
        {
            string text = File.ReadAllText(Path.Combine(root, "assets/showcase/shader-development", fixture));
            string file = Path.Combine(output, name + ".cs"); File.WriteAllText(file, text);
            using var reload = new ShaderDevelopmentReload(file, name, root, Path.Combine(output, name + "-cook"),
                Path.Combine(output, name + "-cache"), kind, worker);
            reload.Ready.GetAwaiter().GetResult();
            var initial = reload.RequestAsync(file).GetAwaiter().GetResult();
            if (!initial.Prepared || initial.Timing.CompilerStarts != 0) throw new InvalidOperationException("resident cold preparation failed: " + initial.Code);
            string updated = text.Replace(".5f", ".8f", StringComparison.Ordinal).Replace(".1f", ".2f", StringComparison.Ordinal);
            if (updated == text) throw new InvalidOperationException("fixture unchanged");
            File.WriteAllText(file, updated);
            var changed = reload.RequestAsync(file).GetAwaiter().GetResult();
            if (!changed.Prepared || changed.Timing.CompilerStarts != 0) throw new InvalidOperationException("resident changed preparation failed: " + changed.Code);
            File.WriteAllText(file, text);
            var reverted = reload.RequestAsync(file).GetAwaiter().GetResult();
            if (!reverted.Prepared || reverted.Timing.DiskHits == 0 || reverted.Timing.CompilerStarts != 0) throw new InvalidOperationException("resident cache revert failed");
            File.WriteAllText(file, text + "\nnot valid C#");
            var invalid = reload.RequestAsync(file).GetAwaiter().GetResult();
            if (invalid.Prepared || !invalid.Diagnostics.Any(d => d.File == file && d.Line > 0))
                throw new InvalidOperationException("C# diagnostic missing: " + invalid.Code + "; " + string.Join(" | ", invalid.Diagnostics.Select(d => $"{d.Code} {d.File}:{d.Line} {d.Message}")));
            using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
            try { reload.RequestAsync(file, cancelled.Token); throw new InvalidOperationException("cancellation ignored"); }
            catch (OperationCanceledException) { }
            Console.WriteLine(name + ": cold, change, cache, C# diagnostic and pre-cancellation passed");
        }
        return 0;
    }
}

#endif
