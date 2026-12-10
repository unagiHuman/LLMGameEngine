using System.Numerics;

namespace Engine.Rendering;

public sealed record MaterialSourceMapEntry(ShaderStage Stage,int GeneratedLineStart,int GeneratedLineEnd,int? NodeId,ShaderSourceSpan Source);

/// <summary>Opaque GGX material inputs. Sampling and lighting are explicit fixed wrapper operations in this ABI.</summary>
public static partial class MaterialShaderAuthoring
{
    public const string BindingAbi="engine-opaque-material-v1";
    public const string SurfaceBindingAbi="engine-opaque-surface-v2";
    public const string ResourceSurfaceBindingAbi="engine-opaque-surface-resources-v4";
    public static string AbiFor(ShaderProgram fragment)=>UsesDeviceAbi(fragment)?DeviceBindingAbi:IsStraightAlpha(fragment)?StraightAlphaSurfaceBindingAbi:IsMasked(fragment)?MaskedSurfaceBindingAbi:IsTemporal(fragment)?PremultipliedTemporalBindingAbi:IsPremultiplied(fragment)?PremultipliedSurfaceBindingAbi:fragment.SurfaceOutputs is null?BindingAbi:FieldResources(fragment).Length>0?FieldSurfaceBindingAbi:RenderShadowSampling.RequiresCascades(fragment)?CascadeShadowSurfaceBindingAbi:RenderShadowSampling.RequiresShadow(fragment)?ShadowSurfaceBindingAbi:fragment.Resources.Any(r=>r.Kind is "sceneLights" or "textureCube")?ResourceSurfaceBindingAbi:IsBound(fragment)?BoundSurfaceBindingAbi:SurfaceBindingAbi;
    public static ShaderProgram Fragment(string preset="surface")
    {
        if(preset is "surface-default" or "surface-glow" or "surface-invalid")return SurfaceFragment(preset);
        if(preset is not("surface" or "warm"))throw new RenderContractException("MATERIAL_PRESET");
        var b=new ShaderGraphBuilder();var sampled=b.Input<ShaderFloat4>("sampled",ShaderSemantic.LinearColor);var factor=b.Uniform<ShaderFloat4>("factor",ShaderSemantic.LinearColor);
        var color=b.Multiply(sampled,factor);if(preset=="warm")color=b.Multiply(color,b.Constant(new Vector4(1,.65f,.35f,1)));
        return b.Build("engineMaterial",color,ShaderStage.Fragment);
    }
    public static ShaderProgram Vertex(string preset="identity")
    {
        if(preset is not("identity" or "stretch"))throw new RenderContractException("MATERIAL_VERTEX_PRESET");
        var b=new ShaderGraphBuilder();var position=b.Input<ShaderFloat3>("position");
        if(preset=="stretch")position=b.Multiply(position,b.Constant(new Vector3(.75f,1.2f,1)));
        return b.Build("engineVertex",b.Compose(position,b.Constant(1f)),ShaderStage.Vertex);
    }
    public static void Validate(ShaderProgram fragment,ShaderProgram vertex)
        =>ValidateMaterial(fragment,vertex,checkLink:true);

    internal static void ValidateFragment(ShaderProgram fragment)
        =>ValidateMaterial(fragment,Vertex(),checkLink:false);

