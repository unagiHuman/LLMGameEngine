using System.Buffers.Binary;
using System.Text;

namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    internal static void ValidateShadowKind(ShaderProgram program,IReadOnlyDictionary<string,RenderDirectionalShadow> shadows,string code)
    {
        foreach(var resource in ShadowResources(program))
            if(!shadows.TryGetValue(resource.Name,out var shadow)||shadow.IsCascaded!=(resource.Kind==RenderShadowSampling.CascadeKind))throw new RenderContractException(code);
    }
    internal static byte[] CascadeShadowData(RenderDirectionalShadow shadow,int lightOrdinal)
    {
        var maps=shadow.Cascades;var values=new float[96];
        for(int i=0;i<RenderDirectionalShadow.MaximumCascades;i++)
        {
            var map=maps[Math.Min(i,maps.Length-1)];var m=map.ViewProjection;
            float[] fields=[m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44,lightOrdinal,map.DepthBias,map.PcfRadius,map.Size];Array.Copy(fields,0,values,i*20,20);
            values[84+i]=map.FarDepth;values[88+i]=i<maps.Length-1?shadow.BlendWidth(i):0;
        }
        values[80]=shadow.ViewDepthPlane.X;values[81]=shadow.ViewDepthPlane.Y;values[82]=shadow.ViewDepthPlane.Z;values[83]=shadow.ViewDepthPlane.W;
        values[92]=maps.Length;values[93]=maps[0].NearDepth;values[94]=lightOrdinal;
        var result=new byte[RenderDirectionalShadow.CascadeParameterBytes];for(int i=0;i<values.Length;i++)BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(i*4,4),BitConverter.SingleToInt32Bits(values[i]));return result;
    }
    private static string CascadeShadowHelpers(ShaderProgram program)
    {
        string name=ShadowResources(program).Single().Name;
        var text=new StringBuilder("struct _engineMaterialShadowBlock{float4 values[24];};\n[[vk::binding(7,2)]] ConstantBuffer<_engineMaterialShadowBlock> _engineMaterialShadowParameters;\n");
        for(int i=0;i<4;i++)text.AppendLine($"[[vk::binding({8+i},2)]] Texture2D<float> _engineMaterialShadowMap{i};");
        for(int i=0;i<4;i++)text.AppendLine($$"""
        float _engineCascadeTap{{i}}(float3 position)
        {
            float4 clip=position.x*_engineMaterialShadowParameters.values[{{i*5}}]+position.y*_engineMaterialShadowParameters.values[{{i*5+1}}]+position.z*_engineMaterialShadowParameters.values[{{i*5+2}}]+_engineMaterialShadowParameters.values[{{i*5+3}}];
            float4 settings=_engineMaterialShadowParameters.values[{{i*5+4}}];
            if(!_engineSurfaceFinite(clip)||!_engineSurfaceFinite(settings)||clip.w<=0){_engineSurfaceInvalid=true;return 0;}
            float3 projected=clip.xyz/clip.w;float2 uv=projected.xy*.5+.5;
            if(!_engineSurfaceFinite(projected)||!_engineSurfaceFinite(uv)){_engineSurfaceInvalid=true;return 0;}
            if(any(uv<0)||any(uv>=1)||projected.z<0||projected.z>1)return 1;
            int size=int(settings.w),radius=int(settings.z);int2 center=int2(floor(uv*float(size)));float lit=0;int count=0;
            for(int y=-radius;y<=radius;y++)for(int x=-radius;x<=radius;x++)
            {
                int2 texel=center+int2(x,y);count++;
                if(any(texel<0)||any(texel>=size)){lit+=1;continue;}
                float depth=_engineMaterialShadowMap{{i}}.Load(int3(texel,0));
                if(!_engineSurfaceFinite(depth)||depth<0||depth>1){_engineSurfaceInvalid=true;return 0;}
                lit+=projected.z-settings.y<=depth?1:0;
            }
            return lit/float(count);
        }
        """);
        text.AppendLine("float _engineCascadeAt(int index,float3 position){if(index==0)return _engineCascadeTap0(position);if(index==1)return _engineCascadeTap1(position);if(index==2)return _engineCascadeTap2(position);return _engineCascadeTap3(position);}");
        text.AppendLine($$"""
        float _engineShadowVisibility_{{name}}(float3 position)
        {
            if(!_engineSurfaceFinite(position)){_engineSurfaceInvalid=true;return 0;}
            float depth=dot(float4(position,1),_engineMaterialShadowParameters.values[20]);
            float4 ends=_engineMaterialShadowParameters.values[21],widths=_engineMaterialShadowParameters.values[22],config=_engineMaterialShadowParameters.values[23];
            if(!_engineSurfaceFinite(depth)||!_engineSurfaceFinite(ends)||!_engineSurfaceFinite(widths)||!_engineSurfaceFinite(config)){_engineSurfaceInvalid=true;return 0;}
            int count=int(config.x);if(depth<config.y||depth>ends[count-1])return 1;
            int index=0;for(int c=0;c<count-1;c++){if(depth>=ends[c])index=c+1;}
            for(int c=0;c<count-1;c++)
            {
                float width=widths[c],start=ends[c]-width*.5;
                if(width>0&&depth>=start&&depth<=start+width)return lerp(_engineCascadeAt(c,position),_engineCascadeAt(c+1,position),(depth-start)/width);
            }
            return _engineCascadeAt(index,position);
        }
        """);
        if(program.Nodes.Any(n=>n.Operation==nameof(ShaderOperation.DirectLightingShadowed)))
        {
            string helper=LightingHelpers[LightingHelpers.IndexOf("float3 _engineDirectLighting(",StringComparison.Ordinal)..];
            helper=helper.Replace("_engineDirectLighting(","_engineDirectLightingShadowed_"+name+"(",StringComparison.Ordinal)
                .Replace("sum+=(diffuse+specular)*c.rgb*c.w*nl*attenuation;","float visibility=j==int(_engineMaterialShadowParameters.values[23].z)?_engineShadowVisibility_"+name+"(position):1;sum+=(diffuse+specular)*c.rgb*c.w*nl*attenuation*visibility;",StringComparison.Ordinal);
            text.AppendLine(helper);
        }
        return text.ToString();
    }
}
