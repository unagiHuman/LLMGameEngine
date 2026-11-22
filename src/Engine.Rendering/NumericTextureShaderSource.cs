using System.Text;

namespace Engine.Rendering;

internal static class NumericTextureShaderSource
{
    internal static string ElementType(NumericTextureLayout layout) => layout.HalfFloat ? "uint" : "float4";

    internal static string UnpackHalf(string low, string high)
        => $"float4(f16tof32({low}&65535u),f16tof32({low}>>16),f16tof32({high}&65535u),f16tof32({high}>>16))";

    internal static string Sampler(ShaderResourceBinding binding, string buffer, string size, string linear, string repeat,
        string finite, string invalid, string address)
    {
        string name = binding.Name;
        var layout = binding.NumericTexture;
        string read = "_engineNumericRead_" + name;
        string dimensions = "_engineNumericDims_" + name;
        string levelSample = "_engineNumericSampleLevel_" + name;
        string maxLod = "_engineNumericMaxLod_" + name;
        var source = new StringBuilder();
        if (layout.HalfFloat)
            source.AppendLine($"float4 {read}(int index){{uint lo={buffer}[index*2],hi={buffer}[index*2+1];return {UnpackHalf("lo","hi")};}}");
        else
            source.AppendLine($"float4 {read}(int index){{return {buffer}[index];}}");

        string highest = layout.MipFilter == TextureMipFilter.None ? "0" : $"firstbithigh(uint(max(({size}).x,({size}).y)))";
        source.AppendLine($"int {maxLod}(){{return {highest};}}");
        source.AppendLine($"int2 {dimensions}(int level,out int offset){{int2 extent=int2({size});offset=0;for(int i=0;i<level;++i){{offset+=extent.x*extent.y;extent=max(int2(1),extent>>1);}}return extent;}}");
        string invalidLod = $"!{finite}(lod)||lod<0||lod>float({maxLod}())||lod!=floor(lod)";
        source.AppendLine($"float2 _engineBufferExtent_{name}(float lod){{if({invalidLod}){{{invalid}return float2(1);}}int offset;return float2({dimensions}(int(lod),offset));}}");
        source.AppendLine($"float4 _engineLoadBufferTexel_{name}(float2 xy,float lod){{if({invalidLod}){{{invalid}return float4(0);}}int offset;int2 extent={dimensions}(int(lod),offset);if(!{finite}(xy)||any(xy<0)||any(xy!=floor(xy))||any(xy>=float2(extent))){{{invalid}return float4(0);}}int2 p=int2(xy);float4 value={read}(offset+p.y*extent.x+p.x);if(!{finite}(value)){{{invalid}}}return value;}}");
        source.AppendLine($$"""
            float4 {{levelSample}}(float2 uv,int level) {
                int offset;
                int2 extent={{dimensions}}(level,offset);
                bool wrap={{repeat}};
                float2 pixel=(wrap?frac(uv):saturate(uv))*float2(extent);
                if (!({{linear}})) {
                    int2 point = {{address}}(int2(floor(pixel)),extent,wrap);
                    return {{read}}(offset+point.y*extent.x+point.x);
                }
                pixel-=.5;
                int2 origin=int2(floor(pixel));
                float2 weight=frac(pixel);
                int2 a={{address}}(origin,extent,wrap),b={{address}}(origin+int2(1,0),extent,wrap);
                int2 c={{address}}(origin+int2(0,1),extent,wrap),d={{address}}(origin+int2(1,1),extent,wrap);
                return lerp(lerp({{read}}(offset+a.y*extent.x+a.x),{{read}}(offset+b.y*extent.x+b.x),weight.x),
                            lerp({{read}}(offset+c.y*extent.x+c.x),{{read}}(offset+d.y*extent.x+d.x),weight.x),weight.y);
            }
            """);
        string selection = layout.MipFilter switch
        {
            TextureMipFilter.None => $"float4 value={levelSample}(uv,0);",
            TextureMipFilter.Nearest => $"float4 value={levelSample}(uv,int(floor(clamp(lod,0,{maxLod}())+.5)));",
            TextureMipFilter.Linear => $"lod=clamp(lod,0,{maxLod}());int lo=int(floor(lod)),hi=min(lo+1,{maxLod}());float4 value={levelSample}(uv,lo);if(lod>lo)value=lerp(value,{levelSample}(uv,hi),lod-lo);",
            _ => throw new RenderContractException("SHADER_NUMERIC_TEXTURE_LAYOUT")
        };
        string lodZero = layout.MipFilter == TextureMipFilter.None ? "||lod!=0" : "";
        source.AppendLine($"float4 _engineSample_{name}(float2 uv,float lod){{if(!{finite}(uv)||!{finite}(lod){lodZero}){{{invalid}return float4(0);}}{selection}if(!{finite}(value)){{{invalid}}}return value;}}");
        return source.ToString();
    }

