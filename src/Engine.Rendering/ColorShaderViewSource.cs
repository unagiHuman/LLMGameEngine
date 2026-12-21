using System.Globalization;
using System.Text;

namespace Engine.Rendering;

public static partial class ColorShaderAuthoring
{
    internal static string ViewSource(ShaderProgram program,int uniformFloats)
    {
        int start=uniformFloats+program.Resources.Length*16;
        string V(int index)=>"uniformValues["+(start+index).ToString(CultureInfo.InvariantCulture)+"]";
        string Row(int row)=>"float4("+string.Join(",",Enumerable.Range(row*4,4).Select(V))+")";
        string Three(int index)=>"float3("+string.Join(",",Enumerable.Range(index,3).Select(V))+")";
        string source = """
        static bool _engineViewInvalid;
        bool _engineViewFinite(float v){return (asuint(v)&0x7f800000u)!=0x7f800000u;}
        bool _engineViewFinite(float2 v){return all((asuint(v)&0x7f800000u)!=0x7f800000u);}
        bool _engineViewFinite(float3 v){return all((asuint(v)&0x7f800000u)!=0x7f800000u);}
        bool _engineViewFinite(float4 v){return all((asuint(v)&0x7f800000u)!=0x7f800000u);}
        """+"\n"+(program.Resources.Length==0?ViewDivisionSource():"")+"""
        void _engineViewReconstruct(float2 uv,float deviceDepth,out float3 worldPosition,out float viewDepth,out float cameraDistance,out bool surfaceValid)
        {
            worldPosition=float3(0);viewDepth=0;cameraDistance=0;surfaceValid=false;
            if(!_engineViewFinite(uv)||!_engineViewFinite(deviceDepth)){_engineViewInvalid=true;return;}
            if(deviceDepth<0||deviceDepth>=1)return;
            float4 _engineViewClip=float4(uv*2-1,deviceDepth,1);
        """+"\n    float4 _engineViewWorld=_engineViewClip.x*"+Row(0)+"+_engineViewClip.y*"+Row(1)+"+_engineViewClip.z*"+Row(2)+"+_engineViewClip.w*"+Row(3)+";\n"+"""
            if(!_engineViewFinite(_engineViewWorld)||abs(_engineViewWorld.w)<1e-8)return;
            float3 _engineViewPosition=_engineViewWorld.xyz/_engineViewWorld.w;
        """+"\n    float3 _engineViewDelta=_engineViewPosition-"+Three(16)+";\n    float _engineViewDepth=dot(_engineViewDelta,"+Three(20)+");\n"+"""
            float _engineViewDistance=length(_engineViewDelta);
            if(!_engineViewFinite(_engineViewPosition)||!_engineViewFinite(_engineViewDelta)||!_engineViewFinite(_engineViewDepth)||!_engineViewFinite(_engineViewDistance))return;
            worldPosition=_engineViewPosition;viewDepth=_engineViewDepth;cameraDistance=_engineViewDistance;surfaceValid=true;
        }
        """+"\n"+(RenderViewShader.RequiresCoordinates(program)?CoordinateViewSource(start)+(RenderViewShader.RequiresDepthBounds(program)?DepthBoundsViewSource(start):"")+(program.NodeData.ToArray().Any(n=>n.Operation==ShaderOperation.ViewProjectedViewDepth)?ProjectWithDepthViewSource(start):"")+(program.NodeData.ToArray().Any(n=>n.Operation==ShaderOperation.ViewTexelSize)?"float2 _engineViewTexelSize(){return 1/float2("+V(19)+","+V(23)+");}\n":"")+(program.NodeData.ToArray().Any(n=>n.Operation==ShaderOperation.ViewDepthMonotonic)?
            "bool _engineViewDepthMonotonic(float2 uv){if(!_engineViewFinite(uv)){_engineViewInvalid=true;return false;}float2 clip=uv*2-1;float4 a=clip.x*"+Row(0)+"+clip.y*"+Row(1)+"+"+Row(3)+";float4 b="+Row(2)+";float n0=dot(a.xyz-"+Three(16)+"*a.w,"+Three(20)+");float nd=dot(b.xyz-"+Three(16)+"*b.w,"+Three(20)+");float end=a.w+b.w;float slope=nd*a.w-n0*b.w;return _engineViewFinite(a)&&_engineViewFinite(b)&&_engineViewFinite(end)&&_engineViewFinite(slope)&&abs(a.w)>1e-8&&abs(end)>1e-8&&((a.w>0)==(end>0))&&slope>0;}\n":""):"");
        if (RenderViewShader.RequiresMatrix(program))
            source += $"float4 _engineViewMatrixColumn(float column){{uint at={start}+(uint)column*4u+(column>=4?8u:0u);return float4(uniformValues[at],uniformValues[at+1],uniformValues[at+2],uniformValues[at+3]);}}\n";
        if(program.NumericChecks!=ShaderNumericChecks.FinalOutput)return source;
        return source
            .Replace("if(!_engineViewFinite(uv)||!_engineViewFinite(deviceDepth)){_engineViewInvalid=true;return;}","if(!_engineViewFinite(uv)||!_engineViewFinite(deviceDepth)){worldPosition=float3(asfloat(2143289344));viewDepth=asfloat(2143289344);cameraDistance=asfloat(2143289344);return;}",StringComparison.Ordinal)
            .Replace("if(!_engineViewFinite(position)){_engineViewInvalid=true;return;}","if(!_engineViewFinite(position)){uv=float2(asfloat(2143289344));depth=asfloat(2143289344);return;}",StringComparison.Ordinal)
            .Replace("_engineViewInvalid=true;return false;","return false;",StringComparison.Ordinal)
            .Replace("_engineViewInvalid=true;return float2(0);","return float2(asfloat(2143289344));",StringComparison.Ordinal)
            .Replace("_engineViewInvalid=true;return float3(0);","return float3(asfloat(2143289344));",StringComparison.Ordinal)
            .Replace("_engineViewInvalid=true;return float4(0);","return float4(asfloat(2143289344));",StringComparison.Ordinal);
    }

