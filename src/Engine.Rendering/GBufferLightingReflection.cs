using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

public static partial class GBufferLightingShaderAuthoring
{
    /// <summary>Require the precise Compute entry, descriptor ownership, storage types, block sizes and eight-byte extent Push ABI.</summary>
    public static void ValidateReflection(string json, ShaderProgram program, RenderGBufferLayout layout)
    {
        Validate(program, layout); if (Encoding.UTF8.GetByteCount(json) > (program.Capacity==ShaderCapacity.DeviceBudget?program.InputBudgetBytes:1048576)) throw new RenderContractException("GBUFFER_LIGHTING_REFLECTION_SIZE");
        try
        {
            using var document = JsonDocument.Parse(json); var root = document.RootElement; var entries = root.GetProperty("entryPoints");
            if (entries.GetArrayLength() != 1 || entries[0].GetProperty("name").GetString() != EntryPoint || entries[0].GetProperty("stage").GetString() != "compute" || !entries[0].GetProperty("threadGroupSize").EnumerateArray().Select(v => v.GetInt32()).SequenceEqual(new[] { 8, 8, 1 })) throw new RenderContractException("GBUFFER_LIGHTING_REFLECTION_ENTRY");
            var parameters = root.GetProperty("parameters").EnumerateArray().ToArray(); var cubes = MaterialShaderAuthoring.TextureResources(program);
            int expected = 6 + layout.ColorAttachmentCount + cubes.Length + (cubes.Length > 0 ? 1 : 0) + (MaterialLighting.RequiresLights(program) ? 1 : 0) + (RenderShadowSampling.RequiresShadow(program) ? 1+RenderShadowSampling.MapDescriptorCount(program) : 0);
            if (parameters.Length != expected || parameters.Select(p => p.GetProperty("name").GetString()).Distinct(StringComparer.Ordinal).Count() != parameters.Length) throw new RenderContractException("GBUFFER_LIGHTING_REFLECTION_DESCRIPTORS");
            JsonElement Find(string name) => parameters.Single(p => p.GetProperty("name").GetString() == name);
            void Scalar(JsonElement type, string scalar) { if (type.GetProperty("kind").GetString() != "scalar" || type.GetProperty("scalarType").GetString() != scalar) throw new RenderContractException("GBUFFER_LIGHTING_REFLECTION_TYPE"); }
            void Vector4(JsonElement type) { if (type.GetProperty("kind").GetString() != "vector" || type.GetProperty("elementCount").GetInt32() != 4) throw new RenderContractException("GBUFFER_LIGHTING_REFLECTION_TYPE"); Scalar(type.GetProperty("elementType"), "float32"); }
            JsonElement Descriptor(string name, int set, int index)
            {
                var parameter = Find(name); var binding = parameter.GetProperty("binding");
                if (binding.GetProperty("kind").GetString() != "descriptorTableSlot" || binding.GetProperty("index").GetInt32() != index || (binding.TryGetProperty("space", out var space) ? space.GetInt32() : 0) != set) throw new RenderContractException("GBUFFER_LIGHTING_REFLECTION_BINDING");
                return parameter.GetProperty("type");
            }
            void Resource(string name, int set, int index, string shape, string scalar, bool vector = false, bool writable = false)
            {
                var type = Descriptor(name, set, index); if (type.GetProperty("kind").GetString() != "resource" || type.GetProperty("baseShape").GetString() != shape) throw new RenderContractException("GBUFFER_LIGHTING_REFLECTION_TYPE");
                if (vector) Vector4(type.GetProperty("resultType")); else Scalar(type.GetProperty("resultType"), scalar);
                var access = type.TryGetProperty("access", out var a) ? a.GetString() : null; if (writable ? access != "readWrite" : access is not null and not "read") throw new RenderContractException("GBUFFER_LIGHTING_REFLECTION_ACCESS");
                var sizes = type.GetProperty("sizes"); if (sizes.GetArrayLength() != 1 || sizes[0].GetProperty("kind").GetString() != "descriptorTableSlot" || sizes[0].GetProperty("value").GetInt32() != 1) throw new RenderContractException("GBUFFER_LIGHTING_REFLECTION_BINDING");
            }
            void Block(string name, int set, int index, int count)
            {
                var type = Descriptor(name, set, index); if (type.GetProperty("kind").GetString() != "constantBuffer") throw new RenderContractException("GBUFFER_LIGHTING_REFLECTION_BLOCK");
                var structure = type.GetProperty("elementType"); var size = structure.GetProperty("sizes").EnumerateArray().Single(s => s.GetProperty("kind").GetString() == "uniform").GetProperty("value").GetInt32();
                var fields = structure.GetProperty("fields"); if (structure.GetProperty("kind").GetString() != "struct" || size != count * 16 || fields.GetArrayLength() != 1 || fields[0].GetProperty("name").GetString() != "values") throw new RenderContractException("GBUFFER_LIGHTING_REFLECTION_BLOCK");
                var field = fields[0]; var binding = field.GetProperty("binding"); var array = field.GetProperty("type");
                if (binding.GetProperty("kind").GetString() != "uniform" || binding.GetProperty("offset").GetInt32() != 0 || binding.GetProperty("size").GetInt32() != count * 16 || binding.GetProperty("elementStride").GetInt32() != 16 || array.GetProperty("kind").GetString() != "array" || array.GetProperty("elementCount").GetInt32() != count || array.GetProperty("uniformStride").GetInt32() != 16) throw new RenderContractException("GBUFFER_LIGHTING_REFLECTION_BLOCK");
                Vector4(array.GetProperty("elementType"));
            }
            Resource("_engineGBufferOutput", 0, 0, "structuredBuffer", "uint32", writable: true);
            Block("_engineGBufferView", 0, 1, 11); Resource("_engineGBufferDepth", 0, 2, "texture2D", "float32"); Resource("_engineGBufferIdentity", 0, 3, "texture2D", "uint32");
            for (int i = 0; i < layout.ColorAttachmentCount; i++) Resource("_engineGBufferPlane" + i, 0, i + 4, "texture2D", "float32", vector: true);
            Block("_engineMaterialParameters", 2, 0, 20);
            for (int i = 0; i < cubes.Length; i++) Resource("_engineMaterialTexture" + i, 2, i + 1, "textureCube", "float32", vector: true);
            if (cubes.Length > 0 && Descriptor("_engineMaterialCubeSampler", 2, 5).GetProperty("kind").GetString() != "samplerState") throw new RenderContractException("GBUFFER_LIGHTING_REFLECTION_TYPE");
            if (MaterialLighting.RequiresLights(program)) Block("_engineMaterialLights", 2, 6, 65);
            if (RenderShadowSampling.RequiresCascades(program)) { Block("_engineMaterialShadowParameters", 2, 7, 24);for(int i=0;i<4;i++)Resource("_engineMaterialShadowMap"+i,2,8+i,"texture2D","float32"); }
            else if (RenderShadowSampling.RequiresShadow(program)) { Block("_engineMaterialShadowParameters", 2, 7, 5); Resource("_engineMaterialShadowMap", 2, 8, "texture2D", "float32"); }
            var push = Find("p"); var pushBinding = push.GetProperty("binding"); var pushType = push.GetProperty("type");
            if (pushBinding.GetProperty("kind").GetString() != "pushConstantBuffer" || pushBinding.GetProperty("index").GetInt32() != 0 || pushType.GetProperty("kind").GetString() != "constantBuffer") throw new RenderContractException("GBUFFER_LIGHTING_REFLECTION_PUSH");
            var pushStructure = pushType.GetProperty("elementType"); var pushFields = pushStructure.GetProperty("fields");
            if (pushStructure.GetProperty("kind").GetString() != "struct" || pushStructure.GetProperty("sizes").EnumerateArray().Single(s => s.GetProperty("kind").GetString() == "uniform").GetProperty("value").GetInt32() != PushConstantBytes || pushFields.GetArrayLength() != 2) throw new RenderContractException("GBUFFER_LIGHTING_REFLECTION_PUSH");
            for (int i = 0; i < 2; i++) { var field = pushFields[i]; var binding = field.GetProperty("binding"); if (field.GetProperty("name").GetString() != (i == 0 ? "width" : "height") || binding.GetProperty("kind").GetString() != "uniform" || binding.GetProperty("offset").GetInt32() != i * 4 || binding.GetProperty("size").GetInt32() != 4) throw new RenderContractException("GBUFFER_LIGHTING_REFLECTION_PUSH"); Scalar(field.GetProperty("type"), "uint32"); }
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        { throw new RenderContractException("GBUFFER_LIGHTING_REFLECTION_SCHEMA"); }
    }
}
