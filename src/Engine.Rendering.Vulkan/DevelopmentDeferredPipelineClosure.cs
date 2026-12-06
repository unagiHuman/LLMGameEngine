using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed partial class DevelopmentPipelinePackage
{
    private static void ValidateDeferredSettings(RenderPipelineSettings settings)
    {
        ValidateSettings(settings);
        if (settings.HdrColor != RenderHdrColorFormat.Rgba32Float)
            throw new RenderContractException("RENDER_HDR_COLOR_FORMAT_UNSUPPORTED", $"Deferred does not support {settings.HdrColor} main HDR.");
    }

    private static readonly string[] GBufferNames = ["package.json", "layout.json", "fragment.ir.json", "vertex.ir.json", "gbuffer.slang", "fixed-forward.slang", "vertex.spv", "vertex.reflection.json", "gbuffer.spv", "gbuffer.reflection.json"];
    private static readonly string[] GBufferLightingNames = ["package.json", "layout.json", "program.ir.json", "lighting.slang", "lighting.spv", "lighting.reflection.json"];
    private static string DeferredGeometryFolder(int index) => "deferred/geometry" + index.ToString("D2", CultureInfo.InvariantCulture) + "/";
    private static string DeferredOutputFolder(int index) => "deferred/output" + index.ToString("D2", CultureInfo.InvariantCulture) + "/";
    private static string DeferredLayerFolder(int index) => "deferred/layer" + index.ToString("D2", CultureInfo.InvariantCulture) + "/";
    private static string DeferredCubeName(int index) => "deferred/cube" + index.ToString("D3", CultureInfo.InvariantCulture) + ".cube";
    private static (byte[] Configuration, SortedDictionary<string, byte[]> Files) CollectDeferredFiles(MaterialShaderPackage material, RenderPipelineSettings settings, ForwardShaderPaths basePaths,
        string effectsPath, ColorPipelinePlan plan, MaterialProgramLibrary? library, Func<string, byte[]>? fixedResolver = null)
    {
        ValidateDeferredSettings(settings); var deferred = plan.Deferred ?? throw new RenderContractException("DEV_PIPELINE_DEFERRED_REQUIRED");
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        void Add(string folder, IReadOnlyDictionary<string, byte[]> products) { foreach (var product in products) files.Add(folder + product.Key, product.Value); }
        Add("material/", material.ExportFiles());
        foreach (string name in FixedNames) files.Add(name, fixedResolver?.Invoke(name) ?? ReadFixed(name == "effects.comp.spv" ? effectsPath : name == "ui.vert.spv" ? basePaths.UiVertex : basePaths.UiFragment));
        if (library is not null)
        {
            var programs = library.Programs.Values.DistinctBy(p => p.Manifest.CacheKey).OrderBy(p => p.Manifest.CacheKey, StringComparer.Ordinal).ToArray(); var references = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < programs.Length; i++) { string folder = "programs/slot" + i.ToString("D2", CultureInfo.InvariantCulture) + "/"; Add(folder, programs[i].ExportFiles()); references.Add(programs[i].Manifest.CacheKey, folder + "package.json"); }
            var textures = library.Defaults.Values.SelectMany(b => b.Textures.Values).DistinctBy(t => t.ContentSha256).OrderBy(t => t.ContentSha256, StringComparer.Ordinal).ToArray(); var textureReferences = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < textures.Length; i++) { string name = "programs/texture" + i.ToString("D3", CultureInfo.InvariantCulture) + ".ftx2"; files.Add(name, ForwardTexturePayload.Encode(textures[i])); textureReferences.Add(textures[i].ContentSha256, name); }
            var cubes = library.Defaults.Values.SelectMany(b => b.Cubes.Values).DistinctBy(c => c.ContentSha256).OrderBy(c => c.ContentSha256, StringComparer.Ordinal).ToArray(); var cubeReferences = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < cubes.Length; i++) { string name = "programs/cube" + i.ToString("D3", CultureInfo.InvariantCulture) + ".cube"; files.Add(name, CubePayload.Encode(cubes[i])); cubeReferences.Add(cubes[i].ContentSha256, name); }
            files.Add("programs/library.json", Encoding.UTF8.GetBytes(MaterialProgramLibraryJson.Write(library, p => references[p.Manifest.CacheKey], t => textureReferences[t.ContentSha256], c => cubeReferences[c.ContentSha256])));
        }
        var geometryProducts = deferred.GeometryPrograms.Values.Append(deferred.DefaultGeometry)
            .Concat(deferred.Layers.Values.Where(l=>l.DefaultGeometry is not null).SelectMany(l=>l.GeometryPrograms!.Values.Append(l.DefaultGeometry!)))
            .DistinctBy(p => p.Manifest.CacheKey).OrderBy(p => p.Manifest.CacheKey, StringComparer.Ordinal).ToArray();
        // The owned package keeps its existing nine geometry slots, including all
        // explicitly selected layer products; independent layouts do not enlarge capacity.
        if(ArchiveFor(plan) is null&&geometryProducts.Length>MaterialProgramLibrary.MaximumPrograms+1)throw new RenderContractException("DEV_PIPELINE_DEFERRED_GEOMETRY_CAPACITY");
        var geometryReferences = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < geometryProducts.Length; i++) { string folder = DeferredGeometryFolder(i); Add(folder, geometryProducts[i].ExportFiles()); geometryReferences.Add(geometryProducts[i].Manifest.CacheKey, folder + "package.json"); }
        Add("deferred/lighting/", deferred.Lighting.ExportFiles());
        if (deferred.Guides is { } guides) Add("deferred/guides/", guides.ExportFiles());
        var outputReferences=new Dictionary<string,string>(StringComparer.Ordinal){[deferred.Lighting.Manifest.CacheKey]="deferred/lighting/package.json"};
        if(deferred.Guides is {} guideReference)outputReferences[guideReference.Manifest.CacheKey]="deferred/guides/package.json";
        int outputIndex=0;foreach(var o in deferred.Outputs.OrderBy(p=>p.Key,StringComparer.Ordinal))
        {
            if(outputReferences.ContainsKey(o.Value.Package.Manifest.CacheKey))continue;
            string folder=DeferredOutputFolder(outputIndex++);Add(folder,o.Value.Package.ExportFiles());outputReferences.Add(o.Value.Package.Manifest.CacheKey,folder+"package.json");
        }
        int layerIndex=0;foreach(var layer in deferred.Layers.OrderBy(p=>p.Key,StringComparer.Ordinal))
        {
            if(outputReferences.ContainsKey(layer.Value.Package.Manifest.CacheKey))continue;
            string folder=DeferredLayerFolder(layerIndex++);Add(folder,layer.Value.Package.ExportFiles());outputReferences.Add(layer.Value.Package.Manifest.CacheKey,folder+"package.json");
        }
        var lightingCubes = deferred.Binding.Cubes.Values.Concat(deferred.Outputs.Values.SelectMany(o=>o.Binding.Cubes.Values)).Concat(deferred.Layers.Values.SelectMany(layer=>layer.Binding.Cubes.Values)).DistinctBy(c => c.ContentSha256).OrderBy(c => c.ContentSha256, StringComparer.Ordinal).ToArray(); var lightingCubeReferences = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < lightingCubes.Length; i++) { string name = DeferredCubeName(i); files.Add(name, CubePayload.Encode(lightingCubes[i])); lightingCubeReferences.Add(lightingCubes[i].ContentSha256, name); }
        var shaders = plan.Passes.Where(p => p.Shader is not null).Select(p => p.Shader!).DistinctBy(p => p.Manifest.CacheKey).OrderBy(p => p.Manifest.CacheKey, StringComparer.Ordinal).ToArray(); var shaderReferences = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < shaders.Length; i++) { string folder = ShaderFolder(i); Add(folder, shaders[i].ExportFiles()); shaderReferences.Add(shaders[i].Manifest.CacheKey, folder + "package.json"); }
        var colorTextures = plan.Passes.SelectMany(p => p.Samples.Values).Where(p => p.Asset is not null).Select(p => p.Asset!).DistinctBy(t => t.ContentSha256).OrderBy(t => t.ContentSha256, StringComparer.Ordinal).ToArray(); var colorReferences = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < colorTextures.Length; i++) { string name = TextureName(i); files.Add(name, ForwardTexturePayload.Encode(colorTextures[i])); colorReferences.Add(colorTextures[i].ContentSha256, name); }
        var colorCubeReferences=AddColorCubes(files,plan);
        AddImagePacking(files,effectsPath,plan,fixedResolver);
        files.Add(ColorPlanName, Encoding.UTF8.GetBytes(ColorPipelineJson.Write(plan, p => shaderReferences[p.Manifest.CacheKey], s => s.CubeAsset is{} cube?colorCubeReferences[cube.ContentSha256]:colorReferences[s.Asset!.ContentSha256],
            d => RenderDeferredPipelineJson.Write(d, p => geometryReferences[p.Manifest.CacheKey], p => outputReferences.TryGetValue(p.Manifest.CacheKey,out var outputReference) ? outputReference : ReferenceEquals(p, d.Guides) ? "deferred/guides/package.json" : "deferred/lighting/package.json", c => lightingCubeReferences[c.ContentSha256]),dataTextureReferences:DataTextureWriter(files,plan))));
        byte[] configuration = JsonSerializer.SerializeToUtf8Bytes(settings, DevelopmentPipelineJson.Default.RenderPipelineSettings);
        return (configuration, files);
    }
    private static byte[] CreateDeferred(MaterialShaderPackage material, RenderPipelineSettings settings, ForwardShaderPaths basePaths,
        string effectsPath, ColorPipelinePlan plan, MaterialProgramLibrary? library, Func<string, byte[]>? fixedResolver = null)
    {
        PreflightArchiveExports(material,null,plan,library);
        var (configuration, files) = CollectDeferredFiles(material, settings, basePaths, effectsPath, plan, library, fixedResolver);
        if(ArchiveFor(plan) is {} archiveBudget)return SaveBudgetClosure(configuration,files,5,archiveBudget);
        long rawLength = 8L + configuration.Length + files.Sum(p => 2L + Encoding.UTF8.GetByteCount(p.Key) + 4 + p.Value.Length);
        if (rawLength > MaximumExpandedBytes || files.Count > 768) throw DeferredCapacityError(configuration, files);
        byte[] Raw(bool packed)
        {
            using var stream = new MemoryStream(); using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(configuration.Length); writer.Write(configuration); writer.Write(files.Count);
                foreach (var file in files)
                {
                    byte[] name = Encoding.UTF8.GetBytes(file.Key); if (name.Length is < 1 or > 96 || file.Value.Length is < 1 or > 1048576) throw new RenderContractException("DEV_PIPELINE_FILE_SIZE");
                    byte[] value = packed && file.Key.EndsWith(".spv", StringComparison.Ordinal) ? PipelineSpirvPacking.Pack(file.Value) : file.Value;
                    writer.Write((ushort)name.Length); writer.Write(name); writer.Write(value.Length); writer.Write(value);
                }
            }
            if (stream.Length > MaximumExpandedBytes || files.Count > 768) throw DeferredCapacityError(configuration, files); return stream.ToArray();
        }
        byte[] data = Raw(false), compressed = new byte[BrotliEncoder.GetMaxCompressedLength(data.Length)];
        int Compress() { if (!BrotliEncoder.TryCompress(data, compressed, out int compressedCount, quality: 5, window: 22)) throw new RenderContractException("DEV_PIPELINE_COMPRESSION"); if (compressedCount + 16 > MaximumBytes && !BrotliEncoder.TryCompress(data, compressed, out compressedCount, quality: 9, window: 22)) throw new RenderContractException("DEV_PIPELINE_COMPRESSION"); return compressedCount; }
        int count = Compress(), encoding = 0;
        if (count + 16 > MaximumBytes) { encoding = 1; data = Raw(true); count = Compress(); }
        if (count + 16 > MaximumBytes) throw new RenderContractException("DEV_PIPELINE_SIZE");
        var result = new byte[count + 16]; "DPV5"u8.CopyTo(result); BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4), data.Length); BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8), count); BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(12), encoding); compressed.AsSpan(0, count).CopyTo(result.AsSpan(16)); _ = Load(result); return result;
    }
    private static DevelopmentPipelinePackage LoadDeferred(byte[] owned,PipelineArchiveBudget? budget=null,string? physicalHash=null)
    {
        try
        {
            byte[] data;int encoding=0;
            if(budget is not null)data=owned;
            else
            {
            if (owned.Length < 17) throw new RenderContractException("DEV_PIPELINE_COMPRESSION"); int length = BinaryPrimitives.ReadInt32LittleEndian(owned.AsSpan(4)), compressed = BinaryPrimitives.ReadInt32LittleEndian(owned.AsSpan(8)); encoding = BinaryPrimitives.ReadInt32LittleEndian(owned.AsSpan(12));
            if (length is <= 0 or > MaximumExpandedBytes || compressed != owned.Length - 16 || encoding is not (0 or 1)) throw new RenderContractException("DEV_PIPELINE_EXPANDED_SIZE");
            data = new byte[length]; using (var decoder = new BrotliDecoder()) { var status = decoder.Decompress(owned.AsSpan(16), data, out int consumed, out int written); if (status != OperationStatus.Done || consumed != compressed || written != length) throw new RenderContractException("DEV_PIPELINE_COMPRESSION"); }

            }
            using var stream = new MemoryStream(data, false); using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            int settingsLength = reader.ReadInt32(); if (settingsLength is <= 0 or > 4096 || settingsLength > stream.Length - stream.Position) throw new RenderContractException("DEV_PIPELINE_SETTINGS_SIZE"); byte[] configuration = reader.ReadBytes(settingsLength);
            using (var document = JsonDocument.Parse(configuration)) { var root = document.RootElement; if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != root.EnumerateObject().Count()) throw new RenderContractException("DEV_PIPELINE_SETTINGS_SCHEMA"); }
            var settings = JsonSerializer.Deserialize(configuration, DevelopmentPipelineJson.Default.RenderPipelineSettings) ?? throw new RenderContractException("DEV_PIPELINE_SETTINGS"); ValidateDeferredSettings(settings);
            int count = reader.ReadInt32(); if(count<18||count>(budget is null?768:(stream.Length-stream.Position)/7)) throw new RenderContractException("DEV_PIPELINE_FILES"); var files = new Dictionary<string, byte[]>(StringComparer.Ordinal); string previous = "";
            for (int i = 0; i < count; i++)
            {
                int names = reader.ReadUInt16(); if (names is <= 0 or > 96 || names > stream.Length - stream.Position) throw new RenderContractException("DEV_PIPELINE_FILENAME"); string name = new UTF8Encoding(false, true).GetString(reader.ReadBytes(names));
                if (string.CompareOrdinal(previous, name) >= 0 || name.Contains("..", StringComparison.Ordinal) || name.StartsWith('/') || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('/' or '_' or '-' or '.'))) throw new RenderContractException("DEV_PIPELINE_FILENAME"); previous = name;
                int bytes = reader.ReadInt32(); if(bytes<=0||bytes>(budget?.FileBytes??1048576)|| bytes > stream.Length - stream.Position) throw new RenderContractException("DEV_PIPELINE_FILE_SIZE"); byte[] value = reader.ReadBytes(bytes);if(budget is not null&&name.EndsWith(".spv",StringComparison.Ordinal))value=PipelineSpirvPacking.Unpack(value,budget); if (encoding == 1 && name.EndsWith(".spv", StringComparison.Ordinal)) value = PipelineSpirvPacking.Unpack(value); files.Add(name, value);
            }
            if (stream.Position != stream.Length) throw new RenderContractException("DEV_PIPELINE_FILES"); var used = new HashSet<string>(StringComparer.Ordinal);
            byte[] Read(string name) { if (!files.TryGetValue(name, out var value)) throw new RenderContractException("DEV_PIPELINE_FILES"); used.Add(name); return value; }
            var material = ReadMaterialClosure("material/", Read);
            var materialCache = new Dictionary<string, MaterialShaderPackage>(StringComparer.Ordinal);
            MaterialShaderPackage Material(string reference) { if (materialCache.TryGetValue(reference, out var cached)) return cached; if (!(budget is null?Enumerable.Range(0,8).Any(i=>reference=="programs/slot"+i.ToString("D2",System.Globalization.CultureInfo.InvariantCulture)+"/package.json"):SlotReference(reference,"programs/slot","/package.json",2)&&files.ContainsKey(reference))) throw new RenderContractException("MATERIAL_LIBRARY_REFERENCE"); var result = ReadMaterialClosure(reference[..^"package.json".Length], Read); materialCache.Add(reference, result); return result; }
            var textureCache = new Dictionary<string, Texture2DAsset>(StringComparer.Ordinal);
            Texture2DAsset Texture(string reference) { if (textureCache.TryGetValue(reference, out var cached)) return cached; if (!Enumerable.Range(0, 512).Any(i => reference == "programs/texture" + i.ToString("D3", CultureInfo.InvariantCulture) + ".ftx2")) throw new RenderContractException("MATERIAL_LIBRARY_REFERENCE"); var result = ForwardTexturePayload.Decode(Read(reference)); textureCache.Add(reference, result); return result; }
            var materialCubeCache = new Dictionary<string, TextureCubeAsset>(StringComparer.Ordinal);
            TextureCubeAsset MaterialCube(string reference) { if (materialCubeCache.TryGetValue(reference, out var cached)) return cached; if (!Enumerable.Range(0, 512).Any(i => reference == "programs/cube" + i.ToString("D3", CultureInfo.InvariantCulture) + ".cube")) throw new RenderContractException("MATERIAL_LIBRARY_REFERENCE"); var result = CubePayload.Decode(Read(reference)); materialCubeCache.Add(reference, result); return result; }
            var library = files.ContainsKey("programs/library.json") ? MaterialProgramLibraryJson.Read(Read("programs/library.json"), "", Material, Texture, MaterialCube,budget is null?null:new RenderBudgetPolicy(long.MaxValue,budget.ExpandedBytes)) : null;
            var shaderCache = new Dictionary<string, PostShaderPackage>(StringComparer.Ordinal);
            PostShaderPackage Shader(string reference) { if (shaderCache.TryGetValue(reference, out var cached)) return cached; if (!(budget is null?Enumerable.Range(0,24).Any(i=>reference==ShaderFolder(i)+"package.json"):SlotReference(reference,"color/shader","/package.json",2)&&files.ContainsKey(reference))) throw new RenderContractException("DEV_PIPELINE_COLOR_REFERENCE"); var result = PostShaderPackage.LoadFiles(PostNames.ToDictionary(n => n, n => Read(reference[..^"package.json".Length] + n), StringComparer.Ordinal)); shaderCache.Add(reference, result); return result; }
            var colorTextureCache = new Dictionary<string, ColorSampleBinding>(StringComparer.Ordinal);
            ColorSampleBinding ColorTexture(string reference) { if (colorTextureCache.TryGetValue(reference, out var cached)) return cached; if (!(budget is null?Enumerable.Range(0,14).Any(i=>reference==TextureName(i)):SlotReference(reference,"color/texture",".ftx2",2)&&files.ContainsKey(reference))) throw new RenderContractException("DEV_PIPELINE_COLOR_REFERENCE"); var result = ColorSampleBinding.Texture(ForwardTexturePayload.Decode(Read(reference))); colorTextureCache.Add(reference, result); return result; }
            var geometryCache = new Dictionary<string, RenderGBufferPackage>(StringComparer.Ordinal);
            RenderGBufferPackage Geometry(string reference) { if (geometryCache.TryGetValue(reference, out var cached)) return cached; if (!(budget is null?Enumerable.Range(0,9).Any(i=>reference==DeferredGeometryFolder(i)+"package.json"):SlotReference(reference,"deferred/geometry","/package.json",2)&&files.ContainsKey(reference))) throw new RenderContractException("DEV_PIPELINE_DEFERRED_REFERENCE");string folder=reference[..^"package.json".Length];using var metadata=JsonDocument.Parse(Read(reference));var names=metadata.RootElement.GetProperty("schemaVersion").GetInt32()==2?GBufferNames.Concat(new[]{"grass-compute.slang","grass-place.spv","grass-place.reflection.json","grass-compact.spv","grass-compact.reflection.json"}):GBufferNames;var result = RenderGBufferPackage.LoadFiles(names.ToDictionary(n => n, n => Read(folder + n), StringComparer.Ordinal)); geometryCache.Add(reference, result); return result; }
            RenderGBufferLightingPackage Lighting(string reference) { if (reference is not ("deferred/lighting/package.json" or "deferred/guides/package.json") && !Enumerable.Range(0,RenderDeferredLightingOutput.MaximumOutputs).Any(i=>reference==DeferredOutputFolder(i)+"package.json") && !Enumerable.Range(0,RenderDeferredLayerDefinition.MaximumLayers).Any(i=>reference==DeferredLayerFolder(i)+"package.json")) throw new RenderContractException("DEV_PIPELINE_DEFERRED_REFERENCE"); string folder = reference[..^"package.json".Length]; return RenderGBufferLightingPackage.LoadFiles(GBufferLightingNames.ToDictionary(n => n, n => Read(folder + n), StringComparer.Ordinal)); }
            var lightingCubeCache = new Dictionary<string, TextureCubeAsset>(StringComparer.Ordinal);
            TextureCubeAsset LightingCube(string reference) { if (lightingCubeCache.TryGetValue(reference, out var cached)) return cached; if (!Enumerable.Range(0, 4*(1+RenderDeferredLightingOutput.MaximumOutputs+RenderDeferredLayerDefinition.MaximumLayers)).Any(i => reference == DeferredCubeName(i))) throw new RenderContractException("DEV_PIPELINE_DEFERRED_REFERENCE"); var result = CubePayload.Decode(Read(reference)); lightingCubeCache.Add(reference, result); return result; }
            var plan = ColorPipelineJson.Read(Read(ColorPlanName), "", Shader, ColorTexture, d => RenderDeferredPipelineJson.Read(d, "", Geometry, Lighting, LightingCube),ColorCubeResolver(Read,budget),Read);
            if (plan.Deferred is null) throw new RenderContractException("DEV_PIPELINE_DEFERRED_REQUIRED");
            var effects = SpirvAsset.Decode(Read("effects.comp.spv"), 5, "portable-effects"); var vertex = SpirvAsset.Decode(Read("ui.vert.spv"), 0, "portable-ui-vertex"); var fragment = SpirvAsset.Decode(Read("ui.frag.spv"), 4, "portable-ui-fragment");
            var packing=ReadImagePacking(plan,Read);var validator=ReadTransientValidation(plan,files,Read);var geometryValidator=ReadGeometryValidation(plan,Read);if (used.Count != files.Count) throw new RenderContractException("DEV_PIPELINE_DEFERRED_UNUSED_FILE"); return new(settings, material, null, effects, vertex, fragment, physicalHash??PostShaderPackage.Hash(owned), plan, library,packing,validator,geometryValidator);
        }
        catch (Exception error) when (error is EndOfStreamException or JsonException or DecoderFallbackException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException or OverflowException)
        { throw new RenderContractException("DEV_PIPELINE_DEFERRED_SCHEMA"); }
    }
}