    private static string ProjectWithDepthViewSource(int start)
    {
        string V(int index)=>"uniformValues["+(start+index).ToString(CultureInfo.InvariantCulture)+"]";
        string Row(int row)=>"float4("+string.Join(",",Enumerable.Range(24+row*4,4).Select(V))+")";
        string eye="float3("+string.Join(",",Enumerable.Range(16,3).Select(V))+")";
        string forward="float3("+string.Join(",",Enumerable.Range(20,3).Select(V))+")";
        return """
        void _engineViewProjectWithDepth(float3 position,out float2 uv,out float depth,out float viewDepth,out bool valid)
        {
            uv=float2(0);depth=0;viewDepth=0;valid=false;
            if(!_engineViewFinite(position)){_engineViewInvalid=true;return;}
        """+"\n    float4 clip=position.x*"+Row(0)+"+position.y*"+Row(1)+"+position.z*"+Row(2)+"+"+Row(3)+";\n"+
            "    float forwardDepth=dot(position-"+eye+","+forward+");\n"+"""
            if(!_engineViewFinite(clip)||!_engineViewFinite(forwardDepth)||forwardDepth<0||clip.w<1e-8)return;
            float3 ndc=clip.xyz/clip.w;float2 projected=ndc.xy*.5+.5;
            if(!_engineViewFinite(ndc)||!_engineViewFinite(projected)||any(projected<0)||any(projected>1)||ndc.z<0||ndc.z>=1)return;
            uv=projected;depth=ndc.z;viewDepth=forwardDepth;valid=true;
        }
        """+"\n";
    }

