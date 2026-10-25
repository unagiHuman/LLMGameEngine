using System.Text;

namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    // Only explicit interpolated resource kinds use this source. Legacy nearest
    // products retain their original generated source, IR and cache identity.
    private static string InterpolatedShadowHelpers(ShaderProgram program,bool receiverPlane=false)
    {
        string name=ShadowResources(program).Single().Name;bool cascaded=RenderShadowSampling.RequiresCascades(program);
        var text=new StringBuilder(receiverPlane?ReceiverPlaneHelpers:cascaded
            ?"struct _engineMaterialShadowBlock{float4 values[24];};\n[[vk::binding(7,2)]] ConstantBuffer<_engineMaterialShadowBlock> _engineMaterialShadowParameters;\n"
            :"struct _engineMaterialShadowBlock{float4 values[5];};\n[[vk::binding(7,2)]] ConstantBuffer<_engineMaterialShadowBlock> _engineMaterialShadowParameters;\n");
        if(!receiverPlane){if(cascaded)for(int i=0;i<4;i++)text.AppendLine($"[[vk::binding({8+i},2)]] Texture2D<float> _engineMaterialShadowMap{i};");
        else text.AppendLine("[[vk::binding(8,2)]] Texture2D<float> _engineMaterialShadowMap;");}
        for(int i=0;i<(cascaded?4:1);i++)
        {
            string map=cascaded?"_engineMaterialShadowMap"+i:"_engineMaterialShadowMap";
            string function=cascaded?"_engineCascadeTap"+i:"_engineShadowVisibility_"+name;
            int row=cascaded?i*5:0;
            text.AppendLine($$"""
            float {{function}}(float3 position{{(receiverPlane?",float3 receiverNormal":"")}})
            {
                if(!_engineSurfaceFinite(position)){_engineSurfaceInvalid=true;return 0;}
                float4 clip=position.x*_engineMaterialShadowParameters.values[{{row}}]+position.y*_engineMaterialShadowParameters.values[{{row+1}}]+position.z*_engineMaterialShadowParameters.values[{{row+2}}]+_engineMaterialShadowParameters.values[{{row+3}}];
                float4 settings=_engineMaterialShadowParameters.values[{{row+4}}];
                if(!_engineSurfaceFinite(clip)||!_engineSurfaceFinite(settings)||clip.w<=0){_engineSurfaceInvalid=true;return 0;}
                float3 projected=clip.xyz/clip.w;float2 uv=projected.xy*.5+.5;
                if(!_engineSurfaceFinite(projected)||!_engineSurfaceFinite(uv)){_engineSurfaceInvalid=true;return 0;}
                if(any(uv<0)||any(uv>=1)||projected.z<0||projected.z>1)return 1;
                int size=int(settings.w),radius=int(settings.z);float2 coordinate=uv*float(size)-.5;
                {{(receiverPlane?$"float2 depthGradient=_engineReceiverPlaneGradient(receiverNormal,projected,clip.w,_engineMaterialShadowParameters.values[{row}],_engineMaterialShadowParameters.values[{row+1}],_engineMaterialShadowParameters.values[{row+2}]);":"")}}
                int2 center=int2(floor(coordinate));float2 fraction=frac(coordinate);float lit=0;
                // Bilinear taps overlap: each of the (2r+2)^2 unique texels
                // contributes once. Interpolate comparisons, never depth.
                for(int y=-radius;y<=radius+1;y++)for(int x=-radius;x<=radius+1;x++)
                {
                    float wx=x==-radius?1-fraction.x:x==radius+1?fraction.x:1;
                    float wy=y==-radius?1-fraction.y:y==radius+1?fraction.y:1;
                    float weight=wx*wy;if(weight<=0)continue;
                    int2 texel=center+int2(x,y);
                    if(any(texel<0)||any(texel>=size)){lit+=weight;continue;}
                    float depth={{map}}.Load(int3(texel,0));
                    if(!_engineSurfaceFinite(depth)||depth<0||depth>1){_engineSurfaceInvalid=true;return 0;}
                    lit+=(projected.z{{(receiverPlane?"+dot(depthGradient,(float2(texel)+.5)/float(size)-uv)":"")}}-settings.y<=depth?1:0)*weight;
                }
                // Weighted float32 sums can exceed one by a few ulps even when every comparison is lit.
                // Keep the public visibility range before strict consumers such as caustics use it.
                float width=float(2*radius+1);return saturate(lit/(width*width));
            }
            """);
        }
        if(cascaded)
        {
            string args=receiverPlane?",receiverNormal":"";
            text.AppendLine("float _engineCascadeAt(int index,float3 position"+(receiverPlane?",float3 receiverNormal":"")+"){if(index==0)return _engineCascadeTap0(position"+args+");if(index==1)return _engineCascadeTap1(position"+args+");if(index==2)return _engineCascadeTap2(position"+args+");return _engineCascadeTap3(position"+args+");}");
            text.AppendLine($$"""
            float _engineShadowVisibility_{{name}}(float3 position{{(receiverPlane?",float3 receiverNormal":"")}})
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
                    if(width>0&&depth>=start&&depth<=start+width)return lerp(_engineCascadeAt(c,position{{args}}),_engineCascadeAt(c+1,position{{args}}),(depth-start)/width);
                }
                return _engineCascadeAt(index,position{{args}});
            }
            """);
        }
        if(program.Nodes.Any(n=>n.Operation==nameof(ShaderOperation.DirectLightingShadowed)))
        {
            string ordinal=cascaded?"_engineMaterialShadowParameters.values[23].z":"_engineMaterialShadowParameters.values[4].x";
            string helper=LightingHelpers[LightingHelpers.IndexOf("float3 _engineDirectLighting(",StringComparison.Ordinal)..];
            helper=helper.Replace("_engineDirectLighting(","_engineDirectLightingShadowed_"+name+"(",StringComparison.Ordinal)
                .Replace("sum+=(diffuse+specular)*c.rgb*c.w*nl*attenuation;","float visibility=j==int("+ordinal+")?_engineShadowVisibility_"+name+"(position"+(receiverPlane?",receiverNormal":"")+"):1;sum+=(diffuse+specular)*c.rgb*c.w*nl*attenuation*visibility;",StringComparison.Ordinal);
            if(receiverPlane)helper=helper.Replace("float3 viewDirection)","float3 viewDirection,float3 receiverNormal)",StringComparison.Ordinal);
            text.AppendLine(helper);
        }
        // Legacy calls keep their sampling behavior; only the explicit geometric-normal overload opts in.
        if(!receiverPlane&&RenderShadowSampling.RequiresReceiverPlane(program))text.AppendLine(InterpolatedShadowHelpers(program,true));
        return text.ToString();
    }
}
