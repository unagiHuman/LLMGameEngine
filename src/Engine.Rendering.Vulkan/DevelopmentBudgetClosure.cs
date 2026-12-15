using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed partial class DevelopmentPipelinePackage
{
    private const int BudgetHeaderBytes=80;
    public PipelineArchiveBudget? ArchiveBudget {get;private set;}
    // Scene inputs can span multiple arrays. A DPV closure is a single byte[] with
    // 32-bit offsets. Project only the archive budget, keeping the scene policy intact.
    private static PipelineArchiveBudget? ArchiveFor(ColorPipelinePlan? plan)=>plan?.ResourceProfile==RenderResourceProfile.DeviceBudget
        ?PipelineArchiveBudget.FromInputBytes(Math.Min(int.MaxValue, plan.BudgetPolicy.InputBytes)):null;
    private static void PreflightArchiveExports(MaterialShaderPackage material,PostShaderPackage? post,ColorPipelinePlan? plan,MaterialProgramLibrary? library)
    {
        if(ArchiveFor(plan) is not {} budget)return;
        long total=0;int largest=0;
        void Add((long Bytes,int Largest,int Count) value){total=checked(total+value.Bytes+value.Count*102L);largest=Math.Max(largest,value.Largest);}
        void Payload(int bytes){total=checked(total+bytes+102L);largest=Math.Max(largest,bytes);}
        Add(material.ProductSize);if(post is not null)Add(post.ProductSize);
        foreach(var product in library?.Programs.Values.DistinctBy(p=>p.Manifest.CacheKey)??Enumerable.Empty<MaterialShaderPackage>())Add(product.ProductSize);
        foreach(var product in plan!.Passes.Where(p=>p.Shader is not null).Select(p=>p.Shader!).DistinctBy(p=>p.Manifest.CacheKey))Add(product.ProductSize);
        foreach(var texture in plan.Passes.SelectMany(p=>p.Samples.Values).Where(s=>s.Asset is not null).Select(s=>s.Asset!).DistinctBy(t=>t.ContentSha256))Payload(checked(texture.LogicalBytes+4096));
        foreach(var cube in plan.Passes.SelectMany(p=>p.Samples.Values).Where(s=>s.CubeAsset is not null).Select(s=>s.CubeAsset!).DistinctBy(c=>c.ContentSha256))Payload(checked(cube.LogicalBytes+16));
        if(library is not null)
        {
            foreach(var texture in library.Defaults.Values.SelectMany(b=>b.Textures.Values).DistinctBy(t=>t.ContentSha256))Payload(checked(texture.LogicalBytes+4096));
            foreach(var cube in library.Defaults.Values.SelectMany(b=>b.Cubes.Values).DistinctBy(c=>c.ContentSha256))Payload(checked(cube.LogicalBytes+16));
        }
        if(plan.Deferred is {} deferred)
        {
            foreach(var product in deferred.GeometryPrograms.Values.Append(deferred.DefaultGeometry)
                .Concat(deferred.Layers.Values.Where(l=>l.DefaultGeometry is not null).SelectMany(l=>l.GeometryPrograms!.Values.Append(l.DefaultGeometry!))).DistinctBy(p=>p.Manifest.CacheKey))Add(product.ProductSize);
            foreach(var product in new[]{deferred.Lighting}.Concat(deferred.Guides is {} guides?[guides]:[])
                .Concat(deferred.Outputs.Values.Select(o=>o.Package)).Concat(deferred.Layers.Values.Select(l=>l.Package)).DistinctBy(p=>p.Manifest.CacheKey))Add(product.ProductSize);
            foreach(var cube in deferred.Binding.Cubes.Values.Concat(deferred.Outputs.Values.SelectMany(o=>o.Binding.Cubes.Values))
                .Concat(deferred.Layers.Values.SelectMany(l=>l.Binding.Cubes.Values)).DistinctBy(c=>c.ContentSha256))Payload(checked(cube.LogicalBytes+16));
        }
        budget.Check(0,total,largest,checked(total*8));
    }
    private static bool BudgetPath(string name)=>name.Length is >0 and <=96&&!name.Contains("..",StringComparison.Ordinal)
        &&!name.StartsWith('/')&&!name.EndsWith('/')&&!name.Contains("//",StringComparison.Ordinal)
        &&name.All(c=>char.IsAsciiLetterOrDigit(c)||c is '/' or '_' or '-' or '.');
    private static bool SlotReference(string reference,string prefix,string suffix,int digits)
    {
        if(!reference.StartsWith(prefix,StringComparison.Ordinal)||!reference.EndsWith(suffix,StringComparison.Ordinal))return false;
        var number=reference.AsSpan(prefix.Length,reference.Length-prefix.Length-suffix.Length);
        return int.TryParse(number,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out int slot)
            &&slot>=0&&number.SequenceEqual(slot.ToString("D"+digits,System.Globalization.CultureInfo.InvariantCulture));
    }
    private static byte[] SaveBudgetClosure(byte[] configuration,SortedDictionary<string,byte[]> files,int kind,PipelineArchiveBudget budget)
    {
        long rawLength=checked((kind==2?12L:8L)+configuration.Length+files.Sum(p=>checked(6L+Encoding.UTF8.GetByteCount(p.Key)+p.Value.Length)));
        long largest=files.Count==0?0:files.Max(p=>(long)p.Value.Length);
        budget.Check(0,rawLength,largest,checked(rawLength*8+BudgetHeaderBytes));
        if(files.Any(p=>!BudgetPath(p.Key)||p.Value.Length==0))throw new RenderContractException("DEV_PIPELINE_FILENAME");
        using var stream=new MemoryStream(checked((int)rawLength));
        using(var writer=new BinaryWriter(stream,Encoding.UTF8,true))
        {
            if(kind==2)writer.Write("DPV2"u8);
            writer.Write(configuration.Length);writer.Write(configuration);writer.Write(files.Count);
            foreach(var file in files){var name=Encoding.UTF8.GetBytes(file.Key);writer.Write((ushort)name.Length);writer.Write(name);var value=file.Key.EndsWith(".spv",StringComparison.Ordinal)?PipelineSpirvPacking.Pack(file.Value,budget):file.Value;writer.Write(value.Length);writer.Write(value);}
        }
        byte[] raw=stream.ToArray();
        var compressed=new byte[BrotliEncoder.GetMaxCompressedLength(raw.Length)];
        if(!BrotliEncoder.TryCompress(raw,compressed,out int count,quality:5,window:22))throw new RenderContractException("DEV_PIPELINE_COMPRESSION");
        budget.Check(checked((long)count+BudgetHeaderBytes),rawLength,largest,checked(rawLength*8+BudgetHeaderBytes));
        var result=new byte[checked(count+BudgetHeaderBytes)];"DPV7"u8.CopyTo(result);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4),kind);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8),raw.Length);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(12),count);
        BinaryPrimitives.WriteInt64LittleEndian(result.AsSpan(16),budget.FileBytes);BinaryPrimitives.WriteInt64LittleEndian(result.AsSpan(24),budget.ExpandedBytes);
        BinaryPrimitives.WriteInt64LittleEndian(result.AsSpan(32),budget.SavedBytes);BinaryPrimitives.WriteInt64LittleEndian(result.AsSpan(40),budget.WorkingBytes);
        SHA256.HashData(raw).CopyTo(result.AsSpan(48,32));compressed.AsSpan(0,count).CopyTo(result.AsSpan(BudgetHeaderBytes));
        _=Load(result,budget);return result;
    }
    public static DevelopmentPipelinePackage Load(byte[] payload,PipelineArchiveBudget budget)
    {
        ArgumentNullException.ThrowIfNull(payload);ArgumentNullException.ThrowIfNull(budget);
        if(payload.Length<4||!payload.AsSpan(0,4).SequenceEqual("DPV7"u8))return Load(payload);
        if(payload.Length<BudgetHeaderBytes)throw new RenderContractException("DEV_PIPELINE_BUDGET_HEADER");
        int kind=BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(4)),length=BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(8)),count=BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(12));
        if(kind is not(2 or 3 or 5)||length<12||count<=0||count!=payload.Length-BudgetHeaderBytes)throw new RenderContractException("DEV_PIPELINE_BUDGET_HEADER");
        var declared=new PipelineArchiveBudget(BinaryPrimitives.ReadInt64LittleEndian(payload.AsSpan(32)),BinaryPrimitives.ReadInt64LittleEndian(payload.AsSpan(24)),BinaryPrimitives.ReadInt64LittleEndian(payload.AsSpan(16)),BinaryPrimitives.ReadInt64LittleEndian(payload.AsSpan(40)));
        budget.Check(declared.SavedBytes,declared.ExpandedBytes,declared.FileBytes,declared.WorkingBytes);
        declared.Check(payload.Length,length,0,checked((long)length*8+2L*payload.Length));
        var owned=payload.ToArray();var raw=new byte[length];
        using(var decoder=new BrotliDecoder())
        {
            var status=decoder.Decompress(owned.AsSpan(BudgetHeaderBytes),raw,out int consumed,out int written);
            if(status!=OperationStatus.Done||consumed!=count||written!=length)throw new RenderContractException("DEV_PIPELINE_COMPRESSION");
        }
        if(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(raw),owned.AsSpan(48,32)))throw new RenderContractException("DEV_PIPELINE_BODY_HASH");
        string hash=PostShaderPackage.Hash(owned);
        try
        {
            var package=kind switch{2=>LoadColor(raw,hash,declared),3=>LoadPrograms(raw,declared,hash),5=>LoadDeferred(raw,declared,hash),_=>throw new RenderContractException("DEV_PIPELINE_VERSION")};
            if(package.ColorPipeline?.ResourceProfile!=RenderResourceProfile.DeviceBudget)throw new RenderContractException("DEV_PIPELINE_BUDGET_PROFILE");
            package.ArchiveBudget=declared;return package;
        }
        catch(Exception error)when(error is EndOfStreamException or System.Text.Json.JsonException or DecoderFallbackException or ArgumentException or OverflowException or InvalidOperationException or KeyNotFoundException)
        {throw new RenderContractException("DEV_PIPELINE_BUDGET_SCHEMA");}
    }
    public static DevelopmentPipelinePackage ReadFile(string path,PipelineArchiveBudget? budget=null)
    {
        byte[] bytes=ShaderProductLimits.Read(path,checked((int)(budget?.SavedBytes??MaximumBytes)));
        return budget is null?Load(bytes):Load(bytes,budget);
    }
}