    private static string CoordinateViewSource(int start)
    {
        string V(int index)=>"uniformValues["+(start+index).ToString(CultureInfo.InvariantCulture)+"]";
        string Row(int row)=>"float4("+string.Join(",",Enumerable.Range(24+row*4,4).Select(V))+")";
        string eye="float3("+string.Join(",",Enumerable.Range(16,3).Select(V))+")";
        string forward="float3("+string.Join(",",Enumerable.Range(20,3).Select(V))+")";
        return """
        float3 _engineViewWorldPosition(float2 uv,float depth){float3 position;float viewDepth,distance;bool valid;_engineViewReconstruct(uv,depth,position,viewDepth,distance,valid);return position;}
        float _engineViewDepth(float2 uv,float depth){float3 position;float viewDepth,distance;bool valid;_engineViewReconstruct(uv,depth,position,viewDepth,distance,valid);return viewDepth;}
        float _engineViewDistance(float2 uv,float depth){float3 position;float viewDepth,distance;bool valid;_engineViewReconstruct(uv,depth,position,viewDepth,distance,valid);return distance;}
        bool _engineViewValid(float2 uv,float depth){float3 position;float viewDepth,distance;bool valid;_engineViewReconstruct(uv,depth,position,viewDepth,distance,valid);return valid;}
        void _engineViewProject(float3 position,out float2 uv,out float depth,out bool valid)
        {
            uv=float2(0);depth=0;valid=false;
            if(!_engineViewFinite(position)){_engineViewInvalid=true;return;}
        """+"\n    float4 clip=position.x*"+Row(0)+"+position.y*"+Row(1)+"+position.z*"+Row(2)+"+"+Row(3)+";\n"+
            "    float forwardDepth=dot(position-"+eye+","+forward+");\n"+"""
            if(!_engineViewFinite(clip)||!_engineViewFinite(forwardDepth)||forwardDepth<0||clip.w<1e-8)return;
            float3 ndc=clip.xyz/clip.w;float2 projected=ndc.xy*.5+.5;
            if(!_engineViewFinite(ndc)||!_engineViewFinite(projected)||any(projected<0)||any(projected>1)||ndc.z<0||ndc.z>=1)return;
            uv=projected;depth=ndc.z;valid=true;
        }
        float2 _engineViewProjectedUv(float3 position){float2 uv;float depth;bool valid;_engineViewProject(position,uv,depth,valid);return uv;}
        float _engineViewProjectedDepth(float3 position){float2 uv;float depth;bool valid;_engineViewProject(position,uv,depth,valid);return depth;}
        bool _engineViewProjectedValid(float3 position){float2 uv;float depth;bool valid;_engineViewProject(position,uv,depth,valid);return valid;}
        """+"\nfloat3 _engineViewEye(){return "+eye+";}\n"+
            "float2 _engineViewTexelUv(float2 uv){if(!_engineViewFinite(uv)){_engineViewInvalid=true;return float2(0);}float2 extent=float2("+V(19)+","+V(23)+");float2 pixel=min(floor(saturate(uv)*extent),extent-1);return (pixel+.5)/extent;}\n"+
            "float3 _engineViewIncidentDirection(float3 position){if(!_engineViewFinite(position)){_engineViewInvalid=true;return float3(0);}if("+V(40)+"!=0)return "+forward+";float3 delta=position-"+eye+";float squared=dot(delta,delta);if(!_engineViewFinite(delta)||!_engineViewFinite(squared)||squared<1e-16)return float3(0);float3 direction=delta/sqrt(squared);return _engineViewFinite(direction)?direction:float3(0);}\n";
    }

    private static string ViewDivisionSource()
    {
        var text=new StringBuilder();
        for(int components=1;components<=4;components++)
        {
            string type=components==1?"float":"float"+components;
            string zero=components==1?"((asuint(b)&0x7fffffffu)==0)":"any((asuint(b)&0x7fffffffu)==0)";
            text.AppendLine($"{type} _engineViewDivide({type} a,{type} b){{if(!_engineViewFinite(a)||!_engineViewFinite(b)||{zero}){{_engineViewInvalid=true;return {type}(0);}}{type} q=a/b;if(!_engineViewFinite(q)){{_engineViewInvalid=true;return {type}(0);}}return q;}}");
        }
        return text.ToString();
    }

    internal static bool CanMapDisplayDepth(ShaderProgram program) => program.UsesGlslPostView
        && program.ColorOutputEncoding == ColorOutputEncoding.DisplaySrgb && RenderViewInputs.RequiresImplicitDepth(program);

    // A display post with explicit resources and no implicit depth can reuse slot zero.
    // Its tensor path remains available to diagnostics and to arbitrary pass chains.
    internal const uint DisplaySceneMode = 19;
    internal const string DisplaySceneBinding = "[[vk::binding(0,0)]] Texture2D<float4> displayScene;";
    internal const string SceneColorResource = "glslSceneColor";

