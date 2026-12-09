using System.Text.Json;
namespace Engine.Rendering;

public static class ForwardLayout
{
    public const int VertexStride=32,InstanceStride=160,FrameBytes=208;
    /// <summary>Colour-pass frame buffers carry one more float4 after the 208-byte frame: the render view values
    /// (RenderView2D.MaterialValues) that a material reads as the input materialRenderView. Shaders that do not read it
    /// keep the 208-byte frame struct.</summary>
    public const int ViewFrameBytes=224;
    internal const int ThreeColorFrameBytes=ViewFrameBytes+64;
    internal const int ThreeRasterFrameBytes=ThreeColorFrameBytes+16;
    public static void ValidateMaterialReflection(string json,ShaderProgram program)=>MaterialShaderAuthoring.ValidateReflection(json,program);
    public static void ValidateReflection(string json) => ValidateReflection(json, threeColorVertex: false);
    internal static void ValidateReflection(string json, bool threeColorVertex, bool threeRaster = false)
    {
        try
        {
            using var document=JsonDocument.Parse(json);var parameters=document.RootElement.GetProperty("parameters");
            if(parameters.GetArrayLength()!=5)throw new RenderContractException("SHADER_DESCRIPTOR_BINDING");
            var frame=Parameter(parameters,"frame");Binding(frame,0,0);var type=frame.GetProperty("type");
            if(type.GetProperty("kind").GetString()!="constantBuffer")throw new RenderContractException("SHADER_FRAME_BINDING");
            var element=type.GetProperty("elementType");int frameBytes=UniformSize(element);
            if(element.GetProperty("kind").GetString()!="struct"||
                (threeRaster ? frameBytes != ThreeRasterFrameBytes : frameBytes is not (FrameBytes or ViewFrameBytes) &&
                    !(threeColorVertex && frameBytes==ThreeColorFrameBytes)))throw new RenderContractException("SHADER_FRAME_LAYOUT");
            string[] names=["viewRows","lightRows","eyeExposure","viewDirectionOrtho","lightDirectionIntensity","lightColorAmbient","shadowParameters","viewParameters",MaterialShaderAuthoring.ThreeAuthorViewProjection,MaterialShaderAuthoring.ThreeRaster];
            int[] offsets=[0,64,128,144,160,176,192,208,ViewFrameBytes,ThreeColorFrameBytes],sizes=[64,64,16,16,16,16,16,16,64,16];var fields=element.GetProperty("fields");
            int count=threeRaster ? 10 : frameBytes==ThreeColorFrameBytes?9:frameBytes==ViewFrameBytes?8:7;
            if(fields.GetArrayLength()!=count)throw new RenderContractException("SHADER_FRAME_LAYOUT");
            for(int i=0;i<count;i++)
            {
                var field=fields[i];var binding=field.GetProperty("binding");var fieldType=field.GetProperty("type");
                if(field.GetProperty("name").GetString()!=names[i]||binding.GetProperty("kind").GetString()!="uniform"||binding.GetProperty("offset").GetInt32()!=offsets[i]||binding.GetProperty("size").GetInt32()!=sizes[i]||UniformSize(fieldType)!=sizes[i])throw new RenderContractException("SHADER_FRAME_LAYOUT");
                if(i==8 || threeColorVertex && i==0 && fieldType.GetProperty("kind").GetString()=="matrix")
                {
                    if(fieldType.GetProperty("kind").GetString()!="matrix"||fieldType.GetProperty("rowCount").GetInt32()!=4||
                        fieldType.GetProperty("columnCount").GetInt32()!=4||binding.GetProperty("elementStride").GetInt32()!=0)
                        throw new RenderContractException("SHADER_FRAME_LAYOUT");
                    Float(fieldType.GetProperty("elementType"));
                    continue;
                }
                if(i<2){if(fieldType.GetProperty("kind").GetString()!="array"||fieldType.GetProperty("elementCount").GetInt32()!=4||fieldType.GetProperty("uniformStride").GetInt32()!=16||binding.GetProperty("elementStride").GetInt32()!=16)throw new RenderContractException("SHADER_FRAME_LAYOUT");fieldType=fieldType.GetProperty("elementType");}
                else if(binding.GetProperty("elementStride").GetInt32()!=4)throw new RenderContractException("SHADER_FRAME_LAYOUT");
                Float4(fieldType);
            }
            string[] descriptors=["shadowMap","shadowSampler","baseMap","baseSampler"];int[] indices=[1,2,0,1],spaces=[0,0,1,1];
            for(int i=0;i<4;i++)
            {
                var parameter=Parameter(parameters,descriptors[i]);Binding(parameter,spaces[i],indices[i]);var descriptor=parameter.GetProperty("type");
                if(i%2==1){if(descriptor.GetProperty("kind").GetString()!="samplerState")throw new RenderContractException("SHADER_DESCRIPTOR_TYPE");}
                else {if(descriptor.GetProperty("kind").GetString()!="resource"||descriptor.GetProperty("baseShape").GetString()!="texture2D")throw new RenderContractException("SHADER_DESCRIPTOR_TYPE");var result=descriptor.GetProperty("resultType");if(i==0)Float(result);else Float4(result);}
                var sizesArray=descriptor.GetProperty("sizes");if(sizesArray.GetArrayLength()!=1||sizesArray[0].GetProperty("kind").GetString()!="descriptorTableSlot"||sizesArray[0].GetProperty("value").GetInt32()!=1)throw new RenderContractException("SHADER_DESCRIPTOR_TYPE");
            }
        }
        catch(Exception error)when(error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException){throw new RenderContractException("SHADER_REFLECTION_SCHEMA");}
    }
    private static JsonElement Parameter(JsonElement values,string name)
    {var matched=values.EnumerateArray().Where(p=>p.GetProperty("name").GetString()==name).ToArray();if(matched.Length!=1)throw new RenderContractException("SHADER_DESCRIPTOR_BINDING");return matched[0];}
    private static void Binding(JsonElement value,int space,int index)
    {var binding=value.GetProperty("binding");if(binding.GetProperty("kind").GetString()!="descriptorTableSlot"||binding.GetProperty("index").GetInt32()!=index||(binding.TryGetProperty("space",out var actual)?actual.GetInt32():0)!=space)throw new RenderContractException("SHADER_DESCRIPTOR_BINDING");}
    private static int UniformSize(JsonElement type)=>type.GetProperty("sizes").EnumerateArray().Single(size=>size.GetProperty("kind").GetString()=="uniform").GetProperty("value").GetInt32();
    private static void Float(JsonElement type){if(type.GetProperty("kind").GetString()!="scalar"||type.GetProperty("scalarType").GetString()!="float32")throw new RenderContractException("SHADER_DESCRIPTOR_TYPE");}
    private static void Float4(JsonElement type){if(type.GetProperty("kind").GetString()!="vector"||type.GetProperty("elementCount").GetInt32()!=4)throw new RenderContractException("SHADER_DESCRIPTOR_TYPE");Float(type.GetProperty("elementType"));}
}
