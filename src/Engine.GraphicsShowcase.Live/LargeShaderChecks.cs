#if SHADER_DEVELOPMENT_WORKER
using System.Diagnostics;
using Engine.Rendering;
using Engine.Rendering.Live;

namespace Engine.Rendering.PipelineProbe;

// This isolates compilation of a freshly generated B IR. It does not claim a B window Present.
internal static class LargeShaderChecks
{
    internal static int Run(string root,string ir,string output,string worker)
    {
        root=Path.GetFullPath(root);ir=Path.GetFullPath(ir);output=Path.GetFullPath(output);
        if(Directory.Exists(output)||File.Exists(output))throw new IOException("SHADER_DEV_OUTPUT_EXISTS");
        Directory.CreateDirectory(output);
        string irJson=File.ReadAllText(ir);var program=ShaderProgram.ParseJson(irJson);
        string file=Path.Combine(output,"BModule.cs");
        string literal=ir.Replace("\"","\"\"",StringComparison.Ordinal);
        string source="using Engine.Rendering; using Engine.Rendering.Live; public sealed class BModule : IShaderDevelopmentModule { public BModule(string id) {} public ShaderProgram BuildShader() => ShaderProgram.ParseJson(System.IO.File.ReadAllText(@\""+literal+"\")); }";
        File.WriteAllText(file,source);
        using var service=new ShaderDevelopmentReload(file,"BModule",root,Path.Combine(output,"cook"),Path.Combine(output,"cache"),ShaderDevelopmentKind.Color,worker);
        // Warm the compiler before timing the saved request.
        service.Ready.GetAwaiter().GetResult();
        long start=Stopwatch.GetTimestamp();File.WriteAllText(file,source);
        var result=service.RequestAsync(file).GetAwaiter().GetResult();double ms=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        string diagnostics=string.Join(" | ",result.Diagnostics.Select(d=>d.Code+":"+d.Message));
        string details=$"prepared={result.Prepared}\ncode={result.Code}\nsaveToPreparedMs={ms:F3}\nirSha256={program.IrSha256}\nresultIrSha256={result.Color?.Program.IrSha256}\ncsharpMs={result.Timing.CSharpMilliseconds:F3}\nmoduleMs={result.Timing.ModuleLoadMilliseconds:F3}\nauthoringMs={result.Timing.AuthoringMilliseconds:F3}\ncookMs={result.Timing.CookMilliseconds:F3}\ncompilerMs={result.Timing.CompilerMilliseconds:F3}\ncompilerStarts={result.Timing.CompilerStarts}\ndiagnostics={diagnostics}\n";
        File.WriteAllText(Path.Combine(output,"result.txt"),details);Console.WriteLine(details);
        if(!result.Prepared||result.Color is null||result.Color.Program.IrSha256!=program.IrSha256)throw new InvalidOperationException("B_SHADER_PREPARATION_FAILED");
        return 0;
    }
}
#endif