    internal static bool CanSampleDisplayScene(ShaderProgram program) => program.UsesGlslPostView
        && !program.FullscreenFragment && program.ColorOutputEncoding == ColorOutputEncoding.DisplaySrgb
        && !RenderViewInputs.RequiresImplicitDepth(program)
        && !program.Parameters.Any(p => p.Kind == "input" && p.Name is "depth" or "color" or "auxColor")
        && program.Resources.Any(r => r.Name == SceneColorResource && r.Kind == "colorBuffer")
        && !program.Resources.Any(r => r.Kind is RenderMotionSampling.Kind or RenderIdentitySampling.Kind);

    // Reconstruct the *display* texel before the author's own filter, including the
    // clamp and float32 interpolation order of direct-frame.slang. Hardware linear
    // filtering has different subtexel rounding at high-contrast boundaries.
    private const string SceneImageSource = DisplaySceneBinding + "\n" + """
        static bool _engineSceneImage;
        float4 _engineDisplayTexel(int2 xy, int2 extent)
        {
            uint w,h;
            displayScene.GetDimensions(w,h);
            int2 last=int2(w,h)-1;
            float2 q=clamp((float2(xy)+.5)*float2(w,h)/float2(extent)-.5,float2(0),float2(last));
            int2 a=int2(floor(q)),b=min(a+1,last);
            float2 f=frac(q);
            float4 v=lerp(lerp(displayScene.Load(int3(a,0)),displayScene.Load(int3(b.x,a.y,0)),f.x),
                          lerp(displayScene.Load(int3(a.x,b.y,0)),displayScene.Load(int3(b,0)),f.x),f.y);
            return all((asuint(v)&uint4(0x7f800000u))!=uint4(0x7f800000u)) ? v : float4(asfloat(0x7fc00000u));
        }
        """;

