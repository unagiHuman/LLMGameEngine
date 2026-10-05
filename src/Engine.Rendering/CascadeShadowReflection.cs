using System.Text.Json;

namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    private static void ValidateCascadeShadowReflection(JsonElement parameters)
    {
        JsonElement Parameter(string name,int index)
        {
            var p=parameters.EnumerateArray().Single(p=>p.GetProperty("name").GetString()==name);var b=p.GetProperty("binding");
            if(b.GetProperty("kind").GetString()!="descriptorTableSlot"||b.GetProperty("space").GetInt32()!=2||b.GetProperty("index").GetInt32()!=index)throw new RenderContractException("MATERIAL_SHADOW_REFLECTION");return p.GetProperty("type");
        }
        var block=Parameter("_engineMaterialShadowParameters",7);if(block.GetProperty("kind").GetString()!="constantBuffer")throw new RenderContractException("MATERIAL_SHADOW_REFLECTION");
        var element=block.GetProperty("elementType");var fields=element.GetProperty("fields");
        if(element.GetProperty("kind").GetString()!="struct"||element.GetProperty("sizes").EnumerateArray().Single(v=>v.GetProperty("kind").GetString()=="uniform").GetProperty("value").GetInt32()!=384||fields.GetArrayLength()!=1||fields[0].GetProperty("name").GetString()!="values")throw new RenderContractException("MATERIAL_SHADOW_REFLECTION");
        var binding=fields[0].GetProperty("binding");var array=fields[0].GetProperty("type");
        if(binding.GetProperty("kind").GetString()!="uniform"||binding.GetProperty("offset").GetInt32()!=0||binding.GetProperty("size").GetInt32()!=384||binding.GetProperty("elementStride").GetInt32()!=16||array.GetProperty("kind").GetString()!="array"||array.GetProperty("elementCount").GetInt32()!=24||array.GetProperty("uniformStride").GetInt32()!=16)throw new RenderContractException("MATERIAL_SHADOW_REFLECTION");
        var vector=array.GetProperty("elementType");var scalar=vector.GetProperty("elementType");
        if(vector.GetProperty("kind").GetString()!="vector"||vector.GetProperty("elementCount").GetInt32()!=4||scalar.GetProperty("kind").GetString()!="scalar"||scalar.GetProperty("scalarType").GetString()!="float32")throw new RenderContractException("MATERIAL_SHADOW_REFLECTION");
        for(int i=0;i<4;i++)
        {
            var map=Parameter("_engineMaterialShadowMap"+i,8+i);var result=map.GetProperty("resultType");var sizes=map.GetProperty("sizes");
            if(map.GetProperty("kind").GetString()!="resource"||map.GetProperty("baseShape").GetString()!="texture2D"||result.GetProperty("kind").GetString()!="scalar"||result.GetProperty("scalarType").GetString()!="float32"||sizes.GetArrayLength()!=1||sizes[0].GetProperty("kind").GetString()!="descriptorTableSlot"||sizes[0].GetProperty("value").GetInt32()!=1)throw new RenderContractException("MATERIAL_SHADOW_REFLECTION");
        }
    }
}
