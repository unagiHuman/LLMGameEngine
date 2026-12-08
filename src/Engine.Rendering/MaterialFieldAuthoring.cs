using System.Text;

namespace Engine.Rendering;

/// <summary>Metadata of one retained same-owner current RGBA32F field. The execution plan establishes ownership and its pre-raster writer.</summary>
public sealed record RenderMaterialFieldBinding(string ResourceId,int Width,int Height,
    TextureFilter Filter=TextureFilter.Linear,TextureAddress Address=TextureAddress.Clamp)
{
    /// <summary>Explicit row-atlas slice count; zero preserves the ordinary fixed extent contract.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int LayerRows {get;init;}
    /// <summary>Height of each contiguous row-atlas slice.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int SliceHeight {get;init;}
    public void Validate() => Validate(null);

    internal bool NeedsExtentBudget => LayerRows == 0 && SliceHeight == 0 && (Width > 512 || Height > 512);

    internal void Validate(RenderBudgetPolicy? extentBudget)
    {
        if(ResourceId is not {Length:>0 and <=128}||ResourceId.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c is not('-' or '_')))
            throw new RenderContractException("MATERIAL_FIELD_RESOURCE_ID");
        if(LayerRows!=0||SliceHeight!=0)
        {
            if(Width is <1 or >512||SliceHeight is <1 or >512||LayerRows is <2 or >4
                ||Height!=SliceHeight*LayerRows||Height>1024)throw new RenderContractException("MATERIAL_FIELD_LAYERED_ROWS",
                $"field={ResourceId}; Width={Width}, SliceHeight={SliceHeight}, LayerRows={LayerRows}, Height={Height}. Allowed: Width and SliceHeight 1..512, LayerRows 2..4, Height = SliceHeight x LayerRows and at most 1024.");
        }
        else if (Width < 1 || Height < 1 || NeedsExtentBudget && extentBudget is null)
            throw new RenderContractException("MATERIAL_FIELD_EXTENT",
                $"field={ResourceId}; Width={Width}, Height={Height}. Standard axes are 1..512. Hint: call targets.UseDeviceBudget(policy) before declaring the fixed DataTexture or GlslTarget (skeleton: ISkeletonRenderBudget). Count width × height × 16 bytes for RGBA32F or × 8 for RGBA16F, plus mip levels and staging. Use LayerRows for an explicit row atlas.");
        else if (NeedsExtentBudget)
        {
            // Format and full mip cost belong to the owning plan. This is the minimum possible storage.
            long bytes = RenderSceneBudget.BufferBytes(Width, Height, 8, extentBudget!);
            if (bytes > extentBudget!.NativeBytes) throw new RenderContractException("MATERIAL_FIELD_EXTENT_BUDGET");
        }
        if(!Enum.IsDefined(Filter)||!Enum.IsDefined(Address))throw new RenderContractException("MATERIAL_FIELD_SAMPLER");
    }
}

public static partial class MaterialShaderAuthoring
{
    public const string FieldSurfaceBindingAbi="engine-material-field-surface-v7";
    public const string FieldCapability="material-field-v1";
    public static ShaderResourceBinding[] FieldResources(ShaderProgram program)
        =>program.Resources.Where(resource=>resource.Kind=="storageBuffer").OrderBy(resource=>resource.Name,StringComparer.Ordinal).ToArray();
    /// <summary>Field slots for a material, ordered by sampler name across both stages.</summary>
    public static ShaderResourceBinding[] FieldResources(ShaderProgram fragment,ShaderProgram vertex)
    {
        var fields = FieldResources(fragment);
        if (!vertex.UsesGlslVertexFields) return fields;
        var combined = new SortedDictionary<string,ShaderResourceBinding>(StringComparer.Ordinal);
        foreach (var field in fields.Concat(FieldResources(vertex)))
        {
            if (combined.TryGetValue(field.Name, out var previous) && previous != field)
                throw new RenderContractException("SHADER_NUMERIC_TEXTURE_BINDING", $"Sampler '{field.Name}' must use the same format and mip filter in both stages.");
            combined[field.Name] = field;
        }
        return combined.Values.ToArray();
    }

