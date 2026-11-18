namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    public const string MaskedSurfaceBindingAbi="engine-masked-surface-v1";
    public const float MaskedSurfaceCutoff=.5f;
    private const string MaskedPrefix="engineMasked_";
    /// <summary>Explicit binary cutout Surface: BaseColor.w is finite coverage in [0,1].
    /// Coverage below .5 is discarded after numeric validation; surviving RGB is not premultiplied.
    /// The marker stays in owned IR without changing its schema or existing Surface outputs.</summary>
    public static string MaskedEntryPoint(string entry)
    {if(!ShaderTypes.Identifier(entry))throw new RenderContractException("MATERIAL_MASKED_ENTRY");return MaskedPrefix+entry;}
    internal static bool IsMaskedEntry(string entry)=>entry.StartsWith(MaskedPrefix,StringComparison.Ordinal);
    public static bool IsMasked(ShaderProgram program)=>program.SurfaceOutputs is not null&&IsMaskedEntry(program.EntryPoint);
    public static bool CastsMaskedShadow(ShaderProgram program)=>IsMasked(program)&&program.EntryPoint.StartsWith(MaskedPrefix+"shadowCaster_",StringComparison.Ordinal);
    public static string MaskedShadowEntryPoint(string entry)=>MaskedEntryPoint("shadowCaster_"+entry);

    /// <summary>Opt-in caster projection of the exact Surface evaluation. Existing vertex-only packages retain their bytes.
    /// The explicit surfaceObserver is the primary raster eye in both color and shadow, never the light eye.
    /// Other view-dependent inputs and lighting/field resources remain excluded.</summary>
    public static string WrapMaskedShadow(string source,ShaderProgram fragment)
    {
        if(!IsMasked(fragment)||fragment.Resources.Any(r=>r.Kind!="texture2D")
            ||fragment.Parameters.Any(p=>p.Kind=="input"&&p.Name is not("uv" or "sampled" or "worldPosition" or "worldNormal" or "surfaceObserver")))
            throw new RenderContractException("MATERIAL_MASKED_SHADOW_INPUTS");
        int entry=source.IndexOf("FragmentOutput fragmentMain(",StringComparison.Ordinal);
        int start=entry<0?-1:source.IndexOf("_engineSurfaceInvalid=false;",entry,StringComparison.Ordinal);
        int end=start<0?-1:source.IndexOf("if(!_engineSurfaceValid(_engineAuthoredSurface))",start,StringComparison.Ordinal);
        if(start<0||end<0)throw new RenderContractException("MATERIAL_MASKED_SHADOW_SOURCE");
        return source+"\n[shader(\"vertex\")] VertexOutput maskedShadowMain(VertexInput i){VertexOutput o=vertexMain(i);o.position=transformRows(float4(o.world,1),frame.lightRows);return o;}\n"
            +"[shader(\"fragment\")] void maskedShadowFragmentMain(VertexOutput i){"+source[start..end]
            +"if(!_engineSurfaceValid(_engineAuthoredSurface)||_engineAuthoredSurface.baseColor.w<.5)discard;}\n";
    }
}
