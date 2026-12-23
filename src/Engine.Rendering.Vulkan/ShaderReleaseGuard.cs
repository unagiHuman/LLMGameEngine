using System.Buffers.Binary;
using System.IO.Compression;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Check shipped shader products without creating a GPU device.</summary>
public static class ShaderReleaseGuard
{
    private static readonly AsyncLocal<bool> Checking = new();
    private static int reported;
    internal static void Found(string provenance)
    {
        if(Checking.Value) throw new RenderContractException("GAME_SHADER_ITERATION_NOT_RELEASABLE", provenance);
        if(Interlocked.Exchange(ref reported,1)==0) Console.WriteLine("GAME_SHADER_ITERATION_ACTIVE: local iteration Shader; release is prohibited.");
    }

    /// <summary>Validate SPIR-V, WGSL and owned pipeline archives under an explicit product directory.</summary>
    public static void VerifyDirectory(string directory)
    {
        string root=Path.GetFullPath(directory);
        if(!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
        var files=new List<string>();
        var pending=new Stack<string>();pending.Push(root);
        while(pending.Count!=0)
        foreach(string path in Directory.EnumerateFileSystemEntries(pending.Pop()))
        {
            var attributes=File.GetAttributes(path);
            if((attributes&FileAttributes.ReparsePoint)!=0) throw new RenderContractException("GAME_SHADER_RELEASE_PATH",path);
            if((attributes&FileAttributes.Directory)!=0){pending.Push(path);continue;}
            files.Add(path);
        }
        // Virus scanners hold the first open of every newly written file (about 20 ms for a small one), so open several at a time.
        // The first failure in the order of the listing is the one reported, as when checking one by one.
        var failures=new System.Runtime.ExceptionServices.ExceptionDispatchInfo?[files.Count];
        Parallel.For(0,files.Count,new ParallelOptions{MaxDegreeOfParallelism=4},(i,state)=>
        {
            try{VerifyFile(files[i]);}
            catch(Exception e){failures[i]=System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e);state.Break();}
        });
        foreach(var failure in failures)failure?.Throw();
    }

    /// <summary>Reject iteration markers in individual shader products and DPV closures.</summary>
    public static void VerifyFile(string path)
    {
        using var input=File.OpenRead(path);byte[] prefix=new byte[32];int count=input.ReadAtLeast(prefix,32,throwOnEndOfStream:false);
        string? ext=Detect(prefix.AsSpan(0,count),Path.GetExtension(path));
        if(ext is null)return;
        var info=new FileInfo(path);
        if(info.Length>int.MaxValue) throw new RenderContractException("GAME_SHADER_RELEASE_SIZE",path);
        input.Position=0;byte[] bytes=new byte[checked((int)input.Length)];input.ReadExactly(bytes);VerifyBytes(path,ext,bytes);
    }

    /// <summary>Apply the same checks to every Shader entry in a distribution archive.</summary>
    public static void VerifyZip(string path)
    {
        using var zip=ZipFile.OpenRead(path);
        foreach(var entry in zip.Entries)
        {
            using var input=entry.Open();byte[] prefix=new byte[32];int count=input.ReadAtLeast(prefix,32,throwOnEndOfStream:false);
            string? ext=Detect(prefix.AsSpan(0,count),Path.GetExtension(entry.FullName));
            if(ext is null)continue;
            if(entry.Length>int.MaxValue)throw new RenderContractException("GAME_SHADER_RELEASE_SIZE",entry.FullName);
            using var output=new MemoryStream();output.Write(prefix,0,count);input.CopyTo(output);
            if(output.Length!=entry.Length)throw new RenderContractException("GAME_SHADER_RELEASE_SIZE",entry.FullName);
            VerifyBytes(entry.FullName,ext,output.ToArray());
        }
    }

    private static string? Detect(ReadOnlySpan<byte> prefix,string ext)
    {
        // A custom game may choose any file name for the standard owned package formats.
        if(prefix.Length>=4)
        {
            if(BinaryPrimitives.ReadUInt32LittleEndian(prefix)==0x07230203)return ".spv";
            if(prefix[..3].SequenceEqual("DPV"u8) && prefix[3] is >= (byte)'1' and <= (byte)'7')return ".dpv";
            if(prefix[..3].SequenceEqual("TPB"u8) && prefix[3] is >= (byte)'1' and <= (byte)'3')return ".tpb";
        }
        if(prefix.StartsWith("// engine.shader-iteration\n"u8))return ".wgsl";
        return ext.Equals(".spv",StringComparison.OrdinalIgnoreCase)||ext.Equals(".wgsl",StringComparison.OrdinalIgnoreCase)||ext.Equals(".dpv",StringComparison.OrdinalIgnoreCase)||ext.Equals(".tpb",StringComparison.OrdinalIgnoreCase)?ext:null;
    }

    private static void VerifyBytes(string path,string ext,byte[] bytes)
    {
        if(ext.Equals(".wgsl",StringComparison.OrdinalIgnoreCase))
        {
            if(bytes.AsSpan().StartsWith("// engine.shader-iteration\n"u8))throw new RenderContractException("GAME_SHADER_ITERATION_NOT_RELEASABLE",path);
            return;
        }
        if(ext.Equals(".spv",StringComparison.OrdinalIgnoreCase))
        {
            if(ShaderIterationMarker.Contains(bytes))throw new RenderContractException("GAME_SHADER_ITERATION_NOT_RELEASABLE",path);
            return;
        }
        if(ext.Equals(".tpb",StringComparison.OrdinalIgnoreCase))
        {
            if(bytes.Length<52||!bytes.AsSpan(0,3).SequenceEqual("TPB"u8))throw new RenderContractException("GAME_SHADER_RELEASE_FORMAT",path);
            int length=BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(48));
            if(length<12||length>bytes.Length-52)throw new RenderContractException("GAME_SHADER_RELEASE_FORMAT",path);
            VerifyBytes(path,".dpv",bytes.AsSpan(52,length).ToArray());return;
        }
        if(!ext.Equals(".dpv",StringComparison.OrdinalIgnoreCase))throw new RenderContractException("GAME_SHADER_RELEASE_FORMAT",path);
        bool previous=Checking.Value;Checking.Value=true;
        try
        {
            if(bytes.Length>=80&&bytes.AsSpan(0,4).SequenceEqual("DPV7"u8))
            {
                // The scanning tool supplies its own explicit policy. Never let an archive's
                // declared budget choose the reader's budget; runtime budgets still apply.
                var budget=PipelineArchiveBudget.FromInputBytes(int.MaxValue);
                _=DevelopmentPipelinePackage.Load(bytes,budget);
            }
            else _=DevelopmentPipelinePackage.Load(bytes);
        }
        finally{Checking.Value=previous;}
    }
}
