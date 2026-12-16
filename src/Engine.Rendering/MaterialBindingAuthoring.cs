using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    public const string BoundSurfaceBindingAbi="engine-opaque-surface-bindings-v3";
    private static readonly HashSet<string> FixedMaterialInputs=new(StringComparer.Ordinal){"sampled","factor","uv","metallic","roughness","worldNormal","worldPosition","worldTangent","worldBitangent","worldViewDirection"};
    public static ShaderParameter[] UserUniforms(ShaderProgram program)=>program.Parameters.Where(p=>p.Kind=="uniform"&&!FixedMaterialInputs.Contains(p.Name)).OrderBy(p=>p.Name,StringComparer.Ordinal).ToArray();
    public static ShaderParameter[] UserUniforms(ShaderProgram fragment,ShaderProgram vertex)
    {
        var values=UserUniforms(fragment).ToDictionary(p=>p.Name,StringComparer.Ordinal);
        foreach(var p in UserUniforms(vertex))
        {
            if(values.TryGetValue(p.Name,out var existing)&& (existing.Type!=p.Type||existing.Semantic!=p.Semantic))throw new RenderContractException("MATERIAL_VERTEX_PARAMETER",$"Uniform {p.Name} has different vertex and fragment types or semantics.");
            values[p.Name]=p;
        }
        if (fragment.UsesUniformIndex || vertex.UsesUniformIndex)
            return UniformIndexSource.MaterialLayout(fragment, vertex, values);
        return values.Values.OrderBy(p=>p.Name,StringComparer.Ordinal).ToArray();
    }
    public static bool IsBound(ShaderProgram program)=>program.SurfaceOutputs is not null&&(MaterialSceneSampling.HasUserResources(program)||UserUniforms(program).Length>0);
    public static bool IsBound(ShaderProgram fragment,ShaderProgram vertex)=>fragment.SurfaceOutputs is not null&&(MaterialSceneSampling.HasUserResources(fragment)||vertex.UsesGlslVertexFields||UserUniforms(fragment,vertex).Length>0);
    public static void ValidateBinding(ShaderProgram program,MaterialProgramBinding binding)
        =>ValidateBindingCore(program,Vertex(),binding,checkLink:false);
    public static void ValidateBinding(ShaderProgram program,ShaderProgram vertex,MaterialProgramBinding binding)
        =>ValidateBindingCore(program,vertex,binding,checkLink:true);
    // The value checks of ValidateBindingCore, in the same order. Only for a binding that shares
    // AuthorUniformLayout with a binding that passed ValidateBindingForMaterial for the same program:
    // that layout fixes the uniform names and sizes and every non-uniform input (see
    // MaterialProgramBinding.WithAuthorUniforms), so only the values can differ.
    internal static void ValidateBindingValues(ShaderProgram program, ShaderProgram vertex, MaterialProgramBinding binding)
    {
        var fields=UserUniforms(program,vertex);var values=binding.Uniforms;
        if(values.Count!=fields.Length||fields.Any(p=>!values.ContainsKey(p.Name)))throw new RenderContractException("MATERIAL_UNIFORM_BINDING");
        foreach(var field in fields){var v=values[field.Name];if(v.Length!=ShaderTypes.Components(field.Type)||v.Any(x=>!float.IsFinite(x))||field.Type==ShaderValueType.Bool&&v[0] is not(0 or 1))throw new RenderContractException("MATERIAL_UNIFORM_TYPE");}
        ValidateAuthorUniformValues(program, values, binding.Textures);
    }
    internal static void ValidateBindingForMaterial(ShaderProgram program, ShaderProgram vertex, MaterialProgramBinding binding,
        string? materialId = null, bool projectedMip = false)
        => ValidateBindingCore(program, vertex, binding, checkLink: true, materialId, projectedMip);
    private static void ValidateBindingCore(ShaderProgram program, ShaderProgram vertex, MaterialProgramBinding binding, bool checkLink,
        string? materialId = null, bool projectedMip = false)
    {
        ArgumentNullException.ThrowIfNull(binding);if(UsesDeviceAbi(program)!=(binding.DeviceBudget is not null))throw new RenderContractException("MATERIAL_DEVICE_ABI_MISMATCH");ValidateMaterial(program,vertex,checkLink);var fields=UserUniforms(program,vertex);var values=binding.Uniforms;var textures=binding.Textures;
        if(values.Count!=fields.Length||fields.Any(p=>!values.ContainsKey(p.Name)))throw new RenderContractException("MATERIAL_UNIFORM_BINDING");
        foreach(var field in fields){var v=values[field.Name];if(v.Length!=ShaderTypes.Components(field.Type)||v.Any(x=>!float.IsFinite(x))||field.Type==ShaderValueType.Bool&&v[0] is not(0 or 1))throw new RenderContractException("MATERIAL_UNIFORM_TYPE");}
        ValidateAuthorUniformValues(program, values, textures);
        var resources=TextureResources(program);
        if(MaterialLighting.RequiresLights(program)!=(binding.Lighting is not null))throw new RenderContractException("MATERIAL_LIGHTING_BINDING");
        var shadowResources=ShadowResources(program);var shadows=binding.Shadows;
        if (shadowResources.FirstOrDefault(resource => !shadows.ContainsKey(resource.Name)) is { } missingShadow)
            throw ShadowBindingFailure(program, missingShadow.Name,
                $"Material program '{binding.ProgramId}' has no shadow binding for '{missingShadow.Name}'.",
                "Supply a RenderDirectionalShadow with the same name in MaterialProgramBinding.Shadows.");
        if (shadowResources.Length != shadows.Count)
        {
            var extra = shadows.Keys.Except(shadowResources.Select(resource => resource.Name), StringComparer.Ordinal);
            throw new RenderContractException("MATERIAL_SHADOW_BINDING", $"Material program '{binding.ProgramId}' has unused shadow bindings: {string.Join(", ", extra)}.")
            { Hint = "Remove the unused entries from MaterialProgramBinding.Shadows or read them in the shader." };
        }
        ValidateShadowKind(program,shadows,"MATERIAL_SHADOW_KIND");
        if(binding.Lighting is {} lighting)
        {
            var lights=lighting.Lights;
            foreach(var shadow in shadows.Values)
            {var light=lights.SingleOrDefault(l=>l.Id==shadow.LightId);if(light is null||light.Type!=RenderLightType.Directional||!light.CastShadow||light.DirectionToLight!=shadow.DirectionToLight)throw new RenderContractException("MATERIAL_SHADOW_LIGHT");}
            foreach(var light in lights.Where(l=>l.CastShadow))if(!shadows.Values.Any(s=>s.LightId==light.Id))throw new RenderContractException("MATERIAL_SHADOW_REQUIRED");
        }
        var cubes=binding.Cubes;
        if(textures.Count+cubes.Count!=resources.Length||resources.Any(r=>r.Kind=="textureCube"?!cubes.ContainsKey(r.Name):!textures.ContainsKey(r.Name)))
            throw new RenderContractException("MATERIAL_TEXTURE_BINDING", TextureBindingDetail(program, binding, resources, textures, cubes, materialId));
        var projectedImages = projectedMip ? ImageSamplers(program, vertex, projectedMip: true).Select(s => s.Name).ToHashSet(StringComparer.Ordinal) : null;
        foreach (var resource in resources.Where(resource => resource.Kind == "texture2D"))
        {
            var texture = textures[resource.Name];
            if (texture.ColorSpace != (resource.Semantic == ShaderSemantic.LinearColor ? TextureColorSpace.Srgb : TextureColorSpace.Data))
                throw new RenderContractException("MATERIAL_TEXTURE_COLOR_SPACE",
                    $"Material program '{binding.ProgramId}' sampler '{resource.Name}' declares {resource.Semantic} and received {texture.ColorSpace}. Use an sRGB image with LinearColor or a Data image with None.");
            if (!texture.Sampler.HasLegacyFiltering || texture.Sampler.Anisotropy > 1 &&
                !SamplesImageImplicitly(program, resource.Name) && projectedImages?.Contains(resource.Name) != true)
                throw new RenderContractException("MATERIAL_BOUND_TEXTURE_SAMPLER_UNSUPPORTED",
                    $"Named image '{resource.Name}' requires a legacy filter and wrap. Anisotropy requires an implicit image sample.");
        }
        var fieldResources=FieldResources(program,vertex);var fieldBindings=binding.Fields;
        if(fieldResources.Length!=fieldBindings.Count||fieldResources.Any(resource=>!fieldBindings.ContainsKey(resource.Name)))
            throw new RenderContractException("MATERIAL_FIELD_BINDING", $"Declared field names=[{string.Join(", ",fieldResources.Select(r=>r.Name))}]; bound names=[{string.Join(", ",fieldBindings.Keys.Order(StringComparer.Ordinal))}]. Candidate: compare the material's field declarations with MaterialProgramBinding.Fields and bind each declared field by its exact name; see docs/api-authoring.md.");
        foreach(var field in fieldBindings.Values)field.Validate(binding.FieldExtentBudget);
    }

    internal static void ValidateAuthorUniformValues(ShaderProgram program, IReadOnlyDictionary<string, float[]> values,
        IReadOnlyDictionary<string, Texture2DAsset> textures)
    {
        ValidateOutputFogValues(program, values);
        ValidateClassicLightingValues(program, values, textures);
    }

    internal static RenderContractException ShadowBindingFailure(ShaderProgram program, string sampler, string detail, string hint)
    {
        var node = FindSite(program.NodeData, sampler);
        if (node is null)
            foreach (var function in program.GraphFunctionData)
                if ((node = FindSite(function.NodeData, sampler)) is not null) break;
        return node?.Source is { } source
            ? new RenderContractException("MATERIAL_SHADOW_BINDING", detail, source, node.Id) { Hint = hint }
            : new RenderContractException("MATERIAL_SHADOW_BINDING", detail) { Hint = hint };

        static ShaderNode? FindSite(ReadOnlySpan<ShaderNode> nodes, string name)
        {
            foreach (var node in nodes)
                if (node.Name == name && node.Operation is ShaderOperation.ShadowVisibility or ShaderOperation.DirectLightingShadowed)
                    return node;
            return null;
        }
    }
    private static string TextureBindingDetail(ShaderProgram program, MaterialProgramBinding binding, ShaderResourceBinding[] resources,
        IReadOnlyDictionary<string, Texture2DAsset> textures, IReadOnlyDictionary<string, TextureCubeAsset> cubes, string? materialId)
    {
        var declared = resources.ToDictionary(r => r.Name, r => r.Kind == "textureCube" ? "cube" : "2D", StringComparer.Ordinal);
        var supplied = textures.Keys.ToDictionary(name => name, _ => "2D", StringComparer.Ordinal);
        foreach (var name in cubes.Keys) supplied.Add(name, "cube");
        static string List(IEnumerable<string> items) => "[" + string.Join(", ", items.Order(StringComparer.Ordinal)) + "]";
        static IEnumerable<string> Describe(Dictionary<string, string> samplers) => samplers.Select(p => $"'{p.Key}' ({p.Value})");
        var mismatches = declared.Where(p => supplied.TryGetValue(p.Key, out string? kind) && kind != p.Value)
            .Select(p => $"'{p.Key}' (declared {p.Value}, supplied {supplied[p.Key]})");
        string material = materialId is null ? $"Material program '{binding.ProgramId}'" : $"Material '{materialId}', program '{binding.ProgramId}'";
        return $"{material}, shader '{program.EntryPoint}'. Declared samplers: {List(Describe(declared))}. " +
            $"Supplied samplers: {List(Describe(supplied))}. Missing names: {List(declared.Keys.Except(supplied.Keys, StringComparer.Ordinal))}. " +
            $"Extra names: {List(supplied.Keys.Except(declared.Keys, StringComparer.Ordinal))}. Kind mismatches: {List(mismatches)}. " +
            MaterialProgramBinding.NamedDataTextureHint + " For a samplerCube, bind a cube resource and put the same name in cubes.";
    }
    public static byte[] UniformData(ShaderProgram program,MaterialProgramBinding binding)
        =>UniformData(program,Vertex(),binding);
    public static byte[] UniformData(ShaderProgram program,ShaderProgram vertex,MaterialProgramBinding binding)
        => UniformData(program, vertex, binding, projectedMip: false);
    internal static byte[] UniformData(ShaderProgram program,ShaderProgram vertex,MaterialProgramBinding binding,bool projectedMip)
    {
        ValidateBindingForMaterial(program,vertex,binding,projectedMip:projectedMip);var result=new byte[UniformByteCount(program,vertex)];var fields=UserUniforms(program,vertex);var values=binding.Uniforms;var textures=binding.Textures;
        void Put(int slot,int component,float value)=>BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(slot*16+component*4,4),BitConverter.SingleToInt32Bits(value));
        for(int i=0;i<fields.Length;i++){var v=values[fields[i].Name];for(int c=0;c<v.Length;c++)Put(i,c,v[c]);}
        var resources=TextureResources(program);for(int i=0;i<resources.Length;i++){if(resources[i].Kind=="textureCube"){Put(TextureMetadataSlot(program,vertex)+i,0,binding.Cubes[resources[i].Name].MipCount);continue;}var t=textures[resources[i].Name];Put(TextureMetadataSlot(program,vertex)+i,0,t.MipCount);Put(TextureMetadataSlot(program,vertex)+i,1,t.Sampler.MinFilter==TextureFilter.Linear?1:0);Put(TextureMetadataSlot(program,vertex)+i,2,t.Sampler.WrapU==TextureWrap.Repeat?1:0);if(program.UsesImplicitImageSampling)Put(TextureMetadataSlot(program,vertex)+i,3,t.Sampler.Anisotropy);}
        var fieldResources=FieldResources(program,vertex);var fieldBindings=binding.Fields;
        for(int index=0;index<fieldResources.Length;index++){var field=fieldBindings[fieldResources[index].Name];Put(FieldMetadataSlot(program,vertex)+index,0,field.Width);Put(FieldMetadataSlot(program,vertex)+index,1,field.Height);Put(FieldMetadataSlot(program,vertex)+index,2,field.Filter==TextureFilter.Linear?1:0);Put(FieldMetadataSlot(program,vertex)+index,3,field.Address==TextureAddress.Repeat?1:0);}
        return result;
    }
    private static string BoundArgument(ShaderProgram program,ShaderParameter parameter,ShaderProgram? vertex=null)
    {
        int index=Array.FindIndex(vertex is null?UserUniforms(program):UserUniforms(program,vertex),p=>p.Name==parameter.Name);if(index<0)throw new RenderContractException("MATERIAL_SHADER_PARAMETER",$"Material uniform '{parameter.Name}' has no bound slot.");string value="_engineMaterialParameters.values["+index+"]";
        return parameter.Type switch{ShaderValueType.Float=>value+".x",ShaderValueType.Float2=>value+".xy",ShaderValueType.Float3=>value+".xyz",ShaderValueType.Float4=>value,ShaderValueType.Bool=>"("+value+".x!=0)",_=>throw new RenderContractException("MATERIAL_UNIFORM_TYPE")};
    }
    private static string BoundHelpers(ShaderProgram program,ShaderProgram? vertex=null)
    {
        var s=new StringBuilder("struct _engineMaterialParameterBlock {float4 values["+((vertex is null?UniformByteCount(program):UniformByteCount(program,vertex))/16)+"];};\n[[vk::binding(0,2)]] ConstantBuffer<_engineMaterialParameterBlock> _engineMaterialParameters;\n");
        var resources=TextureResources(program);
        var samplers = ImageSamplers(program, vertex ?? Vertex()).ToDictionary(row => row.Name, row => row.Binding, StringComparer.Ordinal);
        if(resources.Any(r=>r.Kind=="textureCube"))s.AppendLine("[[vk::binding(5,2)]] SamplerState _engineMaterialCubeSampler;");
        for(int i=0;i<resources.Length;i++)
        {
            string texture="_engineMaterialTexture"+i,meta="_engineMaterialParameters.values["+((vertex is null?TextureMetadataSlot(program):TextureMetadataSlot(program,vertex))+i)+"]",name=resources[i].Name;
            if(resources[i].Kind=="textureCube")
            {
                s.AppendLine($"[[vk::binding({TextureBinding(program,i)},2)]] TextureCube<float4> {texture};");
                s.AppendLine($"float4 _engineSample_{name}(float3 direction,float lod){{float lengthSquared=dot(direction,direction);if(!_engineSurfaceFinite(direction)||!_engineSurfaceFinite(lengthSquared)||lengthSquared<1e-12||!_engineSurfaceFinite(lod)||lod<0||lod>{meta}.x-1){{_engineSurfaceInvalid=true;return float4(0);}}float4 value={texture}.SampleLevel(_engineMaterialCubeSampler,direction,lod);if(!_engineSurfaceFinite(value))_engineSurfaceInvalid=true;return value;}}");
                if (program.NodeData.ToArray().Any(node => node.Operation == ShaderOperation.SampleCube && node.Name == name && node.Arguments.Length == 1))
                    s.AppendLine($"float4 _engineSampleCubeImplicit_{name}(float3 direction){{float len=dot(direction,direction);bool valid=_engineSurfaceFinite(direction)&&_engineSurfaceFinite(len)&&len>=1e-12;float4 value={texture}.Sample(_engineMaterialCubeSampler,valid?direction:float3(0,0,1));if(!valid||!_engineSurfaceFinite(value))_engineSurfaceInvalid=true;return valid?value:float4(0);}}");
                if (program.NodeData.ToArray().Any(node => node.Operation == ShaderOperation.SampleCube && node.Name == name && node.Arguments.Length == 3))
                    s.AppendLine($"float4 _engineSampleCubeImplicit_{name}(float3 direction,float3 dx,float3 dy){{float len=dot(direction,direction);if(!_engineSurfaceFinite(direction)||!_engineSurfaceFinite(len)||len<1e-12||!_engineSurfaceFinite(dx)||!_engineSurfaceFinite(dy)){{_engineSurfaceInvalid=true;return float4(0);}}float4 value={texture}.SampleGrad(_engineMaterialCubeSampler,direction,dx,dy);if(!_engineSurfaceFinite(value))_engineSurfaceInvalid=true;return value;}}");
                continue;
            }
            if (ThreeDepthCompareSampling.Uses(program, name))
            {
                s.AppendLine($"[[vk::binding({TextureBinding(program,i)},2)]] Texture2D<float> {texture};");
                s.Append(ThreeDepthCompareSampling.Source(name, texture, "_engineMaterialImageSampler_" + name, $"{samplers[name]},2"));
                continue;
            }
            s.AppendLine($"[[vk::binding({TextureBinding(program,i)},2)]] Texture2D<float4> {texture};");
            if (program.UsesThreeGpuMath)
            {
                string sampler = "_engineMaterialImageSampler_" + name;
                s.AppendLine($"[[vk::binding({samplers[name]},2)]] SamplerState {sampler};");
                s.AppendLine($"float4 _engineSample_{name}(float2 uv,float lod){{return {texture}.SampleLevel({sampler},uv,lod);}}");
                s.AppendLine($"float4 _engineSampleImage_{name}(float2 uv){{return {texture}.Sample({sampler},uv);}}");
                s.AppendLine($"float4 _engineSampleImage_{name}(float2 uv,float2 dx,float2 dy){{return {texture}.SampleGrad({sampler},uv,dx,dy);}}");
                if (program.UsesBufferExtent && program.NodeData.ToArray().Any(n => n.Operation == ShaderOperation.BufferExtent && n.Name == name))
                    s.AppendLine($"float2 _engineBufferExtent_{name}(){{uint w,h;{texture}.GetDimensions(w,h);return float2(w,h);}}");
                if (program.UsesBufferExtent && program.NodeData.ToArray().Any(n => n.Operation == ShaderOperation.SampleBufferTexel && n.Name == name))
                    s.AppendLine($"float4 _engineLoadBufferTexel_{name}(float2 p){{return {texture}.Load(int3(int2(p),0));}}");
                continue;
            }
            s.AppendLine($"float4 _engineMaterialLevel{i}(float2 uv,int level,bool linear,bool repeat){{uint w,h,count;{texture}.GetDimensions(level,w,h,count);int2 size=int2(w,h);uv=repeat?frac(uv):saturate(uv);if(!linear)return {texture}.Load(int3(engineAddressTexel(int2(floor(uv*float2(size))),size,repeat),level));float2 p=uv*float2(size)-.5;int2 low=int2(floor(p));float2 f=frac(p);float4 a={texture}.Load(int3(engineAddressTexel(low,size,repeat),level)),b={texture}.Load(int3(engineAddressTexel(low+int2(1,0),size,repeat),level)),c={texture}.Load(int3(engineAddressTexel(low+int2(0,1),size,repeat),level)),d={texture}.Load(int3(engineAddressTexel(low+int2(1,1),size,repeat),level));return lerp(lerp(a,b,f.x),lerp(c,d,f.x),f.y);}}");
            s.AppendLine($"float4 _engineSample_{name}(float2 uv,float lod){{float4 metadata={meta};if(!_engineSurfaceFinite(uv)||!_engineSurfaceFinite(lod)||lod<0||lod>metadata.x-1){{_engineSurfaceInvalid=true;return float4(0);}}bool linear=metadata.y>0,repeat=metadata.z>0;int low=int(floor(lod));float4 v=linear?lerp(_engineMaterialLevel{i}(uv,low,true,repeat),_engineMaterialLevel{i}(uv,min(low+1,int(metadata.x-1)),true,repeat),frac(lod)):_engineMaterialLevel{i}(uv,int(floor(lod+.5)),false,repeat);if(!_engineSurfaceFinite(v))_engineSurfaceInvalid=true;return v;}}");
            if (samplers.TryGetValue(name, out int slot))
            {
                var reads = program.NodeData.ToArray().Where(node => node.Operation == ShaderOperation.SampleImageImplicit && node.Name == name);
                s.AppendLine(ImageHelper(name, texture, meta, slot, reads.Any(node => node.Arguments.Length == 1),
                    reads.Any(node => node.Arguments.Length == 3)));
            }
        }
        if(MaterialLighting.RequiresLights(program))s.AppendLine(UsesDeviceAbi(program)?LightingHelpers.Replace("struct _engineMaterialLightBlock{float4 values[65];};", "").Replace("ConstantBuffer<_engineMaterialLightBlock>","StructuredBuffer<float4>").Replace("_engineMaterialLights.values[","_engineMaterialLights["):LightingHelpers);
        if(RenderShadowSampling.RequiresShadow(program))s.AppendLine(ShadowHelpers(program));
        s.Append(FieldHelpers(program,vertex));
        return s.ToString();
    }
    /// <summary>Strict reflection for the fixed frame/base layout plus the bounded set2 extension.</summary>
    public static void ValidateReflection(string json,ShaderProgram program)
        =>ValidateReflection(json,program,Vertex());
    public static void ValidateReflection(string json,ShaderProgram program,ShaderProgram vertex)
        => ValidateReflection(json, program, vertex, projectedMip: false);

    internal static void ValidateReflection(string json,ShaderProgram program,ShaderProgram vertex,bool projectedMip,bool threeColorVertex=false)
    {
        if (IsAlphaToCoverage(program) || UsesThreeCoverageCutoff(program)) json = ValidateAlphaToCoverageReflection(json);
        if (IsGlslLit(program)) json = ValidateGlslLitEnvironmentReflection(json);
        if(RequiresOpaqueDepth(program)||MaterialSceneSampling.ReadsDepth(program))json=ValidateOpaqueDepthReflection(json);
        if(MaterialSceneSampling.ReadsColor(program)||MaterialSceneSampling.UsesFrame(program))json=ValidateSceneReadReflection(json,program);
        if(IsTemporal(program))json=ValidatePreviousFrameReflection(json);
        if (MaterialAttributeInputs.Required(vertex, program)) json = MaterialAttributeInputs.ValidateReflection(json);
        bool threeRaster = UsesThreeRasterFrame(program, vertex);
        if(!IsBound(program,vertex)){ForwardLayout.ValidateReflection(json,threeColorVertex,threeRaster);return;}
        try
        {
            using var doc=JsonDocument.Parse(json);var parameters=doc.RootElement.GetProperty("parameters");var resources=TextureResources(program);var fieldResources=FieldResources(program,vertex);int uniformBytes=UniformByteCount(program,vertex);
            var imageSamplers = ImageSamplers(program, vertex, projectedMip);
            if(parameters.GetArrayLength()!=6+resources.Length+fieldResources.Length+imageSamplers.Length+(MaterialLighting.RequiresLights(program)?1:0)+(resources.Any(r=>r.Kind=="textureCube")?1:0)+(RenderShadowSampling.RequiresShadow(program)?1+RenderShadowSampling.MapDescriptorCount(program):0))throw new RenderContractException("MATERIAL_BINDING_REFLECTION");
            using var filtered=new MemoryStream();using(var w=new Utf8JsonWriter(filtered)){w.WriteStartObject();w.WriteStartArray("parameters");foreach(var p in parameters.EnumerateArray().Where(p=>!p.GetProperty("name").GetString()!.StartsWith("_engineMaterial",StringComparison.Ordinal)))p.WriteTo(w);w.WriteEndArray();w.WriteEndObject();}ForwardLayout.ValidateReflection(Encoding.UTF8.GetString(filtered.ToArray()),threeColorVertex,threeRaster);
            JsonElement P(string name)=>parameters.EnumerateArray().Single(p=>p.GetProperty("name").GetString()==name);
            void Binding(JsonElement p,int index){var b=p.GetProperty("binding");if(b.GetProperty("kind").GetString()!="descriptorTableSlot"||b.GetProperty("space").GetInt32()!=2||b.GetProperty("index").GetInt32()!=index)throw new RenderContractException("MATERIAL_BINDING_REFLECTION");}
            foreach (var sampler in imageSamplers)
            {
                var parameter = P("_engineMaterialImageSampler_" + sampler.Name);
                Binding(parameter, sampler.Binding);
                if (parameter.GetProperty("type").GetProperty("kind").GetString() != "samplerState")
                    throw new RenderContractException("MATERIAL_BINDING_REFLECTION");
            }
            var uniform=P("_engineMaterialParameters");Binding(uniform,0);var t=uniform.GetProperty("type");if(t.GetProperty("kind").GetString()!="constantBuffer")throw new RenderContractException("MATERIAL_BINDING_REFLECTION");var element=t.GetProperty("elementType");if(element.GetProperty("kind").GetString()!="struct"||element.GetProperty("sizes").EnumerateArray().Single(v=>v.GetProperty("kind").GetString()=="uniform").GetProperty("value").GetInt32()!=uniformBytes)throw new RenderContractException("MATERIAL_BINDING_REFLECTION");var fields=element.GetProperty("fields");if(fields.GetArrayLength()!=1||fields[0].GetProperty("name").GetString()!="values")throw new RenderContractException("MATERIAL_BINDING_REFLECTION");
            var field=fields[0];var fb=field.GetProperty("binding");var a=field.GetProperty("type");if(fb.GetProperty("kind").GetString()!="uniform"||fb.GetProperty("offset").GetInt32()!=0||fb.GetProperty("size").GetInt32()!=uniformBytes||fb.GetProperty("elementStride").GetInt32()!=16||a.GetProperty("kind").GetString()!="array"||a.GetProperty("elementCount").GetInt32()!=uniformBytes/16||a.GetProperty("uniformStride").GetInt32()!=16)throw new RenderContractException("MATERIAL_BINDING_REFLECTION");
            void Float4(JsonElement v){if(v.GetProperty("kind").GetString()!="vector"||v.GetProperty("elementCount").GetInt32()!=4||v.GetProperty("elementType").GetProperty("kind").GetString()!="scalar"||v.GetProperty("elementType").GetProperty("scalarType").GetString()!="float32")throw new RenderContractException("MATERIAL_BINDING_REFLECTION");}Float4(a.GetProperty("elementType"));
            if(MaterialLighting.RequiresLights(program)&&!UsesDeviceAbi(program))
            {
                var light=P("_engineMaterialLights");Binding(light,6);var block=light.GetProperty("type");if(block.GetProperty("kind").GetString()!="constantBuffer")throw new RenderContractException("MATERIAL_LIGHTING_REFLECTION");var e=block.GetProperty("elementType");if(e.GetProperty("sizes").EnumerateArray().Single(v=>v.GetProperty("kind").GetString()=="uniform").GetProperty("value").GetInt32()!=1040)throw new RenderContractException("MATERIAL_LIGHTING_REFLECTION");var f=e.GetProperty("fields");if(f.GetArrayLength()!=1||f[0].GetProperty("name").GetString()!="values")throw new RenderContractException("MATERIAL_LIGHTING_REFLECTION");var b=f[0].GetProperty("binding");var ar=f[0].GetProperty("type");if(b.GetProperty("offset").GetInt32()!=0||b.GetProperty("size").GetInt32()!=1040||b.GetProperty("elementStride").GetInt32()!=16||ar.GetProperty("kind").GetString()!="array"||ar.GetProperty("elementCount").GetInt32()!=65||ar.GetProperty("uniformStride").GetInt32()!=16)throw new RenderContractException("MATERIAL_LIGHTING_REFLECTION");Float4(ar.GetProperty("elementType"));
            }
            if(MaterialLighting.RequiresLights(program)&&UsesDeviceAbi(program)){var light=P("_engineMaterialLights");Binding(light,6);var type=light.GetProperty("type");if(type.GetProperty("kind").GetString()!="resource"||type.GetProperty("baseShape").GetString()!="structuredBuffer"||type.TryGetProperty("access",out var access)&&access.GetString()!="read")throw new RenderContractException("MATERIAL_LIGHTING_REFLECTION");Float4(type.GetProperty("resultType"));}
            if(RenderShadowSampling.RequiresShadow(program)&&!RenderShadowSampling.RequiresCascades(program))
            {
                var shadow=P("_engineMaterialShadowParameters");Binding(shadow,7);var block=shadow.GetProperty("type");if(block.GetProperty("kind").GetString()!="constantBuffer")throw new RenderContractException("MATERIAL_SHADOW_REFLECTION");var e=block.GetProperty("elementType");if(e.GetProperty("kind").GetString()!="struct"||e.GetProperty("sizes").EnumerateArray().Single(v=>v.GetProperty("kind").GetString()=="uniform").GetProperty("value").GetInt32()!=80)throw new RenderContractException("MATERIAL_SHADOW_REFLECTION");var f=e.GetProperty("fields");if(f.GetArrayLength()!=1||f[0].GetProperty("name").GetString()!="values")throw new RenderContractException("MATERIAL_SHADOW_REFLECTION");var b=f[0].GetProperty("binding");var ar=f[0].GetProperty("type");if(b.GetProperty("kind").GetString()!="uniform"||b.GetProperty("offset").GetInt32()!=0||b.GetProperty("size").GetInt32()!=80||b.GetProperty("elementStride").GetInt32()!=16||ar.GetProperty("kind").GetString()!="array"||ar.GetProperty("elementCount").GetInt32()!=5||ar.GetProperty("uniformStride").GetInt32()!=16)throw new RenderContractException("MATERIAL_SHADOW_REFLECTION");Float4(ar.GetProperty("elementType"));
                var map=P("_engineMaterialShadowMap");Binding(map,8);var tmap=map.GetProperty("type");var scalar=tmap.GetProperty("resultType");if(tmap.GetProperty("kind").GetString()!="resource"||tmap.GetProperty("baseShape").GetString()!="texture2D"||scalar.GetProperty("kind").GetString()!="scalar"||scalar.GetProperty("scalarType").GetString()!="float32")throw new RenderContractException("MATERIAL_SHADOW_REFLECTION");var sizes=tmap.GetProperty("sizes");if(sizes.GetArrayLength()!=1||sizes[0].GetProperty("kind").GetString()!="descriptorTableSlot"||sizes[0].GetProperty("value").GetInt32()!=1)throw new RenderContractException("MATERIAL_SHADOW_REFLECTION");
            }
            if(RenderShadowSampling.RequiresCascades(program))ValidateCascadeShadowReflection(parameters);
            if(resources.Any(r=>r.Kind=="textureCube")){var sampler=P("_engineMaterialCubeSampler");Binding(sampler,5);if(sampler.GetProperty("type").GetProperty("kind").GetString()!="samplerState")throw new RenderContractException("MATERIAL_CUBE_REFLECTION");}
            for (int i = 0; i < resources.Length; i++)
            {
                var resource = resources[i];
                var reflected = P("_engineMaterialTexture" + i);
                Binding(reflected, TextureBinding(program, i));
                var type = reflected.GetProperty("type");
                if (type.GetProperty("kind").GetString() != "resource" ||
                    type.GetProperty("baseShape").GetString() != (resource.Kind == "textureCube" ? "textureCube" : "texture2D"))
                    throw new RenderContractException("MATERIAL_BINDING_REFLECTION");
                var resultType = type.GetProperty("resultType");
                if (ThreeDepthCompareSampling.Uses(program, resource.Name))
                {
                    if (resultType.GetProperty("kind").GetString() != "scalar" || resultType.GetProperty("scalarType").GetString() != "float32")
                        throw new RenderContractException("MATERIAL_BINDING_REFLECTION");
                }
                else Float4(resultType);
                var sizes = type.GetProperty("sizes");
                if (sizes.GetArrayLength() != 1 || sizes[0].GetProperty("kind").GetString() != "descriptorTableSlot" ||
                    sizes[0].GetProperty("value").GetInt32() != 1)
                    throw new RenderContractException("MATERIAL_BINDING_REFLECTION");
            }
            for(int index=0;index<fieldResources.Length;index++)
            {
                var fieldResource=P("_engineMaterialField"+index);Binding(fieldResource,FieldBinding(program,index));var type=fieldResource.GetProperty("type");
                bool combined = fieldResources[index].ThreeSampler is not null;
                if(type.GetProperty("kind").GetString()!="resource"||type.GetProperty("baseShape").GetString()!=(combined?"texture2D":"structuredBuffer")||type.TryGetProperty("access",out var access)&&access.GetString()!="read"||
                    combined && (!type.TryGetProperty("combined", out var isCombined) || !isCombined.GetBoolean())) throw new RenderContractException("MATERIAL_FIELD_REFLECTION");
                var fieldElement = type.GetProperty("resultType");
                if (!combined && fieldResources[index].NumericTexture.HalfFloat)
                {
                    if (fieldElement.GetProperty("kind").GetString() != "scalar" || fieldElement.GetProperty("scalarType").GetString() != "uint32")
                        throw new RenderContractException("MATERIAL_FIELD_REFLECTION");
                }
                else Float4(fieldElement);
                var sizes=type.GetProperty("sizes");if(sizes.GetArrayLength()!=1||sizes[0].GetProperty("kind").GetString()!="descriptorTableSlot"||sizes[0].GetProperty("value").GetInt32()!=1)throw new RenderContractException("MATERIAL_FIELD_REFLECTION");
            }
        }catch(Exception e)when(e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException){throw new RenderContractException("MATERIAL_BINDING_REFLECTION");}
    }

    private static string ValidateAlphaToCoverageReflection(string json)
    {
        using var document = JsonDocument.Parse(json);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("parameters");
            bool found = false;
            foreach (var parameter in document.RootElement.GetProperty("parameters").EnumerateArray())
            {
                if (parameter.GetProperty("name").GetString() != "_engineMultisampleCoverage")
                {
                    parameter.WriteTo(writer);
                    continue;
                }

                var binding = parameter.GetProperty("binding");
                var type = parameter.GetProperty("type");
                if (found || binding.GetProperty("kind").GetString() != "specializationConstant" ||
                    binding.GetProperty("index").GetInt32() != 0 || type.GetProperty("kind").GetString() != "scalar" ||
                    type.GetProperty("scalarType").GetString() != "bool")
                    throw new RenderContractException("MATERIAL_ALPHA_TO_COVERAGE_REFLECTION",
                        "Expected one Boolean _engineMultisampleCoverage specialization constant with ID 0.");
                found = true;
            }
            if (!found)
                throw new RenderContractException("MATERIAL_ALPHA_TO_COVERAGE_REFLECTION",
                    "Missing the _engineMultisampleCoverage specialization constant.");
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    internal static string ValidateGlslLitEnvironmentReflection(string json)
    {
        using var document = JsonDocument.Parse(json);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("parameters");
            var expected = new Dictionary<string, (int Index, string Kind, string? Shape)>(StringComparer.Ordinal)
            {
                ["sceneEnvironmentDiffuse"] = (0, "resource", "textureCube"),
                ["sceneEnvironmentSpecular"] = (1, "resource", "textureCube"),
                ["sceneEnvironmentSampler"] = (3, "samplerState", null),
                ["sceneEnvironment"] = (4, "constantBuffer", null),
                ["sceneEnvironmentDfg"] = (5, "resource", "texture2D"),
                ["sceneEnvironmentDraw"] = (0, "constantBuffer", null)
            };
            foreach (var parameter in document.RootElement.GetProperty("parameters").EnumerateArray())
            {
                string name = parameter.GetProperty("name").GetString()!;
                if (!expected.Remove(name, out var declaration))
                {
                    parameter.WriteTo(writer);
                    continue;
                }
                var binding = parameter.GetProperty("binding");
                var type = parameter.GetProperty("type");
                bool push = name == "sceneEnvironmentDraw";
                if (binding.GetProperty("kind").GetString() != (push ? "pushConstantBuffer" : "descriptorTableSlot") ||
                    binding.GetProperty("index").GetInt32() != declaration.Index ||
                    !push && binding.GetProperty("space").GetInt32() != 3 ||
                    type.GetProperty("kind").GetString() != declaration.Kind ||
                    declaration.Shape is { } shape && type.GetProperty("baseShape").GetString() != shape)
                    throw new RenderContractException("MATERIAL_GLSL_LIT_ENVIRONMENT_REFLECTION", name);
            }
            if (expected.Count != 0)
                throw new RenderContractException("MATERIAL_GLSL_LIT_ENVIRONMENT_REFLECTION", string.Join(", ", expected.Keys));
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