    internal static string ComputeTarget(string source, NumericTextureLayout layout)
    {
        if (!layout.IsExtended) return source;
        const string store = "outputValues[index]=_engineComputeBits.x;outputValues[index+1]=_engineComputeBits.y;outputValues[index+2]=_engineComputeBits.z;outputValues[index+3]=_engineComputeBits.w;";
        if (layout.HalfFloat)
        {
            source = source.Replace("uint index=(tid.y*p.outWidth+tid.x)*4;", "uint index=(tid.y*p.outWidth+tid.x)*2;", StringComparison.Ordinal)
                .Replace(store, """
                    if(any(abs(_engineComputeResult)>65504.0))_engineComputeBits=uint4(0x7fc00000u);
                    uint4 halfBits=f32tof16(asfloat(_engineComputeBits));
                    outputValues[index]=halfBits.x|(halfBits.y<<16);
                    outputValues[index+1]=halfBits.z|(halfBits.w<<16);
                    """, StringComparison.Ordinal);
        }
        if (layout.MipFilter == TextureMipFilter.None) return source;
        string load = layout.HalfFloat
            ? $"uint lo=outputValues[index*2],hi=outputValues[index*2+1];return {UnpackHalf("lo","hi")};"
            : "uint baseWord=index*4;return asfloat(uint4(outputValues[baseWord],outputValues[baseWord+1],outputValues[baseWord+2],outputValues[baseWord+3]));";
        string write = layout.HalfFloat
            ? "uint4 bits=f32tof16(value);outputValues[index*2]=bits.x|(bits.y<<16);outputValues[index*2+1]=bits.z|(bits.w<<16);"
            : "uint4 bits=asuint(value);uint baseWord=index*4;outputValues[baseWord]=bits.x;outputValues[baseWord+1]=bits.y;outputValues[baseWord+2]=bits.z;outputValues[baseWord+3]=bits.w;";
        const string entry = "[shader(\"compute\")]";
        string mip = $$"""
            float4 _engineMipRead(uint index) { {{load}} }
            void _engineGenerateMip(uint2 pixel) {
                uint2 src=uint2(p.width,p.height), dst=uint2(p.outWidth,p.outHeight);
                // Integrate the exact source footprint, including the edges of odd dimensions.
                uint2 whole=src/dst, remainder=src%dst;
                uint2 begin=pixel*whole+(pixel*remainder)/dst;
                uint2 first=(pixel*remainder)%dst, last=first+src;
                uint2 end=begin+(last+dst-1)/dst;
                float4 value=float4(0);
                for(uint y=begin.y;y<end.y;++y)for(uint x=begin.x;x<end.x;++x) {
                    uint2 tap=uint2(x,y)-begin;
                    uint2 overlap=min(last,(tap+1)*dst)-max(first,tap*dst);
                    float2 scale=float2(overlap)/float2(src);
                    value+=_engineMipRead(p.uiCount+y*src.x+x)*(scale.x*scale.y);
                }
                uint index=p.pad1+pixel.y*dst.x+pixel.x;
                {{write}}
            }
            """;
        return source.Replace(entry, mip + "\n" + entry, StringComparison.Ordinal)
            .Replace("if(tid.x>=p.outWidth||tid.y>=p.outHeight)return;",
                "if(tid.x>=p.outWidth||tid.y>=p.outHeight)return;\n    if(p.mode==255u){_engineGenerateMip(tid.xy);return;}", StringComparison.Ordinal);
    }
}
