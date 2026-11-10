using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering.Vulkan;

// A receipt is an acceleration hint, never a replacement for the reload manifest's checks.
internal sealed record SurfaceCookStaticInputs(string Sdk,string Compiler,string Assets,string Shaders,string Tool,string Environment,string OperatingSystem,string Runtime);
internal sealed record SurfaceCookKeyInputs(string Plan,string Scene,string Sdk,string Compiler,string Assets,string Shaders,string Tool,string Environment,string OperatingSystem,string Runtime,string Device,string Capability);
internal sealed record SurfaceCookReuseReceipt(int SchemaVersion,string Key,string ReloadSha256,SurfaceCookKeyInputs? Components=null);
[JsonSerializable(typeof(SurfaceCookReuseReceipt))]
[JsonSerializable(typeof(SurfaceCookKeyInputs))]
[JsonSerializable(typeof(RenderDeviceCapabilities))]
[JsonSerializable(typeof(VulkanDeviceInfo))]
internal partial class SurfaceCookReuseJson : JsonSerializerContext;

internal static class SurfaceCookReuse
{
    private static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static string FileHash(string path)
    { using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);return Convert.ToHexStringLower(SHA256.HashData(stream)); }
    private static string TreeHash(string root)
    {
        NoLinks(root);var names=Files(root).Order(StringComparer.Ordinal).Take(2049).ToArray();
        if(names.Length>2048)throw new InvalidDataException("GAME_COOK_INPUT_BOUNDS");
        long bytes=0;var lines=new List<string>(names.Length);
        foreach(string name in names){string p=Path.Combine(root,name);NoLinks(p);long length=new FileInfo(p).Length;bytes=checked(bytes+length);if(bytes>2_147_483_648L)throw new InvalidDataException("GAME_COOK_INPUT_BOUNDS");lines.Add($"{name}|{length}|{FileHash(p)}");}
        return Hash(Encoding.UTF8.GetBytes(string.Join('\n',lines)));
    }
    internal static SurfaceCookStaticInputs Dependencies(string sdkManifest,string compiler,string root,string shaders)
    {
        var toolFiles=Directory.EnumerateFiles(AppContext.BaseDirectory).Where(p=>p.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".json",StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToArray();
        if(toolFiles.Length>256)throw new InvalidDataException("GAME_COOK_INPUT_BOUNDS");
        var tool=string.Join('\n',toolFiles.Select(p=>Path.GetFileName(p)+"|"+FileHash(p)));
        // Treat unknown environment dependencies conservatively. Only the digest is retained.
        var environment=Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
            .Select(e=>((string)e.Key,(string?)e.Value??"")) .OrderBy(e=>e.Item1,StringComparer.Ordinal)
            .Select(e=>$"{e.Item1.Length}:{e.Item1}{e.Item2.Length}:{e.Item2}");
        string environmentHash=Hash(Encoding.UTF8.GetBytes(string.Join('\n',environment)));
        return new(FileHash(sdkManifest),FileHash(compiler),TreeHash(root),TreeHash(shaders),Hash(Encoding.UTF8.GetBytes(tool)),environmentHash,Hash(Encoding.UTF8.GetBytes(Environment.OSVersion.ToString())),Hash(Encoding.UTF8.GetBytes(Environment.Version.ToString())));
    }
    internal static SurfaceCookKeyInputs Inputs(string plan,string scene,SurfaceCookStaticInputs dependencies,ForwardRenderer probe)
    {
        var cap=JsonSerializer.Serialize(probe.Capabilities,SurfaceCookReuseJson.Default.RenderDeviceCapabilities);
        var device=JsonSerializer.Serialize(probe.DeviceInfo,SurfaceCookReuseJson.Default.VulkanDeviceInfo);
        return new(plan,scene,dependencies.Sdk,dependencies.Compiler,dependencies.Assets,dependencies.Shaders,dependencies.Tool,dependencies.Environment,dependencies.OperatingSystem,dependencies.Runtime,Hash(Encoding.UTF8.GetBytes(device)),Hash(Encoding.UTF8.GetBytes(cap)));
    }
    internal static string Key(SurfaceCookKeyInputs inputs)=>Hash(JsonSerializer.SerializeToUtf8Bytes(inputs,SurfaceCookReuseJson.Default.SurfaceCookKeyInputs));
    internal static void WriteReceipt(string output,SurfaceCookKeyInputs inputs)
    {
        var receipt=new SurfaceCookReuseReceipt(2,Key(inputs),FileHash(Path.Combine(output,"reload.json")),inputs);
        using var stream=new FileStream(output+".cook-reuse.json",FileMode.CreateNew,FileAccess.Write,FileShare.None);
        JsonSerializer.Serialize(stream,receipt,SurfaceCookReuseJson.Default.SurfaceCookReuseReceipt);stream.Flush(true);
    }
    private static bool IsHash(string? value)=>value is {Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
    private static void ExplainKey(SurfaceCookReuseReceipt? receipt,SurfaceCookKeyInputs current)
    {
        if(receipt?.SchemaVersion!=2||receipt.Components is not {} old)
        {Console.Error.WriteLine("GAME_COOK_REUSE_KEY: component hashes unavailable in legacy or invalid receipt");return;}
        var a=JsonSerializer.SerializeToElement(old,SurfaceCookReuseJson.Default.SurfaceCookKeyInputs);
        var b=JsonSerializer.SerializeToElement(current,SurfaceCookReuseJson.Default.SurfaceCookKeyInputs);
        foreach(var part in b.EnumerateObject())
        {
            string? prior=a.GetProperty(part.Name).GetString(),next=part.Value.GetString();
            if(prior==next)continue;
            Console.Error.WriteLine($"GAME_COOK_REUSE_KEY: {part.Name} previous={(IsHash(prior)?prior:"invalid")} current={(IsHash(next)?next:"invalid")}");
        }
    }
    private static void NoLinks(string path)
    {
        for(string? p=Path.GetFullPath(path);p is not null;p=Path.GetDirectoryName(p))
            if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException("GAME_COOK_REUSE_LINK");
    }
    private static IEnumerable<string> Files(string root)
    {
        var queue=new Queue<string>();queue.Enqueue(root);
        while(queue.Count>0)foreach(string p in Directory.EnumerateFileSystemEntries(queue.Dequeue()))
        {
            var a=File.GetAttributes(p);if((a&FileAttributes.ReparsePoint)!=0)throw new IOException("GAME_COOK_REUSE_LINK");
            if((a&FileAttributes.Directory)!=0)queue.Enqueue(p);else yield return Path.GetRelativePath(root,p).Replace('\\','/');
        }
    }
    internal static bool TryCopy(string previous,string output,SurfaceCookKeyInputs inputs,string planHash,string sceneHash)
    {
        var held=new List<FileStream>();
        try
        {
            previous=Path.TrimEndingDirectorySeparator(Path.GetFullPath(previous));NoLinks(previous);
            string receiptPath=previous+".cook-reuse.json";NoLinks(receiptPath);
            if(new FileInfo(receiptPath).Length is <=0 or >65536)throw new InvalidDataException("GAME_COOK_REUSE_RECEIPT_BOUNDS");
            var receipt=JsonSerializer.Deserialize(File.ReadAllBytes(receiptPath),SurfaceCookReuseJson.Default.SurfaceCookReuseReceipt);
            if(receipt is null||receipt.SchemaVersion!=2||receipt.Components is null)
            {ExplainKey(receipt,inputs);throw new InvalidDataException("GAME_COOK_REUSE_KEY");}
            if(receipt.Key!=Key(receipt.Components))
            {Console.Error.WriteLine("GAME_COOK_REUSE_KEY: receipt component hash integrity mismatch");throw new InvalidDataException("GAME_COOK_REUSE_KEY");}
            if(receipt.Key!=Key(inputs)){ExplainKey(receipt,inputs);throw new InvalidDataException("GAME_COOK_REUSE_KEY");}
            string reloadPath=Path.Combine(previous,"reload.json");NoLinks(reloadPath);
            var reload=new FileStream(reloadPath,FileMode.Open,FileAccess.Read,FileShare.Read);held.Add(reload);
            if(reload.Length is <=0 or >1048576)throw new InvalidDataException("GAME_COOK_REUSE_BOUNDS");
            byte[] reloadBytes=new byte[(int)reload.Length];reload.ReadExactly(reloadBytes);
            if(Hash(reloadBytes)!=receipt.ReloadSha256)throw new InvalidDataException("GAME_COOK_REUSE_RECEIPT");
            using var doc=JsonDocument.Parse(reloadBytes);var r=doc.RootElement;
            if(r.GetProperty("schemaVersion").GetInt32()!=1||r.GetProperty("contract").GetString()!="game-render-reload-v1")throw new InvalidDataException("GAME_COOK_REUSE_SCHEMA");
            if(r.GetProperty("planSha256").GetString()!=planHash||r.GetProperty("sceneSha256").GetString()!=sceneHash)throw new InvalidDataException("GAME_COOK_REUSE_INPUT");
            var entries=r.GetProperty("files").EnumerateArray().ToArray();if(entries.Length is <4 or >512)throw new InvalidDataException("GAME_COOK_REUSE_BOUNDS");
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var lines=new List<string>();var files=new List<(string Name,FileStream Stream,string Hash)>();long total=0;
            foreach(var entry in entries)
            {
                string name=entry.GetProperty("path").GetString()??"";
                if(name.Length==0||name.Contains('\\')||name.Contains(':')||name.Split('/').Any(p=>p is "" or "." or "..")||!names.Add(name))throw new InvalidDataException("GAME_COOK_REUSE_PATH");
                string path=Path.GetFullPath(Path.Combine(previous,name));if(!path.StartsWith(previous+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("GAME_COOK_REUSE_PATH");NoLinks(path);
                long length=entry.GetProperty("bytes").GetInt64();total=checked(total+length);if(length<0||total>128L*1024*1024)throw new InvalidDataException("GAME_COOK_REUSE_BOUNDS");
                var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);held.Add(stream);
                string hash=Convert.ToHexStringLower(SHA256.HashData(stream));if(stream.Length!=length||hash!=entry.GetProperty("sha256").GetString())throw new InvalidDataException("GAME_COOK_REUSE_HASH");
                if(name=="plan.json"&&hash!=planHash||name=="scene.json"&&hash!=sceneHash)throw new InvalidDataException("GAME_COOK_REUSE_INPUT");
                stream.Position=0;files.Add((name,stream,hash));lines.Add($"{name}|{length}|{hash}");
            }
            if(!new[]{"plan.json","scene.json","packet.json","native/surface.dpv","web/plan/authoring.manifest.json"}.All(names.Contains)||Hash(Encoding.UTF8.GetBytes(string.Join('\n',lines)))!=r.GetProperty("generation").GetString())throw new InvalidDataException("GAME_COOK_REUSE_GENERATION");
            var actual=Files(previous).ToHashSet(StringComparer.OrdinalIgnoreCase);names.Add("reload.json");if(!actual.SetEquals(names))throw new InvalidDataException("GAME_COOK_REUSE_FILES");
            string staging=output+".candidate-"+Guid.NewGuid().ToString("N");Directory.CreateDirectory(staging);
            foreach(var file in files)
            {
                string dest=Path.Combine(staging,file.Name);Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                using(var target=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None)){file.Stream.CopyTo(target);target.Flush(true);}
                if(FileHash(dest)!=file.Hash)throw new IOException("GAME_COOK_REUSE_COPY");
            }
            File.WriteAllBytes(Path.Combine(staging,"reload.json"),reloadBytes);
            Directory.Move(staging,output);WriteReceipt(output,inputs);Console.WriteLine("GAME_COOK_REUSED: verified generation "+previous);return true;
        }
        catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException or OverflowException or ArgumentException or NotSupportedException)
        {if(Directory.Exists(output)||File.Exists(output))throw;Console.Error.WriteLine("GAME_COOK_REUSE_MISS: "+e.Message+"; performing a new Cook.");return false;}
        finally{foreach(var stream in held)stream.Dispose();}
    }
}
