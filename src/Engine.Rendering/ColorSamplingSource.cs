using System.Text;

namespace Engine.Rendering;

public static partial class ColorShaderAuthoring
{
    internal static bool LegacyScalarBufferSampling=>Environment.GetEnvironmentVariable("ENGINE_SHADER_LEGACY_SCALAR_BUFFER_SAMPLING")=="1";
    internal static string SamplingSource(ShaderProgram program,int uniformFloats,bool forceGuard=false,bool scalarBuffers=false,bool packedBuffers=false,bool sceneImage=false)
    {
        if(program.Resources.Length==0&&!forceGuard)return "";
        var text=new StringBuilder();
        bool finalOnly=program.NumericChecks==ShaderNumericChecks.FinalOutput;
        // Both forms read the same tightly packed float4 pixels. The old scalar form is
        // retained only for source-generation/GPU comparisons; owned packages keep their
        // cooked bytes and are unaffected by this switch. Wrapped-source hashing separates
        // the two products in the development Cook cache.
        text.AppendLine(program.UsesThreeGpuMath
            ? "static bool _engineSampleInvalid; bool _engineSampleFinite(float v){return true;} bool _engineSampleFinite(float2 v){return true;} bool _engineSampleFinite(float3 v){return true;} bool _engineSampleFinite(float4 v){return true;}"
            : "static bool _engineSampleInvalid; bool _engineSampleFinite(float v){return (asuint(v)&0x7f800000u)!=0x7f800000u;} bool _engineSampleFinite(float2 v){return all((asuint(v)&0x7f800000u)!=0x7f800000u);} bool _engineSampleFinite(float3 v){return all((asuint(v)&0x7f800000u)!=0x7f800000u);} bool _engineSampleFinite(float4 v){return all((asuint(v)&0x7f800000u)!=0x7f800000u);}");
        if(program.SemanticSchemaVersion==12||program.SemanticSchemaVersion is 16 or 17 or 18 or 19 or 20 or 21 or 22 or 23 or 24 or 25 or 27 or 28 or 29 or 30 or 31 or 32 or 33 or 36&&program.NodeData.ToArray().Any(n=>n.Operation is ShaderOperation.Sample2DWhen or ShaderOperation.ViewDepthMonotonic))text.AppendLine("void _engineConditionalCoordinates(float2 uv,float lod){if(!_engineSampleFinite(uv)||!_engineSampleFinite(lod))_engineSampleInvalid=true;} void _engineConditionalFallback(float v){if(!_engineSampleFinite(v))_engineSampleInvalid=true;} void _engineConditionalFallback(float4 v){if(!_engineSampleFinite(v))_engineSampleInvalid=true;}");
        string validationCall = program.UsesOutlinedComputeValidation ? "[noinline] " : "";
        foreach(var type in program.NodeData.ToArray().Where(n=>n.Operation==ShaderOperation.Sample2DWhen&&n.Type is ShaderValueType.Float2 or ShaderValueType.Float3).Select(n=>n.Type).Distinct())
            text.AppendLine("void _engineConditionalFallback("+(type==ShaderValueType.Float2?"float2":"float3")+" v){if(!_engineSampleFinite(v))_engineSampleInvalid=true;}");
        for(int components=1;components<=4;components++)
        {
            string type=components==1?"float":"float"+components;
            string zero=components==1?"((asuint(b)&0x7fffffffu)==0)":"any((asuint(b)&0x7fffffffu)==0)";
            text.AppendLine(forceGuard
                ?$"{validationCall}{type} _engineSampleDivide({type} a,{type} b){{if(!_engineSampleFinite(a)||!_engineSampleFinite(b)||{zero}){{_engineSampleInvalid=true;return {type}(0);}}{type} q=a/b;if(!_engineSampleFinite(q)){{_engineSampleInvalid=true;return {type}(0);}}return q;}}"
                :$"{validationCall}{type} _engineSampleDivide({type} a,{type} b){{if(!_engineSampleFinite(a)||!_engineSampleFinite(b)||{zero}){{_engineSampleInvalid=true;return {type}(0);}}return a/b;}}");
            if(forceGuard)text.AppendLine($"{validationCall}{type} _engineComputeCheck({type} v){{if(!_engineSampleFinite(v)){{_engineSampleInvalid=true;return {type}(0);}}return v;}}");
            if(forceGuard&&program.UsesTranscendentalExpressions)
            {
                string negative=components==1?"v<0":"any(v<0)",nonpositive=components==1?"v<=0":"any(v<=0)";
                text.AppendLine($"{validationCall}{type} _engineComputeSqrt({type} v){{if(!_engineSampleFinite(v)||{negative}){{_engineSampleInvalid=true;return {type}(0);}}return _engineComputeCheck(sqrt(v));}}");
                text.AppendLine($"{validationCall}{type} _engineComputeLog({type} v){{if(!_engineSampleFinite(v)||{nonpositive}){{_engineSampleInvalid=true;return {type}(0);}}return _engineComputeCheck(log(v));}}");
            }
            if(forceGuard)text.AppendLine($"{validationCall}{type} _engineComputeExp({type} v){{if(!_engineSampleFinite(v)||{(components==1?"v>88.722839f":"any(v>88.722839f)")}){{_engineSampleInvalid=true;return {type}(0);}}return exp(v);}}");
        }
        // UV is normalized before this call, so bilinear taps lie in [-1,size].
        // Explicit wrapping avoids signed remainder lowering at the negative edge.
        text.AppendLine("int _engineSampleIndex(int i,int size,bool repeat){return repeat?(i<0?i+size:(i>=size?i-size:i)):clamp(i,0,size-1);}");
        if(RenderMotionSampling.RequiresMotion(program))
        {
            // A DeviceBudget table can hold 2^24 rows. Its final leaf can take
            // 25 comparisons. Preserve the source of legacy packages exactly.
            bool budgetedTaa = program.EntryPoint == RenderMotionSampling.ForwardTaaEntry &&
                program.Resources.Any(r => r.Kind == RenderMotionSampling.Kind && r.Name == RenderMotionSampling.BudgetedTaaResource);
            int searchSteps = budgetedTaa ? RenderMotionTable.BudgetedObjectCountBits + 1 : 13;
            text.Append(MotionSource(5+program.Resources.Length, searchSteps));
        }
        string Previous(string source)=>finalOnly?source.Replace("_engineSampleInvalid=true;return float4(0);","return float4(asfloat(2143289344));",StringComparison.Ordinal):source;
        if(RenderPreviousViewShader.RequiresPreviousView(program))text.Append(Previous(PreviousViewSource()));
        if(RenderPreviousViewShader.RequiresIncidentDirection(program))text.Append(Previous(PreviousViewRaySource()));
        if(RenderCubeSampling.RequiresCube(program))text.AppendLine($"[[vk::binding({RenderCubeSampling.SamplerBinding(program)},0)]] SamplerState _engineColorCubeSampler;");
        var postImages = PostImageSampling.Names(program);

        int slot=0;
        string CoordinateGuard(string type)=>finalOnly
            ? $"if(!_engineSampleFinite(uv)||!_engineSampleFinite(lod))return {type}(asfloat(2143289344));if(lod!=0){{_engineSampleInvalid=true;return {type}(0);}}"
            : $"if(!_engineSampleFinite(uv)||!_engineSampleFinite(lod)||lod!=0){{_engineSampleInvalid=true;return {type}(0);}}";
        string identityUvGuard=finalOnly?"if(!_engineSampleFinite(uv))return float4(asfloat(2143289344));":"if(!_engineSampleFinite(uv)){_engineSampleInvalid=true;return float4(0);}";
        foreach(var resource in program.Resources)
        {
            string n=slot.ToString(System.Globalization.CultureInfo.InvariantCulture),v="sampleResource"+n;
            int m=uniformFloats+slot*16;
            if (resource.ThreeSampler is not null)
            {
                ThreeHardwareSampling.Append(text, resource, v, $"{5 + slot},0", fragment: program.FullscreenFragment);
                slot++;
                continue;
            }
            if (resource.NumericTexture.IsExtended)
            {
                text.AppendLine($"[[vk::binding({5+slot},0)]] StructuredBuffer<{NumericTextureShaderSource.ElementType(resource.NumericTexture)}> {v};");
                string address = "_engineNumericAddress_" + resource.Name;
                text.AppendLine($"int2 {address}(int2 p,int2 size,bool wrap){{return int2(_engineSampleIndex(p.x,size.x,wrap),_engineSampleIndex(p.y,size.y,wrap));}}");
                text.Append(NumericTextureShaderSource.Sampler(resource, v, $"float2(uniformValues[{m}],uniformValues[{m+1}])",
                    $"uniformValues[{m+3}]!=0", $"uniformValues[{m+4}]!=0", "_engineSampleFinite", "_engineSampleInvalid=true;", address));
                slot++;
                continue;
            }
            bool buffer=resource.Kind is "colorBuffer" or "storageBuffer";
            bool packed=packedBuffers&&resource.Kind=="storageBuffer";
            bool depthCompare = ThreeDepthCompareSampling.Uses(program, resource.Name);
            string type=resource.Kind=="textureCube"?"TextureCube<float4>":RenderSurfaceSampling.IsBufferResource(resource.Kind)?"StructuredBuffer<float4>":buffer?(scalarBuffers||packed?"StructuredBuffer<float>":"StructuredBuffer<float4>"):resource.Kind==RenderMotionSampling.Kind?"Texture2D<uint>":depthCompare||resource.Kind is "depth2D" or RenderIdentitySampling.Kind||RenderShadowSampling.IsShadow(resource.Kind)?"Texture2D<float>":"Texture2D<float4>";
            text.AppendLine($"[[vk::binding({5+slot},0)]] {type} {v};");
            int postImage = Array.IndexOf(postImages, resource.Name);
            if (postImage >= 0)
            {
                string sampler = PostImageSampling.Sampler(resource.Name);
                if (program.UsesBufferExtent && program.NodeData.ToArray().Any(node => node.Operation == ShaderOperation.BufferExtent && node.Name == resource.Name))
                    text.AppendLine($"float2 _engineBufferExtent_{resource.Name}(){{return float2(uniformValues[{m}],uniformValues[{m+1}]);}}");
                if (depthCompare)
                {
                    text.Append(ThreeDepthCompareSampling.Source(resource.Name, v, sampler,
                        $"{PostImageSampling.FirstSamplerBinding(program) + postImage},0"));
                    slot++;
                    continue;
                }
                text.AppendLine($"[[vk::binding({PostImageSampling.FirstSamplerBinding(program) + postImage},0)]] SamplerState {sampler};");
                if (program.FullscreenFragment)
                {
                    text.AppendLine($"float4 _engineLoadBufferTexel_{resource.Name}(float2 p){{return {v}.Load(int3(int2(p),0));}}");
                    text.AppendLine($"float4 _engineSampleImage_{resource.Name}(float2 uv,float2 dx,float2 dy){{return {v}.SampleGrad({sampler},uv,dx,dy);}}");
                }
                string invalid = finalOnly ? "return float4(asfloat(2143289344));" : "_engineSampleInvalid=true;return float4(0);";
                string valueGuard = finalOnly ? "" : "if(!_engineSampleFinite(value)){_engineSampleInvalid=true;return float4(0);}";
                text.AppendLine($"float4 _engineSample_{resource.Name}(float2 uv,float lod){{if(!_engineSampleFinite(uv)||!_engineSampleFinite(lod)){{{invalid}}}float4 value={v}.SampleLevel({sampler},uv,lod);{valueGuard}return value;}}");
                slot++;
                continue;
            }
            if(resource.Kind=="textureCube")
            {
                string guard=finalOnly?$"if(!_engineSampleFinite(direction)||!_engineSampleFinite(lengthSquared)||!_engineSampleFinite(lod))return float4(asfloat(2143289344));if(lengthSquared<1e-12||lod<0||lod>uniformValues[{m+2}]-1){{_engineSampleInvalid=true;return float4(0);}}":$"if(!_engineSampleFinite(direction)||!_engineSampleFinite(lengthSquared)||lengthSquared<1e-12||!_engineSampleFinite(lod)||lod<0||lod>uniformValues[{m+2}]-1){{_engineSampleInvalid=true;return float4(0);}}";
                string valueGuard=finalOnly?"":"if(!_engineSampleFinite(value)){_engineSampleInvalid=true;return float4(0);}";
                text.AppendLine($"float4 _engineSample_{resource.Name}(float3 direction,float lod){{float lengthSquared=dot(direction,direction);{guard}float4 value={v}.SampleLevel(_engineColorCubeSampler,direction,lod);{valueGuard}return value;}}");
                slot++;continue;
            }
            // The buffer descriptor starts at byte zero; each producer pixel is four
            // consecutive float32 values. A 16-byte element replaces four scalar loads
            // without changing channel order, interpolation, addressing or finite guards.
            bool scene = sceneImage && resource.Name == SceneColorResource;
            string Read(string x,string y,string level) => scene
                ? $"(_engineSceneImage?_engineDisplayTexel(int2({x},{y}),int2(width,height)):{ReadOriginal(x,y,level)})"
                : ReadOriginal(x,y,level);
            string ReadOriginal(string x,string y,string level)=>buffer
                ?(packed?$"_enginePackedRead{n}({y}*width+{x})":scalarBuffers?$"float4({v}[({y}*width+{x})*4],{v}[({y}*width+{x})*4+1],{v}[({y}*width+{x})*4+2],{v}[({y}*width+{x})*4+3])":$"{v}[{y}*width+{x}]")
                :resource.Kind=="depth2D" ? $"float4({v}.Load(int3({x},{y},{level})),0,0,1)"
                :$"{v}.Load(int3({x},{y},{level}))";
            if(RenderShadowSampling.IsShadow(resource.Kind)){slot++;continue;}
            if(packed)text.AppendLine($"float4 _enginePackedRead{n}(int pixel){{int channels=int(uniformValues[{m+5}]);if(channels==0)channels=4;if(channels!=1&&channels!=2&&channels!=4){{_engineSampleInvalid=true;return float4(0);}}int index=pixel*channels;float4 value=float4({v}[index],0,0,0);if(channels>1)value.y={v}[index+1];if(channels>2)value.z={v}[index+2];if(channels>3)value.w={v}[index+3];return value;}}");
            if(program.NodeData.ToArray().Any(node=>node.Operation==ShaderOperation.BufferExtent&&node.Name==resource.Name))
                text.AppendLine($"float2 _engineBufferExtent_{resource.Name}(){{return float2(uniformValues[{m}],uniformValues[{m+1}]);}}");
            if(program.NodeData.ToArray().Any(node=>node.Operation==ShaderOperation.SampleBufferTexel&&node.Name==resource.Name))
            {
                string guard=finalOnly?"if(!_engineSampleFinite(texel))return float4(asfloat(2143289344));if(any(texel<0)||any(texel!=floor(texel))||texel.x>=float(width)||texel.y>=float(height)){_engineSampleInvalid=true;return float4(0);}":"if(!_engineSampleFinite(texel)||any(texel<0)||any(texel!=floor(texel))||texel.x>=float(width)||texel.y>=float(height)){_engineSampleInvalid=true;return float4(0);}";
                string valueGuard=finalOnly?"":"if(!_engineSampleFinite(value)){_engineSampleInvalid=true;return float4(0);}";
                text.AppendLine($"{validationCall}float4 _engineLoadBufferTexel_{resource.Name}(float2 texel){{int width=int(uniformValues[{m}]),height=int(uniformValues[{m+1}]);{guard}int x=int(texel.x),y=int(texel.y);float4 value={Read("x","y","0")};{valueGuard}return value;}}");
            }
            if(resource.Kind==RenderMotionSampling.Kind)
            {
                text.AppendLine($"float4 _engineSample_{resource.Name}(float2 uv,float lod){{{CoordinateGuard("float4")}if(any(uv<0)||any(uv>1))return float4(0);int2 extent=int2(_engineMotionValues[40],_engineMotionValues[41]);int2 xy=min(int2(uv*float2(extent)),extent-1);float2 center=(float2(xy)+.5)/float2(extent);return _engineMotionReproject({v}.Load(int3(xy,0)),center,depthValues.Load(int3(xy,0)));}}");
                if(program.NodeData.ToArray().Any(node=>node.Operation==ShaderOperation.SampleSurfaceIdentity&&node.Name==resource.Name))
                    text.AppendLine($"float4 _engineSurfaceIdentity_{resource.Name}(float2 uv){{{identityUvGuard}if(any(uv<0)||any(uv>1))return float4(0);int2 extent=int2(_engineMotionValues[40],_engineMotionValues[41]);int2 xy=min(int2(uv*float2(extent)),extent-1);float depth=depthValues.Load(int3(xy,0));uint id={v}.Load(int3(xy,0));if(id==0||!_engineSampleFinite(depth)||depth<0||depth>=1)return float4(0);return float4(float(id&0xffffu),float(id>>16),0,1);}}");
            }
            else if(RenderSurfaceSampling.IsSurfaceResource(resource.Kind))
            {
                string resultType=resource.Kind == RenderSurfaceSampling.SurfaceUvBufferKind?"float2":resource.Kind is RenderSurfaceSampling.NormalKind or RenderSurfaceSampling.NormalBufferKind?"float3":"float";
                string channel=resource.Kind == RenderSurfaceSampling.SurfaceUvBufferKind?"xy":resource.Kind is RenderSurfaceSampling.NormalKind or RenderSurfaceSampling.NormalBufferKind?"xyz":resource.Kind == RenderLayerSampling.DepthBufferKind?"x":"w";
                string sample=RenderSurfaceSampling.IsBufferResource(resource.Kind)?$"{v}[xy.y*width+xy.x]":$"{v}.Load(int3(xy,0))";
                text.AppendLine($"{resultType} _engineSample_{resource.Name}(float2 uv,float lod){{{CoordinateGuard(resultType)} int width=int(uniformValues[{m}]),height=int(uniformValues[{m+1}]); int2 xy=min(int2(saturate(uv)*float2(width,height)),int2(width-1,height-1));return {sample}.{channel};}}");
            }
            else if(resource.Kind is "depth2D" or RenderIdentitySampling.Kind)
            {
                string guard=finalOnly?"if(!_engineSampleFinite(uv)||!_engineSampleFinite(lod))return asfloat(2143289344);if(lod!=0){_engineSampleInvalid=true;return 0;}":"if(!_engineSampleFinite(uv)||!_engineSampleFinite(lod)||lod!=0){_engineSampleInvalid=true;return 0;}";
                text.AppendLine($"float _engineSample_{resource.Name}(float2 uv,float lod){{{guard} int width=int(uniformValues[{m}]),height=int(uniformValues[{m+1}]); int2 xy=min(int2(saturate(uv)*float2(width,height)),int2(width-1,height-1));return {v}.Load(int3(xy,0));}}");
                if(resource.Kind==RenderIdentitySampling.Kind)
                {
                    string ids="_engineIdentityIds_"+resource.Name;
                    text.AppendLine($"[[vk::binding({RenderIdentitySampling.IdentityBinding(program,resource.Name)},0)]] Texture2D<uint> {ids};");
                    string depthGuard=finalOnly?"if(!_engineSampleFinite(depth))return float4(asfloat(2143289344));if(depth<0||depth>1){_engineSampleInvalid=true;return float4(0);}":"if(!_engineSampleFinite(depth)||depth<0||depth>1){_engineSampleInvalid=true;return float4(0);}";
                    text.AppendLine($"float4 _engineSurfaceIdentity_{resource.Name}(float2 uv){{{identityUvGuard}if(any(uv<0)||any(uv>1))return float4(0);int2 extent=int2(uniformValues[{m}],uniformValues[{m+1}]);int2 xy=min(int2(uv*float2(extent)),extent-1);float depth={v}.Load(int3(xy,0));uint id={ids}.Load(int3(xy,0));{depthGuard}if(id==0||depth>=1)return float4(0);return float4(float(id&0xffffu),float(id>>16),0,1);}}");
                }
            }
            else
            {
                text.AppendLine($"float4 _engineSampleLevel{n}(float2 uv,int level){{ int width=max(1,int(uniformValues[{m}])>>level),height=max(1,int(uniformValues[{m+1}])>>level); bool repeat=uniformValues[{m+4}]!=0; uv=repeat?frac(uv):saturate(uv);float2 xy=uv*float2(width,height);");
                text.AppendLine($"if(uniformValues[{m+3}]==0){{int x=_engineSampleIndex(int(floor(xy.x)),width,repeat),y=_engineSampleIndex(int(floor(xy.y)),height,repeat);return {Read("x","y","level")};}}");
                text.AppendLine("xy-=.5;int2 origin=int2(floor(xy));float2 weight=frac(xy);int x0=_engineSampleIndex(origin.x,width,repeat),x1=_engineSampleIndex(origin.x+1,width,repeat),y0=_engineSampleIndex(origin.y,height,repeat),y1=_engineSampleIndex(origin.y+1,height,repeat);");
                text.AppendLine($"return lerp(lerp({Read("x0","y0","level")},{Read("x1","y0","level")},weight.x),lerp({Read("x0","y1","level")},{Read("x1","y1","level")},weight.x),weight.y);}}");
                string invalid=finalOnly?"return float4(asfloat(2143289344));":"_engineSampleInvalid=true;return float4(0);";
                // Three's full-size color buffer has just one level. Avoid
                // evaluating a second four-tap filter for a zero-weight mip.
                if (program.FullscreenFragment && resource.Kind == "colorBuffer")
                {
                    text.AppendLine($"float4 _engineSample_{resource.Name}(float2 uv,float lod){{if(!_engineSampleFinite(uv)||!_engineSampleFinite(lod)){{{invalid}}}return _engineSampleLevel{n}(uv,0);}}");
                    slot++;
                    continue;
                }
                text.AppendLine($"float4 _engineSample_{resource.Name}(float2 uv,float lod){{if(!_engineSampleFinite(uv)||!_engineSampleFinite(lod)){{{invalid}}}lod=clamp(lod,0,uniformValues[{m+2}]-1);if(uniformValues[{m+3}]==0)return _engineSampleLevel{n}(uv,int(floor(lod+.5))); int lo=int(floor(lod)),hi=min(lo+1,int(uniformValues[{m+2}])-1);return lerp(_engineSampleLevel{n}(uv,lo),_engineSampleLevel{n}(uv,hi),lod-lo);}}");
            }
            slot++;
        }
        text.Append(MaterialShaderAuthoring.GenericShadowHelpers(program,uniformFloats+program.Resources.Length*16+RenderViewInputs.RequiredUniformFloatCount(program)));return text.ToString();
    }
}
