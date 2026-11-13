#if SHADER_DEVELOPMENT_WORKER
using Engine.Rendering.Live;
using System.Runtime.CompilerServices;

namespace Engine.Rendering.PipelineProbe;

// Error-only source changes do not instantiate a collectible module or run Cook.
internal static class InvalidCompileMemoryChecks
{
    internal static int Run(string root,string output,bool reset=false)
    {
        root=Path.GetFullPath(root);output=Path.GetFullPath(output);
        if(Directory.Exists(output)||File.Exists(output))throw new IOException("SHADER_DEV_OUTPUT_EXISTS");
        Directory.CreateDirectory(output);
        string source=File.ReadAllText(Path.Combine(root,"assets/showcase/shader-development/PostModule.cs.txt"));
        string file=Path.Combine(output,"InvalidModule.cs");
        string first=source+"\npublic class InvalidControl { invalid one; }\n";
        string second=source+"\npublic class InvalidControl { invalid two; }\n";
        File.WriteAllText(file,first);
        using var compiler=reset?null:new RenderLiveCompiler([file],"PostModule",typeof(IShaderDevelopmentModule));
        var retained=new long[20];
        for(int i=0;i<retained.Length;i++)
        {
            File.WriteAllText(file,i%2==0?first:second);
            if(reset)CompileAndDispose(file);else CompileInvalid(compiler!);
            GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();retained[i]=GC.GetTotalMemory(true);
        }
        File.WriteAllText(Path.Combine(output,"managed.json"),"["+string.Join(",",retained)+"]");
        Console.WriteLine("Invalid compile retained memory bytes: "+string.Join(",",retained));
        return 0;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CompileAndDispose(string file)
    {
        using var compiler=new RenderLiveCompiler([file],"PostModule",typeof(IShaderDevelopmentModule));
        CompileInvalid(compiler);
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CompileInvalid(RenderLiveCompiler compiler)
    {
        var result=compiler.Compile("invalid-control");
        if(result.Succeeded||result.Candidate is not null||!result.Diagnostics.Any(d=>d.Severity=="Error"))throw new InvalidOperationException("invalid source was accepted");
    }
    internal static int Heap(string root,string output)
    {
        root=Path.GetFullPath(root);output=Path.GetFullPath(output);
        if(Directory.Exists(output)||File.Exists(output))throw new IOException("SHADER_DEV_OUTPUT_EXISTS");
        Directory.CreateDirectory(output);
        string source=File.ReadAllText(Path.Combine(root,"assets/showcase/shader-development/PostModule.cs.txt"));
        string file=Path.Combine(output,"InvalidModule.cs");
        string first=source+"\npublic class InvalidControl { invalid one; }\n";
        string second=source+"\npublic class InvalidControl { invalid two; }\n";
        File.WriteAllText(file,first);
        using var compiler=new RenderLiveCompiler([file],"PostModule",typeof(IShaderDevelopmentModule));
        void Repeat(int count)
        {
            for(int i=0;i<count;i++){File.WriteAllText(file,i%2==0?first:second);CompileInvalid(compiler);}
        }
        void Pause(string name)
        {
            GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
            Console.WriteLine(name+" "+GC.GetTotalMemory(true));Console.Out.Flush();
            if(Console.ReadLine()!="continue")throw new InvalidOperationException("HEAP_PROBE_HANDSHAKE");
        }
        Repeat(4);Pause("HEAP_BEFORE");Repeat(40);Pause("HEAP_AFTER");
        GC.KeepAlive(compiler);return 0;
    }
    internal static int ServiceHeap(string root,string output,string worker)
    {
        root=Path.GetFullPath(root);output=Path.GetFullPath(output);
        if(Directory.Exists(output)||File.Exists(output))throw new IOException("SHADER_DEV_OUTPUT_EXISTS");
        Directory.CreateDirectory(output);
        string source=File.ReadAllText(Path.Combine(root,"assets/showcase/shader-development/PostModule.cs.txt"));
        string other=source.Replace(".5f",".8f",StringComparison.Ordinal),file=Path.Combine(output,"PostModule.cs");
        File.WriteAllText(file,source);
        using var service=new ShaderDevelopmentReload(file,"PostModule",root,Path.Combine(output,"cook"),Path.Combine(output,"cache"),ShaderDevelopmentKind.Color,worker);
        service.Ready.GetAwaiter().GetResult();
        void Repeat(int count)
        {
            for(int i=0;i<count;i++)
            {
                File.WriteAllText(file,i%2==0?source:other);
                if(!service.RequestAsync(file).GetAwaiter().GetResult().Prepared)throw new InvalidOperationException("SERVICE_HEAP_PREPARE_FAILED");
            }
        }
        void Pause(string name)
        {
            GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
            Console.WriteLine(name+" "+GC.GetTotalMemory(true));Console.Out.Flush();
            if(Console.ReadLine()!="continue")throw new InvalidOperationException("HEAP_PROBE_HANDSHAKE");
        }
        Repeat(4);Pause("HEAP_BEFORE");Repeat(40);Pause("HEAP_AFTER");
        GC.KeepAlive(service);return 0;
    }
}
#endif
