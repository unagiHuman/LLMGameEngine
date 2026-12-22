using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record PostShaderManifest(int SchemaVersion,string CompilerId,string CompilerSha256,string Target,string Profile,
    string BindingAbi,string SourceEntry,string BinaryEntry,string IrSha256,string SourceSha256,string BinarySha256,string ReflectionSha256,string CacheKey)
{[JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]public ShaderComputePairOutputs? ComputePairOutputs{get;init;}}

/// <summary>Cooked developer shader, structurally guarded and layout checked; not a sandbox for hostile GPU programs.</summary>
public sealed class PostShaderPackage
{
    public const string Abi="engine-post-64-v1";
    /// <summary>The pinned slangc of this host. Packages name the compiler that built them, so macOS has its own identity.</summary>
    public static string CompilerBinarySha256=>AppleHost.IsCurrent // an iPhone reads the packages a Mac cooked
        ?"d1d7dd986a765023b269efae76442107e521f2497f5145245dd87cd6e25e22cc"
        :"ed6092430562bfe4d82696abcef23134efdc15caff1f7cfc730b8bb26d930ddb";
    private readonly SpirvAsset asset;
    private readonly Dictionary<string,byte[]> ownedFiles;
    internal (long Bytes,int Largest,int Count) ProductSize=>DeclarationOnly?throw new RenderContractException("AUTHORING_DECLARATION_NOT_PUBLISHABLE"):(ownedFiles.Values.Sum(v=>(long)v.Length),ownedFiles.Values.Max(v=>v.Length),ownedFiles.Count);
    /// <summary>Return independent owned files for portable storage.</summary>
    public Dictionary<string,byte[]> ExportFiles()=>DeclarationOnly?throw new RenderContractException("AUTHORING_DECLARATION_NOT_PUBLISHABLE"):ownedFiles.ToDictionary(p=>p.Key,p=>p.Value.ToArray(),StringComparer.Ordinal);
    public PostShaderManifest Manifest { get; }
    public ShaderProgram Program { get; }
    public string PackagePath { get; }
    private PostShaderPackage(string path,PostShaderManifest manifest,SpirvAsset asset,ShaderProgram program,Dictionary<string,byte[]> files){PackagePath=path;Manifest=manifest;this.asset=asset;Program=program;ownedFiles=files;}
    internal bool DeclarationOnly { get; private init; }
    internal bool MapsDisplayDepth { get; private init; }
    internal bool HasSceneImage { get; private init; }
    internal bool HasDisplayImage { get; private init; }
    internal bool HasColorAttachment { get; private init; }
    internal bool UsesFragmentStage { get; private init; }
    internal SpirvAsset Asset()=>DeclarationOnly?throw new RenderContractException("AUTHORING_DECLARATION_NOT_GPU_PRODUCT"):asset;
    internal static PostShaderPackage Capture(ShaderProgram program,RenderShaderKind kind,bool packed)
    {
        var generated=ShaderDevelopmentCooker.Generate(program,kind,packed);
        if(!generated.Success)throw new ShaderBuildException(generated.Diagnostics.First());
        var hash=program.IrSha256;
        return new("<uncooked-declaration>",new(0,"uncooked","","","",generated.Manifest!.BindingAbi,"","",hash,"","","",hash){ComputePairOutputs=program.ComputePairOutputs},null!,program,new()) {DeclarationOnly=true};
    }
    public static PostShaderPackage Load(string manifestPath)=>LoadCore(manifestPath,null);
    internal static PostShaderPackage LoadFiles(IReadOnlyDictionary<string,byte[]> files)=>LoadCore("portable-post/package.json",files);
    internal static PostShaderPackage LoadFilesForCook(IReadOnlyDictionary<string,byte[]> files,
        ShaderProgram program, ShaderCookDependencyReceipt dependency)
        => LoadCore("portable-post/package.json", files, program, dependency);
    private static PostShaderPackage LoadCore(string manifestPath,IReadOnlyDictionary<string,byte[]>? files,
        ShaderProgram? requestedProgram = null, ShaderCookDependencyReceipt? dependency = null)
    {
        string path=Path.GetFullPath(manifestPath),folder=Path.GetDirectoryName(path)!;
        var owned=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        byte[] ReadOwned(string file,int limit)
        {
            string name=Path.GetFileName(file);byte[] value=files is null?Read(file,limit):files.TryGetValue(name,out var supplied)&&supplied.Length<=limit?supplied.ToArray():throw new RenderContractException("POST_PACKAGE_FILE");
            if(value.Length is <=0||value.Length>limit)throw new RenderContractException("POST_PACKAGE_SIZE");owned.Add(name,value);return value;
        }
        byte[] manifestBytes=ReadOwned(path,65536);
        var m=JsonSerializer.Deserialize(manifestBytes,PostPackageJson.Default.PostShaderManifest)??throw new RenderContractException("POST_PACKAGE_SCHEMA");
        if(m.BindingAbi is null)throw new RenderContractException("POST_PACKAGE_CONTRACT");
        string bindingAbi=RenderCubeSampling.WithoutCubeAbi(ComputeShaderAuthoring.WithoutPairOutputs(ComputeShaderAuthoring.WithoutPackedBuffers(m.BindingAbi)));
        if(m.SchemaVersion is not (1 or 2)||m.CompilerId!="slang-2026.19"||m.CompilerSha256!=CompilerBinarySha256||m.Target!="spirv"||m.Profile!="spirv_1_3"||bindingAbi is not(Abi or ColorShaderAuthoring.BindingAbi or ColorShaderAuthoring.SampledBindingAbi or ColorShaderAuthoring.ViewBindingAbi or ColorShaderAuthoring.ViewSampledBindingAbi or ColorShaderAuthoring.SurfaceSampledBindingAbi or ColorShaderAuthoring.SurfaceViewSampledBindingAbi or ColorShaderAuthoring.CoordinateBindingAbi or ColorShaderAuthoring.CoordinateSampledBindingAbi or ColorShaderAuthoring.SurfaceCoordinateBindingAbi or ColorShaderAuthoring.MotionBindingAbi or ComputeShaderAuthoring.MotionBindingAbi or ComputeShaderAuthoring.BindingAbi or ComputeShaderAuthoring.SurfaceBindingAbi or ComputeShaderAuthoring.ViewBindingAbi or ComputeShaderAuthoring.SurfaceViewBindingAbi or ColorShaderAuthoring.SurfaceBufferBindingAbi or ComputeShaderAuthoring.SurfaceBufferBindingAbi or RenderShadowSampling.ColorBindingAbi or RenderShadowSampling.ComputeBindingAbi)||ComputeShaderAuthoring.UsesPackedBuffers(m.BindingAbi)&&bindingAbi==Abi||m.SourceEntry!="authoredMain"||m.BinaryEntry!="main")throw new RenderContractException("POST_PACKAGE_CONTRACT");
        foreach(string value in new[]{m.CompilerSha256,m.IrSha256,m.SourceSha256,m.BinarySha256,m.ReflectionSha256,m.CacheKey})if(value is null||value.Length!=64||value.Any(c=>c is not(>= '0' and <= '9') and not(>= 'a' and <= 'f')))throw new RenderContractException("POST_PACKAGE_HASH");
        byte[] ir=ReadOwned(Path.Combine(folder,"program.ir.json"),m.SchemaVersion == 2 ? ShaderProductLimits.MaximumIrBytes : ShaderProgram.LegacyInputBytes);
        if(Hash(ir)!=m.IrSha256)throw new RenderContractException("POST_PACKAGE_HASH");
        var program=requestedProgram??ShaderProgram.ParseJson(System.Text.Encoding.UTF8.GetString(ir));
        if ((m.SchemaVersion == 2) != program.ExtendedBudget) throw new RenderContractException("POST_PACKAGE_CONTRACT");
        int limit=ShaderProductLimits.For(program);ShaderProductLimits.Check(ir.Length,program);
        byte[] source=ReadOwned(Path.Combine(folder,"post.slang"),limit),binary=ReadOwned(Path.Combine(folder,"post.comp.spv"),limit),reflection=ReadOwned(Path.Combine(folder,"post.comp.spv.reflection.json"),limit);
        if(Hash(ir)!=m.IrSha256||Hash(source)!=m.SourceSha256||Hash(binary)!=m.BinarySha256||Hash(reflection)!=m.ReflectionSha256||ComputeKey(m)!=m.CacheKey)throw new RenderContractException("POST_PACKAGE_HASH");
        bool color=m.BindingAbi!=Abi,storageCompute=ComputeShaderAuthoring.IsBindingAbi(m.BindingAbi);
        bool packedBuffers=ComputeShaderAuthoring.UsesPackedBuffers(m.BindingAbi);
        if(program.IrSha256!=m.IrSha256||m.ComputePairOutputs!=program.ComputePairOutputs)throw new RenderContractException("POST_PACKAGE_SOURCE");
        bool mapsDisplayDepth = color && !storageCompute && ColorShaderAuthoring.CanMapDisplayDepth(program);
        bool pack = color && !storageCompute && ColorShaderAuthoring.CanPackDisplay(program);
        bool sceneImage = color && !storageCompute && ColorShaderAuthoring.CanSampleDisplayScene(program) &&
            source.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(ColorShaderAuthoring.DisplaySceneBinding)) >= 0;
        bool displayImage = pack && source.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(ColorShaderAuthoring.DisplayImageBinding)) >= 0;
        bool colorAttachment = color && !storageCompute && program.FullscreenFragment &&
            source.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(ColorShaderAuthoring.ColorAttachmentEntry)) >= 0;
        // The same fullscreen IR may have been cooked before display filters
        // could use compute. Validate the stored wrapper, reflection and SPIR-V
        // against its actual stage, including on a cache hit.
        bool fragment = program.FullscreenFragment && (!pack ||
            source.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(ColorShaderAuthoring.FragmentEntry)) >= 0);
        if (dependency is not null)
        {
            // The current Cook already generated and validated the wrapper, or reused an
            // in-process receipt for the exact request. The saved source bytes were hashed above.
            if (dependency.SourceSha256 != m.SourceSha256 || dependency.BindingAbi != m.BindingAbi)
                throw new RenderContractException("POST_PACKAGE_SOURCE");
        }
        else
        {
            var generated=storageCompute?ComputeShaderAuthoring.Generate(program,packedBuffers):color?ColorShaderAuthoring.Generate(program,packedBuffers):PostShaderAuthoring.Generate(program);
            if(!generated.Success||generated.Manifest!.BindingAbi!=m.BindingAbi)throw new RenderContractException("POST_PACKAGE_SOURCE");
            string savedSource=System.Text.Encoding.UTF8.GetString(source);
            string ExpectedSource(bool scalarBuffers,bool legacyDisplayDepth=false)=>storageCompute?ComputeShaderAuthoring.Wrap(program,generated,scalarBuffers):color?ColorShaderAuthoring.Wrap(program,generated,scalarBuffers,legacyDisplayDepth,legacyPack:!displayImage,legacyFragment:!colorAttachment,legacyDisplayFragment:fragment,sceneImage:sceneImage):PostShaderAuthoring.Wrap(program,generated);
            // Retain the previous scalar and vector wrappers for portable product loading.
            if (ExpectedSource(false)!=savedSource && ExpectedSource(true)!=savedSource)
            {
                if (!mapsDisplayDepth || ExpectedSource(false,true)!=savedSource && ExpectedSource(true,true)!=savedSource)
                    throw new RenderContractException("POST_PACKAGE_SOURCE");
                mapsDisplayDepth = false;
            }
        }
        ValidateReflection(System.Text.Encoding.UTF8.GetString(reflection),color,program.Resources.ToArray(),storageCompute,program.ComputePairOutputs is not null,limit,
            program.ComputePairOutputs is { } outputs ? outputs.Ordered().Length - 2 : 0, PostImageSampling.Names(program),
            program.ThreeComparisonDepthNames, pack, displayImage, fragment,
            color && !storageCompute && ColorShaderAuthoring.VectorOutput(program), sceneImage);
        var asset=SpirvAsset.Decode(binary,fragment ? 4u : 5u,path,limit);
        return new(path,m,asset,program,owned){MapsDisplayDepth=mapsDisplayDepth,HasSceneImage=sceneImage,HasDisplayImage=displayImage,HasColorAttachment=colorAttachment,UsesFragmentStage=fragment};
    }
    public static string Hash(ReadOnlySpan<byte> bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static string ComputeKey(PostShaderManifest m)=>Hash(System.Text.Encoding.UTF8.GetBytes(string.Join('\n',new[]{m.SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),m.CompilerId,m.CompilerSha256,m.Target,m.Profile,m.BindingAbi,m.SourceEntry,m.BinaryEntry,m.IrSha256,m.SourceSha256,m.BinarySha256,m.ReflectionSha256})));
    private static byte[] Read(string path,int limit)=>ShaderProductLimits.Read(path,limit);
    public static void ValidateReflection(string json,bool color=false,ShaderResourceBinding[]? resources=null,bool storageCompute=false,bool pairedCompute=false,long maximumBytes=1048576)
        => ValidateReflection(json,color,resources,storageCompute,pairedCompute,maximumBytes,0, [], null);

    private static void ValidateReflection(string json,bool color,ShaderResourceBinding[]? resources,bool storageCompute,bool pairedCompute,
        long maximumBytes,int extras,string[] imageSamplers,IReadOnlySet<string>? depthComparisons,bool displayPack=false, bool displayImage=false, bool fullscreenFragment=false, bool vectorOutput=false,bool sceneImage=false)
    {
        if(pairedCompute&&(!color||!storageCompute))throw new RenderContractException("POST_DESCRIPTOR");
        if(System.Text.Encoding.UTF8.GetByteCount(json)>maximumBytes)throw new RenderContractException("POST_REFLECTION_SIZE");
        try
        {
            using var doc=JsonDocument.Parse(json);var root=doc.RootElement;var entries=root.GetProperty("entryPoints");
            if(entries.GetArrayLength()!=1)throw new RenderContractException("POST_ENTRY");var entry=entries[0];
            if (entry.GetProperty("name").GetString() != "authoredMain" ||
                entry.GetProperty("stage").GetString() != (fullscreenFragment ? "fragment" : "compute") ||
                !fullscreenFragment && !entry.GetProperty("threadGroupSize").EnumerateArray().Select(v => v.GetInt32()).SequenceEqual(new[] { 8, 8, 1 }))
                throw new RenderContractException("POST_ENTRY");
            int resourceCount=resources?.Length??0;
            bool motion=resources?.Any(r=>r.Kind==RenderMotionSampling.Kind)==true;int identityExtra=resources?.Count(r=>r.Kind==RenderIdentitySampling.Kind)??0,shadowExtra=resources?.Any(r=>RenderShadowSampling.IsCascaded(r.Kind))==true?3:0;bool cube=resources?.Any(r=>r.Kind=="textureCube")==true;
            var parameters=root.GetProperty("parameters");if(parameters.GetArrayLength()!=(color?6:3)+resourceCount+(motion?1:0)+identityExtra+shadowExtra+(cube?1:0)+extras+imageSamplers.Length+(displayImage?1:0)||parameters.EnumerateArray().Select(p=>p.GetProperty("name").GetString()).Distinct(StringComparer.Ordinal).Count()!=parameters.GetArrayLength())throw new RenderContractException("POST_DESCRIPTOR");
            if (displayImage)
            {
                var image = parameters.EnumerateArray().Single(item => item.GetProperty("name").GetString() == "displayPixels");
                var binding = image.GetProperty("binding");
                var type = image.GetProperty("type");
                var result = type.GetProperty("resultType");
                if (binding.GetProperty("kind").GetString() != "descriptorTableSlot" || binding.GetProperty("space").GetInt32() != 1 ||
                    binding.GetProperty("index").GetInt32() != 0 || image.GetProperty("format").GetString() != "rgba8" ||
                    type.GetProperty("kind").GetString() != "resource" || type.GetProperty("baseShape").GetString() != "texture2D" ||
                    type.GetProperty("access").GetString() != "readWrite" || result.GetProperty("kind").GetString() != "vector" ||
                    result.GetProperty("elementCount").GetInt32() != 4)
                    throw new RenderContractException("COLOR_DISPLAY_IMAGE_DESCRIPTOR");
                Scalar(result.GetProperty("elementType"), "float32");
            }
            for (int extra = 0; extra < extras; extra++)
            {
                var output = parameters.EnumerateArray().Single(item => item.GetProperty("name").GetString() == ComputeShaderAuthoring.AdditionalOutputName(extra));
                var binding = output.GetProperty("binding"); var type = output.GetProperty("type"); var sizes = type.GetProperty("sizes");
                if (binding.GetProperty("kind").GetString() != "descriptorTableSlot" || binding.GetProperty("index").GetInt32() != ComputeShaderAuthoring.AdditionalOutputBinding(extra)
                    || binding.TryGetProperty("space", out var outputSpace) && outputSpace.GetInt32() != 0
                    || type.GetProperty("kind").GetString() != "resource" || type.GetProperty("baseShape").GetString() != "structuredBuffer"
                    || type.GetProperty("access").GetString() != "readWrite" || sizes.GetArrayLength() != 1
                    || sizes[0].GetProperty("kind").GetString() != "descriptorTableSlot" || sizes[0].GetProperty("value").GetInt32() != 1)
                    throw new RenderContractException("POST_DESCRIPTOR");
                Scalar(type.GetProperty("resultType"), "uint32");
            }
            for(int i=0;i<resourceCount;i++)
            {
                var p=motion||identityExtra!=0||shadowExtra!=0||cube||imageSamplers.Length!=0?parameters.EnumerateArray().Single(p=>p.GetProperty("name").GetString()=="sampleResource"+i):parameters[5+i];var b=p.GetProperty("binding");var t=p.GetProperty("type");var r=resources![i];
                bool combined = r.ThreeSampler is not null;
                string shape = combined ? "texture2D" : r.Kind == "textureCube" ? "textureCube"
                    : r.Kind is "colorBuffer" or "storageBuffer" || RenderSurfaceSampling.IsBufferResource(r.Kind) ? "structuredBuffer" : "texture2D";
                if(!color||p.GetProperty("name").GetString()!="sampleResource"+i||b.GetProperty("kind").GetString()!="descriptorTableSlot"||b.GetProperty("index").GetInt32()!=5+i||(b.TryGetProperty("space",out var space)&&space.GetInt32()!=0)||t.GetProperty("kind").GetString()!="resource"||t.GetProperty("baseShape").GetString()!=shape||
                    combined && (!t.TryGetProperty("combined", out var flag) || !flag.GetBoolean())) throw new RenderContractException("COLOR_SAMPLE_DESCRIPTOR");
                if(t.TryGetProperty("access",out var access)&&access.GetString()!="read")throw new RenderContractException("COLOR_SAMPLE_ACCESS");
                if(!combined && r.NumericTexture.HalfFloat) Scalar(t.GetProperty("resultType"),"uint32");
                else if (depthComparisons?.Contains(r.Name) == true) Scalar(t.GetProperty("resultType"), "float32");
                else if(r.NumericTexture.IsExtended||r.Kind is "texture2D" or "textureCube"||RenderSurfaceSampling.IsSurfaceResource(r.Kind)||(r.Kind is "colorBuffer" or "storageBuffer")&&t.GetProperty("resultType").GetProperty("kind").GetString()=="vector"){var v=t.GetProperty("resultType");if(v.GetProperty("kind").GetString()!="vector"||v.GetProperty("elementCount").GetInt32()!=4)throw new RenderContractException("COLOR_SAMPLE_TYPE");Scalar(v.GetProperty("elementType"),"float32");}
                else Scalar(t.GetProperty("resultType"),r.Kind==RenderMotionSampling.Kind?"uint32":"float32");
                var slots=t.GetProperty("sizes");if(slots.GetArrayLength()!=1||slots[0].GetProperty("kind").GetString()!="descriptorTableSlot"||slots[0].GetProperty("value").GetInt32()!=1)throw new RenderContractException("COLOR_SAMPLE_DESCRIPTOR");
            }
            if(motion)
            {
                var table=parameters.EnumerateArray().Single(p=>p.GetProperty("name").GetString()=="_engineMotionValues");var binding=table.GetProperty("binding");var type=table.GetProperty("type");
                if(binding.GetProperty("kind").GetString()!="descriptorTableSlot"||binding.GetProperty("index").GetInt32()!=5+resourceCount||binding.TryGetProperty("space",out var space)&&space.GetInt32()!=0||type.GetProperty("kind").GetString()!="resource"||type.GetProperty("baseShape").GetString()!="structuredBuffer"||type.TryGetProperty("access",out var access)&&access.GetString()!="read")throw new RenderContractException("MOTION_TABLE_DESCRIPTOR");
                Scalar(type.GetProperty("resultType"),"float32");var slots=type.GetProperty("sizes");if(slots.GetArrayLength()!=1||slots[0].GetProperty("kind").GetString()!="descriptorTableSlot"||slots[0].GetProperty("value").GetInt32()!=1)throw new RenderContractException("MOTION_TABLE_DESCRIPTOR");
            }
            int identityIndex=0;
            foreach(var identity in resources??[])
            {
                if(identity.Kind!=RenderIdentitySampling.Kind)continue;
                int slot=5+resourceCount+(motion?1:0)+identityIndex++;
                var extra=parameters.EnumerateArray().Single(p=>p.GetProperty("name").GetString()=="_engineIdentityIds_"+identity.Name);var binding=extra.GetProperty("binding");var type=extra.GetProperty("type");
                if(!color||binding.GetProperty("kind").GetString()!="descriptorTableSlot"||binding.GetProperty("index").GetInt32()!=slot||binding.TryGetProperty("space",out var space)&&space.GetInt32()!=0||type.GetProperty("kind").GetString()!="resource"||type.GetProperty("baseShape").GetString()!="texture2D"||type.TryGetProperty("access",out var access)&&access.GetString()!="read")throw new RenderContractException("COLOR_IDENTITY_DESCRIPTOR");
                Scalar(type.GetProperty("resultType"),"uint32");var slots=type.GetProperty("sizes");if(slots.GetArrayLength()!=1||slots[0].GetProperty("kind").GetString()!="descriptorTableSlot"||slots[0].GetProperty("value").GetInt32()!=1)throw new RenderContractException("COLOR_IDENTITY_DESCRIPTOR");
            }
            for(int i=0;i<shadowExtra;i++){int slot=5+resourceCount+(motion?1:0)+identityExtra+i;var extra=parameters.EnumerateArray().Single(p=>p.GetProperty("name").GetString()=="sampleResource"+slot);var eb=extra.GetProperty("binding");var et=extra.GetProperty("type");if(eb.GetProperty("kind").GetString()!="descriptorTableSlot"||eb.GetProperty("index").GetInt32()!=slot||eb.TryGetProperty("space",out var es)&&es.GetInt32()!=0||et.GetProperty("kind").GetString()!="resource"||et.GetProperty("baseShape").GetString()!="texture2D")throw new RenderContractException("COLOR_SHADOW_DESCRIPTOR");Scalar(et.GetProperty("resultType"),"float32");var sizes=et.GetProperty("sizes");if(sizes.GetArrayLength()!=1||sizes[0].GetProperty("kind").GetString()!="descriptorTableSlot"||sizes[0].GetProperty("value").GetInt32()!=1)throw new RenderContractException("COLOR_SHADOW_DESCRIPTOR");}
            if(cube)
            {
                var sampler=parameters.EnumerateArray().Single(p=>p.GetProperty("name").GetString()=="_engineColorCubeSampler");var binding=sampler.GetProperty("binding");
                if(!color||binding.GetProperty("kind").GetString()!="descriptorTableSlot"||binding.GetProperty("index").GetInt32()!=5+resourceCount+(motion?1:0)+identityExtra+shadowExtra||binding.TryGetProperty("space",out var space)&&space.GetInt32()!=0||sampler.GetProperty("type").GetProperty("kind").GetString()!="samplerState")throw new RenderContractException("COLOR_CUBE_SAMPLER_DESCRIPTOR");
            }
            for (int i = 0; i < imageSamplers.Length; i++)
            {
                string name = PostImageSampling.Sampler(imageSamplers[i]);
                var sampler = parameters.EnumerateArray().Single(p => p.GetProperty("name").GetString() == name);
                var binding = sampler.GetProperty("binding");
                int slot = 5 + resourceCount + (motion ? 1 : 0) + identityExtra + shadowExtra + (cube ? 1 : 0) + i;
                if (!color || binding.GetProperty("kind").GetString() != "descriptorTableSlot" || binding.GetProperty("index").GetInt32() != slot ||
                    binding.TryGetProperty("space", out var space) && space.GetInt32() != 0 ||
                    sampler.GetProperty("type").GetProperty("kind").GetString() != "samplerState")
                    throw new RenderContractException("COLOR_POST_TEXTURE2D_DESCRIPTOR");
            }
            if(color)
            {
                var p=parameters[0];var b=p.GetProperty("binding");var t=p.GetProperty("type");
                if(p.GetProperty("name").GetString()!=(sceneImage?"displayScene":"depthValues")||b.GetProperty("kind").GetString()!="descriptorTableSlot"||b.GetProperty("index").GetInt32()!=0||(b.TryGetProperty("space",out var space)&&space.GetInt32()!=0)||t.GetProperty("kind").GetString()!="resource"||t.GetProperty("baseShape").GetString()!="texture2D")throw new RenderContractException("COLOR_DEPTH_DESCRIPTOR");
                var result = t.GetProperty("resultType");
                if (sceneImage)
                {
                    if (result.GetProperty("kind").GetString() != "vector" || result.GetProperty("elementCount").GetInt32() != 4)
                        throw new RenderContractException("COLOR_SAMPLE_TYPE");
                    result = result.GetProperty("elementType");
                }
                Scalar(result,"float32");
            }
            for(int i=0;i<(color?4:2);i++)
            {
                var p=parameters[i+(color?1:0)];var b=p.GetProperty("binding");var t=p.GetProperty("type");
                string name=i switch{0=>"inputValues",1=>"outputValues",2=>"uniformValues",_=>pairedCompute?"secondOutputValues":"auxValues"};
                if(p.GetProperty("name").GetString()!=name||b.GetProperty("kind").GetString()!="descriptorTableSlot"||b.GetProperty("index").GetInt32()!=i+1||(b.TryGetProperty("space",out var space)&&space.GetInt32()!=0)||t.GetProperty("kind").GetString()!="resource"||t.GetProperty("baseShape").GetString()!="structuredBuffer")throw new RenderContractException("POST_DESCRIPTOR");
                var element = t.GetProperty("resultType");
                if (i == 1 && vectorOutput)
                {
                    if (element.GetProperty("kind").GetString() != "vector" || element.GetProperty("elementCount").GetInt32() != 4)
                        throw new RenderContractException("POST_DESCRIPTOR");
                    element = element.GetProperty("elementType");
                }
                Scalar(element,i==1&&(resourceCount>0||storageCompute)||(pairedCompute||displayPack)&&i==3?"uint32":"float32");
                string? access=t.TryGetProperty("access",out var a)?a.GetString():null;
                if(i==1||(pairedCompute||displayPack)&&i==3?access!="readWrite":access is not null and not "read")throw new RenderContractException("POST_ACCESS");
                var slots=t.GetProperty("sizes");if(slots.GetArrayLength()!=1||slots[0].GetProperty("kind").GetString()!="descriptorTableSlot"||slots[0].GetProperty("value").GetInt32()!=1)throw new RenderContractException("POST_DESCRIPTOR");
            }
            var push=identityExtra==0&&shadowExtra==0&&!cube&&extras==0&&imageSamplers.Length==0?parameters[(color?5:2)+resourceCount+(motion?1:0)]:parameters.EnumerateArray().Single(p=>p.GetProperty("name").GetString()=="p");if(push.GetProperty("name").GetString()!="p"||push.GetProperty("binding").GetProperty("kind").GetString()!="pushConstantBuffer"||push.GetProperty("binding").GetProperty("index").GetInt32()!=0||push.GetProperty("type").GetProperty("kind").GetString()!="constantBuffer")throw new RenderContractException("POST_PUSH");
            var structure=push.GetProperty("type").GetProperty("elementType");if(structure.GetProperty("kind").GetString()!="struct"||structure.GetProperty("sizes").EnumerateArray().Single(s=>s.GetProperty("kind").GetString()=="uniform").GetProperty("value").GetInt32()!=64)throw new RenderContractException("POST_PUSH");
            var fields=structure.GetProperty("fields");string[] names=["width","height","outWidth","outHeight","mode","uiCount","pad0","pad1","threshold","intensity","exposure","contrast","saturation","pad2","pad3","pad4"];
            if(fields.GetArrayLength()!=16)throw new RenderContractException("POST_PUSH");
            for(int i=0;i<16;i++){var field=fields[i];var b=field.GetProperty("binding");if(field.GetProperty("name").GetString()!=names[i]||b.GetProperty("kind").GetString()!="uniform"||b.GetProperty("offset").GetInt32()!=i*4||b.GetProperty("size").GetInt32()!=4)throw new RenderContractException("POST_PUSH");Scalar(field.GetProperty("type"),i<8?"uint32":"float32");}
        }
        catch(Exception e)when(e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException){throw new RenderContractException("POST_REFLECTION_SCHEMA");}
    }
    private static void Scalar(JsonElement t,string type){if(t.GetProperty("kind").GetString()!="scalar"||t.GetProperty("scalarType").GetString()!=type)throw new RenderContractException("POST_TYPE");}
}

[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(PostShaderManifest))]
public sealed partial class PostPackageJson:JsonSerializerContext;