    private static void ValidateMaterial(ShaderProgram fragment,ShaderProgram vertex,bool checkLink)
    {
        if(fragment.SurfaceOutputs is not null){ValidateSurface(fragment,vertex,checkLink);return;}
        if(checkLink)ValidateGlslVertexMaterial(fragment,vertex);
        if (fragment.Resources.Length != 0 || vertex.Resources.Length != 0) throw new RenderContractException("MATERIAL_RESOURCE_UNSUPPORTED");
        if(fragment.Stage!=ShaderStage.Fragment||vertex.Stage!=ShaderStage.Vertex||fragment.EntryPoint!="engineMaterial"||vertex.EntryPoint!="engineVertex"||fragment.OutputSemantic!=ShaderSemantic.LinearColor||vertex.OutputSemantic!=ShaderSemantic.None||vertex.SurfaceOutputs is not null)throw new RenderContractException("MATERIAL_SHADER_CONTRACT");
        foreach(var p in fragment.Parameters)
            if(p.Name switch{"sampled"=>p.Kind!="input"||p.Type!=ShaderValueType.Float4||p.Semantic!=ShaderSemantic.LinearColor,"factor"=>p.Kind!="uniform"||p.Type!=ShaderValueType.Float4||p.Semantic!=ShaderSemantic.LinearColor,"uv"=>p.Kind!="input"||p.Type!=ShaderValueType.Float2||p.Semantic!=ShaderSemantic.None,_=>!IsGlslVaryingInput(fragment,p)&&!MaterialAttributeInputs.ColorParameter(p, MaterialAttributeInputs.FragmentColor)})throw new RenderContractException("MATERIAL_SHADER_PARAMETER");
        ValidateVertexParameters(fragment,vertex);
    }
    private static void ValidateVertexParameters(ShaderProgram fragment,ShaderProgram vertex)
    {
        MaterialAttributeInputs.Validate(vertex, fragment);
        foreach(var p in vertex.Parameters)
        {
            if (MaterialAttributeInputs.TryAttribute(p, out _) || MaterialAttributeInputs.ColorParameter(p, MaterialAttributeInputs.VertexColor))
                continue;
            if (vertex.HasGlslVertex && (ThreeVertexInputs.Argument(p) is not null || ThreeVertexInputs.CameraArgument(p) is not null))
                continue;
            if(p.Kind=="input"&&p.Semantic==ShaderSemantic.None&&
               (p.Name is "position" or "normal"&&p.Type==ShaderValueType.Float3||p.Name=="uv"&&p.Type==ShaderValueType.Float2))continue;
            if(p.Kind=="uniform")
            {
                if(p.Name is "position" or "normal" or "uv")throw new RenderContractException("MATERIAL_VERTEX_PARAMETER",$"{p.Name} is a mesh input, not a uniform.");
                if(fragment.Resources.Any(r=>r.Name==p.Name))throw new RenderContractException("MATERIAL_VERTEX_PARAMETER",$"Uniform {p.Name} conflicts with a fragment resource.");
                var other=fragment.Parameters.FirstOrDefault(f=>f.Name==p.Name);
                if(other is not null&&(other.Kind!="uniform"||other.Type!=p.Type||other.Semantic!=p.Semantic))throw new RenderContractException("MATERIAL_VERTEX_PARAMETER",$"Uniform {p.Name} conflicts with the fragment input.");
                if(other is not null||fragment.SurfaceOutputs is not null&&!SurfaceReserved.Contains(p.Name)&&!p.Name.StartsWith("_engine",StringComparison.Ordinal)&&!FixedMaterialInputs.Contains(p.Name))continue;
            }
            throw new RenderContractException("MATERIAL_VERTEX_PARAMETER",$"Vertex parameter {p.Name} must be a mesh input or a matching material uniform.");
        }
    }
    private static string VertexArgument(ShaderProgram fragment,ShaderProgram vertex,ShaderParameter p)=>p.Name switch
    {
        "position" when p.Kind=="input"=>"i.position",
        "normal" when p.Kind=="input"=>"i.normal",
        "uv" when p.Kind=="input"=>"i.uv",
        "factor"=>"i.color",
        "metallic"=>"i.material.x",
        "roughness"=>"i.material.y",
        _ when MaterialAttributeInputs.TryAttribute(p, out _) || MaterialAttributeInputs.ColorParameter(p, MaterialAttributeInputs.VertexColor)
            => MaterialAttributeInputs.Argument(vertex, fragment, p),
        _=>ThreeVertexInputs.Argument(p)??ThreeVertexInputs.CameraArgument(p)??BoundArgument(fragment,p,vertex)
    };
    public static MaterialSourceMapEntry[] SourceMap(ShaderProgram fragment,ShaderProgram vertex)
    {
        Validate(fragment,vertex);var fs=ShaderCompiler.GenerateMaterialFragment(fragment,vertex,AbiFor(fragment,vertex));var vs=ShaderCompiler.GenerateMaterialVertex(fragment,vertex,AbiFor(fragment,vertex));
        int offset=fs.GeneratedSource.Count(c=>c=='\n');
        return fs.SourceMap.Select(m=>new MaterialSourceMapEntry(ShaderStage.Fragment,m.GeneratedLineStart,m.GeneratedLineEnd,m.NodeId,m.Source))
            .Concat(vs.SourceMap.Select(m=>new MaterialSourceMapEntry(ShaderStage.Vertex,m.GeneratedLineStart+offset,m.GeneratedLineEnd+offset,m.NodeId,m.Source))).ToArray();
    }
    public static string Wrap(ShaderProgram fragment,ShaderProgram vertex,string fixedForwardSource,string? fixedHdrSource=null)
    {
        if(fragment.SurfaceOutputs is not null)return WrapSurface(fragment,vertex,fixedForwardSource,fixedHdrSource);
        Validate(fragment,vertex);var fs=ShaderCompiler.Generate(fragment,bindingAbi:BindingAbi);var vs=ShaderCompiler.GenerateMaterialVertex(fragment,vertex,BindingAbi);
        if(!fs.Success||!vs.Success)throw new RenderContractException("MATERIAL_SHADER_GENERATION");
        const string vertexExpression="float4 world=i.position.x*i.m0+i.position.y*i.m1+i.position.z*i.m2+i.m3;";
        const string baseExpression="decodeSrgb(baseMap.Sample(baseSampler,i.uv).rgb)*i.color.rgb";
        if(fixedForwardSource.Split(vertexExpression).Length!=3||fixedForwardSource.Split(baseExpression).Length!=2)throw new RenderContractException("MATERIAL_WRAPPER_SOURCE");
        string fragmentArguments=string.Join(",",fragment.Parameters.Select(p=>p.Name switch{"sampled"=>"engineSampleMaterial(i.uv,i.material.z,i.material.w)","factor"=>"i.color",MaterialAttributeInputs.FragmentColor=>"i.engineVertexColor",_=>GlslVaryingArgument(fragment,p)??"i.uv"}));
        string vertexArguments=string.Join(",",vertex.Parameters.Select(p=>VertexArgument(fragment,vertex,p)));
        string Scope(string source,ShaderProgram program,string prefix)
        {source=source.Replace("_engineEncodeSrgb","_engine"+prefix+"EncodeSrgb");foreach(var function in program.NativeFunctions)source=System.Text.RegularExpressions.Regex.Replace(source,"\\b"+System.Text.RegularExpressions.Regex.Escape(function.Name)+"\\b","_engine"+prefix+"Native_"+function.Name);return source;}
        string vertexCall=vertex.VertexNormalNodeId is null?"float4 local=engineVertex("+vertexArguments+");":"_engineVertexResult _engineVertex=engineVertex("+vertexArguments+");float4 local=_engineVertex.position;";
        string fixedSource=fixedForwardSource.Replace(vertexExpression,GlslVertexLocal(vertex,vertexCall)+"float4 world=local.x*i.m0+local.y*i.m1+local.z*i.m2+local.w*i.m3;");
        if(vertex.VertexNormalNodeId is not null)fixedSource=fixedSource.Replace("i.normal.x*i.n0.xyz+i.normal.y*i.n1.xyz+i.normal.z*i.n2.xyz","_engineVertex.normal.x*i.n0.xyz+_engineVertex.normal.y*i.n1.xyz+_engineVertex.normal.z*i.n2.xyz");
        if(vertex.HasGlslVertex)
        {
            fixedSource=GlslVertexForwardSource(fixedSource.Replace("\r\n","\n"),fragment,vertex);
            fixedSource=GlslVertexFragmentBody(fixedSource,"fragmentMain",vertex);
        }
        fixedSource = MaterialAttributeInputs.VertexSource(fixedSource, vertex, fragment);
        string source=Scope(fs.GeneratedSource,fragment,"Fragment")+ScopeGlslVertexFunctions(Scope(vs.GeneratedSource,vertex,"Vertex"),vertex,fs.GeneratedSource)+fixedSource
            .Replace(baseExpression,"engineMaterial("+fragmentArguments+").rgb");
        // Explicit float interpolation keeps color-space and precision semantics inspectable; sampler hardware weight quantization is not the authoring contract.
        string sampling="""
        int2 engineAddressTexel(int2 p,int2 size,bool repeat)
        { return repeat ? ((p%size)+size)%size : clamp(p,int2(0),size-1); }
        float4 engineSampleLevel(float2 uv,int level,bool linear,bool repeat)
        {
            uint w,h,count;baseMap.GetDimensions(level,w,h,count);int2 size=int2(w,h);
            uv=repeat?frac(uv):saturate(uv);
            if(!linear)return baseMap.Load(int3(engineAddressTexel(int2(floor(uv*float2(size))),size,repeat),level));
            float2 p=uv*float2(size)-.5;int2 low=int2(floor(p));float2 f=frac(p);
            float4 a=baseMap.Load(int3(engineAddressTexel(low,size,repeat),level));
            float4 b=baseMap.Load(int3(engineAddressTexel(low+int2(1,0),size,repeat),level));
            float4 c=baseMap.Load(int3(engineAddressTexel(low+int2(0,1),size,repeat),level));
            float4 d=baseMap.Load(int3(engineAddressTexel(low+int2(1,1),size,repeat),level));
            return lerp(lerp(a,b,f.x),lerp(c,d,f.x),f.y);
        }
        float4 engineSampleMaterial(float2 uv,float filter,float address)
        {
            uint w,h,count;baseMap.GetDimensions(0,w,h,count);
            float2 dx=ddx(uv*float2(w,h)),dy=ddy(uv*float2(w,h));
            float lod=clamp(log2(max(max(length(dx),length(dy)),1e-20)),0,float(count-1));
            bool linear=filter>0,repeat=address>0;
            if(!linear)return engineSampleLevel(uv,int(floor(lod+.5)),false,repeat);
            int low=int(floor(lod));return lerp(engineSampleLevel(uv,low,true,repeat),engineSampleLevel(uv,min(low+1,int(count-1)),true,repeat),frac(lod));
        }
        """+"\n";
        const string insertion="[shader(\"fragment\")]\nFragmentOutput fragmentMain";
        string normalized=source.Replace("\r\n","\n");if(normalized.Split(insertion).Length!=2)throw new RenderContractException("MATERIAL_WRAPPER_SOURCE");
        source=normalized.Replace(insertion,sampling+insertion);
        if(fixedHdrSource is not null)
        {
            const string include="#include \"../w66-forward/forward.slang\"";
            if(fixedHdrSource.Split(include).Length!=2||fixedHdrSource.Split(baseExpression).Length!=2)throw new RenderContractException("MATERIAL_WRAPPER_SOURCE");
            string hdr=fixedHdrSource.Replace(include,"").Replace(baseExpression,"engineMaterial("+fragmentArguments+").rgb");
            source+=vertex.HasGlslVertex?GlslVertexFragmentBody(hdr.Replace("\r\n","\n"),"fragmentHdrMain",vertex):hdr;
        }
        return source;
    }
    public static string AbiFor(ShaderProgram fragment,ShaderProgram vertex)
    {
        var abi=AbiFor(fragment);
        if(abi!=SurfaceBindingAbi)return abi;
        if(vertex.UsesGlslVertexFields)return FieldSurfaceBindingAbi;
        return IsBound(fragment,vertex)?BoundSurfaceBindingAbi:abi;
    }
}