    public static int UniformByteCount(ShaderProgram program)
        =>UsesDeviceAbi(program)?checked(Math.Max(1,FieldMetadataSlot(program)+FieldResources(program).Length)*16):FieldResources(program).Length>0?MaterialProgramBinding.FieldUniformBytes:MaterialProgramBinding.UniformBytes;
    public static int UniformByteCount(ShaderProgram fragment,ShaderProgram vertex)
        =>UsesDeviceAbi(fragment)?checked(Math.Max(1,FieldMetadataSlot(fragment,vertex)+FieldResources(fragment,vertex).Length)*16):FieldResources(fragment,vertex).Length>0?MaterialProgramBinding.FieldUniformBytes:MaterialProgramBinding.UniformBytes;

    private static string FieldHelpers(ShaderProgram program,ShaderProgram? vertex=null)
    {
        var text=new StringBuilder();
        bool vertexReads=vertex?.UsesGlslVertexFields==true;
        var fields=vertex is null?FieldResources(program):FieldResources(program,vertex);
        var fieldNodes=vertexReads?program.NodeData.ToArray().Concat(vertex!.NodeData.ToArray()).ToArray():program.NodeData.ToArray();
        string invalid=vertexReads?"asfloat(uint4(0x7fc00000u))":"float4(0)";
        for(int index=0;index<fields.Length;index++)
        {
            string resource="_engineMaterialField"+index,metadata="_engineMaterialParameters.values["+((vertex is null?FieldMetadataSlot(program):FieldMetadataSlot(program,vertex))+index)+"]",name=fields[index].Name;
            if (fields[index].ThreeSampler is not null)
            {
                ThreeHardwareSampling.Append(text, fields[index], resource, $"{FieldBinding(program, index)},2", fragment: true);
                continue;
            }
            if (fields[index].NumericTexture.IsExtended)
            {
                text.AppendLine($"[[vk::binding({FieldBinding(program,index)},2)]] StructuredBuffer<{NumericTextureShaderSource.ElementType(fields[index].NumericTexture)}> {resource};");
                text.Append(NumericTextureShaderSource.Sampler(fields[index], resource, metadata + ".xy", metadata + ".z!=0",
                    metadata + ".w>0", "_engineSurfaceFinite", "_engineSurfaceInvalid=true;", "engineAddressTexel"));
                continue;
            }
            text.AppendLine($"[[vk::binding({FieldBinding(program,index)},2)]] StructuredBuffer<float4> {resource};");
            if(fieldNodes.Any(n=>n.Operation==ShaderOperation.BufferExtent&&n.Name==name))
                text.AppendLine($"float2 _engineBufferExtent_{name}(){{return {metadata}.xy;}}");
            if(fieldNodes.Any(n=>n.Operation==ShaderOperation.SampleBufferTexel&&n.Name==name))
                text.AppendLine($"float4 _engineLoadBufferTexel_{name}(float2 texel){{int2 size=int2({metadata}.xy);if(!_engineSurfaceFinite(texel)||any(texel<0)||any(texel!=floor(texel))||any(texel>=float2(size))){{_engineSurfaceInvalid=true;return {invalid};}}int2 p=int2(texel);float4 value={resource}[p.y*size.x+p.x];if(!_engineSurfaceFinite(value))_engineSurfaceInvalid=true;return value;}}");
            text.AppendLine($"float4 _engineMaterialFieldLevel{index}(float2 uv){{float4 metadata={metadata};int2 size=int2(metadata.xy);bool repeat=metadata.w>0;uv=repeat?frac(uv):saturate(uv);float2 pixel=uv*float2(size);if(metadata.z==0){{int2 point=engineAddressTexel(int2(floor(pixel)),size,repeat);return {resource}[point.y*size.x+point.x];}}pixel-=.5;int2 origin=int2(floor(pixel));float2 weight=frac(pixel);int2 a=engineAddressTexel(origin,size,repeat),b=engineAddressTexel(origin+int2(1,0),size,repeat),c=engineAddressTexel(origin+int2(0,1),size,repeat),d=engineAddressTexel(origin+int2(1,1),size,repeat);return lerp(lerp({resource}[a.y*size.x+a.x],{resource}[b.y*size.x+b.x],weight.x),lerp({resource}[c.y*size.x+c.x],{resource}[d.y*size.x+d.x],weight.x),weight.y);}}");
            text.AppendLine($"float4 _engineSample_{name}(float2 uv,float lod){{if(!_engineSurfaceFinite(uv)||!_engineSurfaceFinite(lod)||lod!=0){{_engineSurfaceInvalid=true;return {invalid};}}float4 value=_engineMaterialFieldLevel{index}(uv);if(!_engineSurfaceFinite(value)){{_engineSurfaceInvalid=true;return {invalid};}}return value;}}");
        }
        return text.ToString();
    }
}