    private static string WrapView(ShaderProgram program,ShaderBuildResult generated,string args,int uniformFloats,bool sampled,bool scalarBuffers,bool legacyDisplayDepth,bool sceneImage)
    {
        // Keep the generated function first: adding View support must not shift its source-map lines.
        string output=sampled?"[[vk::binding(2,0)]] RWStructuredBuffer<uint> outputValues;":"[[vk::binding(2,0)]] RWStructuredBuffer<float> outputValues;";
        bool guarded=sampled||program.UsesTranscendentalExpressions||program.RequiresGraphFunctionChecks;
        string store=program.UsesThreeGpuMath ? (sampled
            ? "    uint4 bits=asuint(result);\n    outputValues[index]=bits.x;outputValues[index+1]=bits.y;outputValues[index+2]=bits.z;outputValues[index+3]=bits.w;\n"
            : "    outputValues[index]=result.x;outputValues[index+1]=result.y;outputValues[index+2]=result.z;outputValues[index+3]=result.w;\n") : sampled
            ?"    uint4 bits=(_engineViewInvalid||_engineSampleInvalid||!_engineViewFinite(result))?uint4(0x7fc00000u):asuint(result);\n    outputValues[index]=bits.x;outputValues[index+1]=bits.y;outputValues[index+2]=bits.z;outputValues[index+3]=bits.w;\n"
            :guarded?"    float4 checkedResult=(_engineViewInvalid||_engineSampleInvalid||!_engineViewFinite(result))?asfloat(uint4(0x7fc00000u)):result;outputValues[index]=checkedResult.x;outputValues[index+1]=checkedResult.y;outputValues[index+2]=checkedResult.z;outputValues[index+3]=checkedResult.w;\n":"    float4 checkedResult=(_engineViewInvalid||!_engineViewFinite(result))?asfloat(uint4(0x7fc00000u)):result;\n    outputValues[index]=checkedResult.x;outputValues[index+1]=checkedResult.y;outputValues[index+2]=checkedResult.z;outputValues[index+3]=checkedResult.w;\n";
        string source = generated.GeneratedSource+"\n"+"""
        [[vk::binding(0,0)]] Texture2D<float> depthValues;
        [[vk::binding(1,0)]] StructuredBuffer<float> inputValues;
        """+"\n"+output+"\n"+"""
        [[vk::binding(3,0)]] StructuredBuffer<float> uniformValues;
        [[vk::binding(4,0)]] StructuredBuffer<float> auxValues;
        """+"\n"+ UniformIndexSource.Helpers(program) + (guarded?SamplingSource(program,uniformFloats,forceGuard:program.UsesTranscendentalExpressions||program.RequiresGraphFunctionChecks,scalarBuffers:scalarBuffers,packedBuffers:ComputeShaderAuthoring.UsesPackedBuffers(generated.Manifest!.BindingAbi),sceneImage:sceneImage):"")+ViewSource(program,uniformFloats)+"""
        struct Parameters { uint width,height,outWidth,outHeight; uint mode,uiCount,pad0,pad1; float threshold,intensity,exposure,contrast; float saturation,pad2,pad3,pad4; };
        [[vk::push_constant]] ConstantBuffer<Parameters> p;

        """ + (program.FullscreenFragment ? ColorShaderAuthoring.FragmentEntry : """
        [shader("compute")]
        [numthreads(8,8,1)]
        void authoredMain(uint3 tid:SV_DispatchThreadID)
        {
            if(tid.x>=p.outWidth||tid.y>=p.outHeight)return;
        """) + """

            uint index=(tid.y*p.outWidth+tid.x)*4;
            float4 color=float4(inputValues[index],inputValues[index+1],inputValues[index+2],inputValues[index+3]);
            float4 auxColor=float4(auxValues[index],auxValues[index+1],auxValues[index+2],auxValues[index+3]);
            float depth=depthValues.Load(int3(tid.xy,0));
            float2 uv=(float2(tid.xy)+.5)/float2(p.outWidth,p.outHeight);
            _engineViewInvalid=false;
            float3 worldPosition;float viewDepth,cameraDistance;bool surfaceValid;
            _engineViewReconstruct(uv,depth,worldPosition,viewDepth,cameraDistance,surfaceValid);
        """+"\n"+(guarded?"    _engineSampleInvalid=false;\n":"")+"    float4 result="+program.EntryPoint+"("+args+");\n"+store+"}\n";
        if (!program.UsesGlslPostView) return source;
        if (RenderViewInputs.RequiresImplicitDepth(program))
        {
            if (legacyDisplayDepth || !CanMapDisplayDepth(program)) return source;
            return source.Replace("    float depth=depthValues.Load(int3(tid.xy,0));", "", StringComparison.Ordinal)
                .Replace("    _engineViewInvalid=false;", """
                    _engineViewInvalid=false;
                    uint depthWidth,depthHeight;
                    depthValues.GetDimensions(depthWidth,depthHeight);
                    uint2 depthExtent=uint2(depthWidth,depthHeight);
                    uint2 depthPixel=all(depthExtent==uint2(p.outWidth,p.outHeight)) ? tid.xy : min(uint2(uv*float2(depthExtent)),depthExtent-1);
                    float2 depthUv=all(depthExtent==uint2(p.outWidth,p.outHeight)) ? uv : (float2(depthPixel)+.5)/float2(depthExtent);
                    float depth=depthValues.Load(int3(depthPixel,0));
                """, StringComparison.Ordinal)
                .Replace("_engineViewReconstruct(uv,depth,worldPosition,viewDepth,cameraDistance,surfaceValid);",
                    "_engineViewReconstruct(depthUv,depth,worldPosition,viewDepth,cameraDistance,surfaceValid);", StringComparison.Ordinal);
        }
        source = source.Replace("    float3 worldPosition;float viewDepth,cameraDistance;bool surfaceValid;", "", StringComparison.Ordinal)
            .Replace("    _engineViewReconstruct(uv,depth,worldPosition,viewDepth,cameraDistance,surfaceValid);", "", StringComparison.Ordinal);
        if (sceneImage)
            source = source.Replace("[[vk::binding(0,0)]] Texture2D<float> depthValues;", SceneImageSource, StringComparison.Ordinal)
                .Replace("    _engineViewInvalid=false;", $"    _engineSceneImage=p.mode=={DisplaySceneMode};\n    _engineViewInvalid=false;", StringComparison.Ordinal);
        return program.Parameters.Any(parameter => parameter is { Kind: "input", Name: "depth" }) ? source
            : source.Replace("    float depth=depthValues.Load(int3(tid.xy,0));", "", StringComparison.Ordinal);
    }
}
