using System.Numerics;
using System.Text.Json;

namespace Engine.Rendering;

/// <summary>When Forward draws a cascade map. Three.js: light.shadow.autoUpdate and light.shadow.needsUpdate.</summary>
public enum RenderShadowMapUpdate
{
    /// <summary>Draw the map every frame (the default).</summary>
    EveryFrame,
    /// <summary>Reuse the previous map while its projection, size and casters are provably unchanged. Casters with
    /// per-frame vertex animation, GPU deformation or authored vertex programs always cause a redraw.</summary>
    WhenChanged,
    /// <summary>Reuse the previous map until Revision changes or the projection or size changes. Changes to casters are
    /// not detected, as with Three.js shadow.autoUpdate = false; increase Revision to draw again (shadow.needsUpdate = true).</summary>
    Manual
}

/// <summary>One independent directional depth map and its half-open Camera ViewDepth interval. The final far endpoint is included.</summary>
public sealed record RenderShadowCascade(string Id,Matrix4x4 ViewProjection,int Size,float NearDepth,float FarDepth,float DepthBias=.001f,int PcfRadius=1)
{
    /// <summary>When Forward draws this map. EveryFrame by default; see RenderShadowMapUpdate.</summary>
    public RenderShadowMapUpdate Update {get;init;}=RenderShadowMapUpdate.EveryFrame;
    /// <summary>Manual maps are drawn again when this value changes. Must be 0 for the other update modes.</summary>
    public long Revision {get;init;}
    /// <summary>Instances are drawn into this map when their shadow layers (RenderDirectionalShadow.WithInstanceLayers,
    /// unlisted instances use 1) share a bit with this mask. Three.js: object.layers and shadow.camera.layers.</summary>
    public uint Layers {get;init;}=uint.MaxValue;
    internal bool UsesDrawOptions=>Update!=RenderShadowMapUpdate.EveryFrame||Revision!=0||Layers!=uint.MaxValue;
}

public sealed partial class RenderDirectionalShadow
{
    public const int MaximumCascades=4,CascadeParameterBytes=384;
    private readonly RenderShadowCascade[] cascades;
    public bool IsCascaded {get;}
    public int CascadeCount=>cascades.Length;
    public RenderShadowCascade[] Cascades=>cascades.ToArray();
    /// <summary>Rigid row-vector view used only for selection; ViewDepth is minus its view Z.</summary>
    public Matrix4x4 SelectionView {get;}
    public Vector4 ViewDepthPlane {get;}
    /// <summary>Total transition width is fraction times the shorter adjacent interval; both maps must cover that band.</summary>
    public float BlendFraction {get;}
    public long LogicalDepthBytes=>cascades.Sum(c=>(long)c.Size*c.Size*4);
    public int SamplingMapCount=>IsCascaded?MaximumCascades:1;
    public int MetadataBytes=>IsCascaded?CascadeParameterBytes:ParameterBytes;
    public RenderDirectionalShadow(string id,string sceneId,RenderLight light,Matrix4x4 selectionView,IReadOnlyList<RenderShadowCascade> cascades,float blendFraction=.1f,RenderShadowFilter filter=RenderShadowFilter.Nearest)
        :this(id,sceneId,Light(light).Id,light.DirectionToLight,selectionView,cascades,blendFraction,filter){}
    public RenderDirectionalShadow(string id,string sceneId,RenderLight light,ForwardCamera camera,IReadOnlyList<RenderShadowCascade> cascades,float blendFraction=.1f,RenderShadowFilter filter=RenderShadowFilter.Nearest)
        :this(id,sceneId,light,SelectionViewFor(camera),cascades,blendFraction,filter){}
    public static Matrix4x4 SelectionViewFor(ForwardCamera camera)
    {
        ArgumentNullException.ThrowIfNull(camera);
        if(!RenderMath.Finite(camera.Eye)||!RenderMath.Finite(camera.ViewDirection)||camera.ViewDirection.LengthSquared()<1e-8f)throw new RenderContractException("RENDER_SHADOW_CASCADE_VIEW");
        var forward=-Vector3.Normalize(camera.ViewDirection);var up=MathF.Abs(forward.Y)<.95f?Vector3.UnitY:Vector3.UnitX;
        return Matrix4x4.CreateLookAt(camera.Eye,camera.Eye+forward,up);
    }
    private RenderDirectionalShadow(string id,string sceneId,string lightId,Vector3 direction,Matrix4x4 selectionView,IReadOnlyList<RenderShadowCascade> maps,float blendFraction,RenderShadowFilter filter,RenderViewInstanceLayers[]? instanceLayers=null,bool comparisonSampler=false)
        :this(id,sceneId,lightId,direction,First(maps).ViewProjection,First(maps).Size,First(maps).DepthBias,First(maps).PcfRadius,filter,MaximumCascadePcfRadius)
    {
        ValidateSelectionView(selectionView);
        if(!float.IsFinite(blendFraction)||blendFraction is <0 or >.5f)throw new RenderContractException("RENDER_SHADOW_CASCADE_BLEND");
        var copy=maps.ToArray();
        if(copy.Select(c=>c.Id).Distinct(StringComparer.Ordinal).Count()!=copy.Length)throw new RenderContractException("RENDER_SHADOW_CASCADE_ID");
        for(int i=0;i<copy.Length;i++)
        {
            var map=copy[i];
            _=new RenderDirectionalShadow(map.Id,sceneId,lightId,direction,map.ViewProjection,map.Size,map.DepthBias,map.PcfRadius,filter,MaximumCascadePcfRadius);
            if(!float.IsFinite(map.NearDepth)||!float.IsFinite(map.FarDepth)||map.NearDepth<0||map.FarDepth<=map.NearDepth||i>0&&map.NearDepth!=copy[i-1].FarDepth)
                throw new RenderContractException("RENDER_SHADOW_CASCADE_SPLITS",
                    $"Cascade '{map.Id}' has near {map.NearDepth} and far {map.FarDepth}. Use finite ascending depths starting at or above zero, with each next near equal to the previous far.");
            if(!Enum.IsDefined(map.Update))throw new RenderContractException("RENDER_SHADOW_CASCADE_UPDATE",$"Cascade '{map.Id}' has an unknown update mode.");
            if(map.Revision<0||map.Revision!=0&&map.Update!=RenderShadowMapUpdate.Manual)
                throw new RenderContractException("RENDER_SHADOW_CASCADE_UPDATE",$"Cascade '{map.Id}' sets Revision {map.Revision}. Revision is a nonnegative counter for Update = Manual; leave it 0 for the other modes.");
            if(map.Layers==0)throw new RenderContractException("RENDER_SHADOW_CASCADE_LAYERS",$"Cascade '{map.Id}' has Layers 0, so it would draw no casters. Use a nonzero mask; unlisted instances use layer mask 1.");
        }
        var layers=instanceLayers??[];
        if(layers.Length>MaximumInstanceLayers)throw new RenderContractException("RENDER_SHADOW_INSTANCE_LAYERS",$"{layers.Length} instance layer entries; at most {MaximumInstanceLayers}.");
        var seen=new HashSet<uint>();
        foreach(var entry in layers)if(entry.ObjectId==0||!seen.Add(entry.ObjectId))throw new RenderContractException("RENDER_SHADOW_INSTANCE_LAYERS",$"Instance layer entries need distinct nonzero object IDs; {entry.ObjectId} is zero or repeated.");
        this.cascades=copy;IsCascaded=true;SelectionView=selectionView;ViewDepthPlane=new(-selectionView.M13,-selectionView.M23,-selectionView.M33,-selectionView.M43);BlendFraction=blendFraction;
        instanceLayerEntries=layers;
        if(comparisonSampler&&Filter!=RenderShadowFilter.Interpolated)throw new RenderContractException("RENDER_SHADOW_COMPARISON_FILTER",
            $"Shadow '{id}' selects the comparison sampler with filter {Filter}.")
            {Hint="Use RenderShadowFilter.Interpolated. The comparison sampler reads each bilinear tap of the Interpolated filter in one instruction."};
        ComparisonSampler=comparisonSampler;
        ContentSha256=ShaderTypes.Hash((UsesDrawOptions?"render-directional-shadow-cascades-v3\n":Filter==RenderShadowFilter.Nearest?"render-directional-shadow-cascades-v1\n":"render-directional-shadow-cascades-v2\n")+ToJson());
    }
    /// <summary>Most instance layer entries one cascaded shadow can carry.</summary>
    public const int MaximumInstanceLayers=1024;
    private readonly RenderViewInstanceLayers[] instanceLayerEntries=[];
    /// <summary>Shadow layer masks by instance object ID. Unlisted instances use mask 1.</summary>
    public IReadOnlyList<RenderViewInstanceLayers> InstanceLayers=>instanceLayerEntries.ToArray();
    /// <summary>A copy whose cascades draw only the instances whose layer mask shares a bit with RenderShadowCascade.Layers.
    /// Three.js: object.layers tested against the shadow camera layers. Unlisted instances use mask 1.</summary>
    public RenderDirectionalShadow WithInstanceLayers(IEnumerable<RenderViewInstanceLayers> instanceLayers)
    {
        ArgumentNullException.ThrowIfNull(instanceLayers);
        if(!IsCascaded)throw new RenderContractException("RENDER_SHADOW_INSTANCE_LAYERS","Instance layers apply to cascaded directional shadows.");
        return new(Id,SceneId,LightId,DirectionToLight,SelectionView,cascades,BlendFraction,Filter,instanceLayers.ToArray(),ComparisonSampler);
    }
    /// <summary>Read each Interpolated tap with a comparison sampler (linear filter), one instruction per bilinear tap
    /// instead of four depth reads. Three.js: sampler2DShadow with PCFShadowMap. The result matches the Interpolated
    /// filter up to the sampler's weight precision. Windows Forward only; requires RenderShadowFilter.Interpolated.</summary>
    public RenderDirectionalShadow WithComparisonSampler(bool enabled=true)
    {
        if(!IsCascaded)throw new RenderContractException("RENDER_SHADOW_COMPARISON_FILTER","The comparison sampler applies to cascaded directional shadows.");
        return new(Id,SceneId,LightId,DirectionToLight,SelectionView,cascades,BlendFraction,Filter,instanceLayerEntries,enabled);
    }
    /// <summary>True when WithComparisonSampler selected the comparison sampler.</summary>
    public bool ComparisonSampler {get;}
    /// <summary>Mask of the instance with this object ID for cascade selection.</summary>
    internal uint ShadowLayersOf(ForwardInstance instance)
    {
        uint fallback = instance.RetainedLayers ?? 1u;
        if(instanceLayerEntries.Length==0)return fallback;
        instanceLayerLookup??=instanceLayerEntries.ToDictionary(e=>e.ObjectId,e=>e.Layers);
        return instanceLayerLookup.GetValueOrDefault(instance.ObjectId,fallback);
    }
    private Dictionary<uint,uint>? instanceLayerLookup;
    /// <summary>Identity of the instance layer entries, for proving that a reused map selected the same casters.</summary>
    internal string InstanceLayersKey=>instanceLayersKey??=instanceLayerEntries.Length==0?"":ShaderTypes.Hash(string.Join(";",instanceLayerEntries.Select(e=>e.ObjectId+":"+e.Layers)));
    private string? instanceLayersKey;
    internal static void RejectForwardDrawOptions(RenderDirectionalShadow shadow,string path)
    {
        if(shadow.UsesDrawOptions)throw new RenderContractException("RENDER_SHADOW_DRAW_OPTIONS_UNSUPPORTED",
            $"Shadow '{shadow.Id}' sets cascade Update, Revision, Layers, instance layers or the comparison sampler, which {path} does not implement.")
            {Hint="Use these options with ForwardLightShadow.ProjectedDirectionalCascades on Windows Forward, or remove them for this shadow."};
    }
    /// <summary>True when a cascade uses an update mode, revision or layer mask, or instance layers are declared.
    /// Only Windows Forward implements these; other renderers reject them.</summary>
    public bool UsesDrawOptions=>IsCascaded&&(cascades.Any(c=>c.UsesDrawOptions)||instanceLayerEntries.Length>0||ComparisonSampler);
    private static RenderShadowCascade First(IReadOnlyList<RenderShadowCascade>? maps)
    {
        if(maps is null||maps.Count is <1 or >MaximumCascades||maps.Any(c=>c is null))throw new RenderContractException("RENDER_SHADOW_CASCADE_CAPACITY");
        return maps[0];
    }
    private static void ValidateSelectionView(Matrix4x4 view)
    {
        if(!RenderMath.Finite(view)||view.M14!=0||view.M24!=0||view.M34!=0||view.M44!=1||!Matrix4x4.Invert(view,out _))throw new RenderContractException("RENDER_SHADOW_CASCADE_VIEW");
        Vector3 x=new(view.M11,view.M21,view.M31),y=new(view.M12,view.M22,view.M32),z=new(view.M13,view.M23,view.M33);
        if(MathF.Abs(x.LengthSquared()-1)>1e-5f||MathF.Abs(y.LengthSquared()-1)>1e-5f||MathF.Abs(z.LengthSquared()-1)>1e-5f||MathF.Abs(Vector3.Dot(x,y))>1e-5f||MathF.Abs(Vector3.Dot(x,z))>1e-5f||MathF.Abs(Vector3.Dot(y,z))>1e-5f||Vector3.Dot(Vector3.Cross(x,y),z)<1-1e-5f)throw new RenderContractException("RENDER_SHADOW_CASCADE_VIEW");
    }
    public float BlendWidth(int boundary)
    {
        if(!IsCascaded||boundary<0||boundary>=cascades.Length-1)throw new RenderContractException("RENDER_SHADOW_CASCADE_BOUNDARY");
        return BlendFraction*MathF.Min(cascades[boundary].FarDepth-cascades[boundary].NearDepth,cascades[boundary+1].FarDepth-cascades[boundary+1].NearDepth);
    }
    /// <summary>Selection is a captured Camera contract. Moving the eye or view direction requires explicit re-fit and a value update or candidate replacement.</summary>
    public bool MatchesSelectionView(ForwardCamera camera,float tolerance=1e-5f)
    {
        ArgumentNullException.ThrowIfNull(camera);if(!IsCascaded)return true;
        if(!float.IsFinite(tolerance)||tolerance<0||!RenderMath.Finite(camera.Eye)||!RenderMath.Finite(camera.ViewDirection)||camera.ViewDirection.LengthSquared()<1e-8f)return false;
        var forward=-Vector3.Normalize(camera.ViewDirection);var expected=new Vector4(forward,-Vector3.Dot(camera.Eye,forward));
        if(!Matrix4x4.Invert(SelectionView,out var inverse))return false;
        var capturedEye=new Vector3(inverse.M41,inverse.M42,inverse.M43);
        return Vector3.DistanceSquared(camera.Eye,capturedEye)<=tolerance*tolerance&&Vector4.DistanceSquared(expected,ViewDepthPlane)<=tolerance*tolerance;
    }
    private static void Matrix(Utf8JsonWriter writer,string name,Matrix4x4 m)
    {writer.WriteStartArray(name);foreach(float v in new[]{m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44})writer.WriteNumberValue(v);writer.WriteEndArray();}
    private void WriteCascadesTo(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);writer.WriteStartObject();writer.WriteNumber("schemaVersion",UsesDrawOptions?5:Filter==RenderShadowFilter.Nearest?2:4);writer.WriteString("id",Id);writer.WriteString("sceneId",SceneId);writer.WriteString("lightId",LightId);
        writer.WriteStartArray("directionToLight");writer.WriteNumberValue(DirectionToLight.X);writer.WriteNumberValue(DirectionToLight.Y);writer.WriteNumberValue(DirectionToLight.Z);writer.WriteEndArray();
        Matrix(writer,"selectionView",SelectionView);writer.WriteNumber("blendFraction",BlendFraction);
        if(Filter==RenderShadowFilter.Interpolated)writer.WriteString("filter","Interpolated");writer.WriteStartArray("cascades");
        foreach(var map in cascades){writer.WriteStartObject();writer.WriteString("id",map.Id);Matrix(writer,"viewProjection",map.ViewProjection);writer.WriteNumber("size",map.Size);writer.WriteNumber("nearDepth",map.NearDepth);writer.WriteNumber("farDepth",map.FarDepth);writer.WriteNumber("depthBias",map.DepthBias);writer.WriteNumber("pcfRadius",map.PcfRadius);
            if(map.Update!=RenderShadowMapUpdate.EveryFrame)writer.WriteString("update",map.Update.ToString());if(map.Revision!=0)writer.WriteNumber("revision",map.Revision);if(map.Layers!=uint.MaxValue)writer.WriteNumber("layers",map.Layers);writer.WriteEndObject();}
        writer.WriteEndArray();
        if(ComparisonSampler)writer.WriteBoolean("comparisonSampler",true);if(instanceLayerEntries.Length>0){writer.WriteStartArray("instanceLayers");foreach(var entry in instanceLayerEntries){writer.WriteStartObject();writer.WriteNumber("objectId",entry.ObjectId);writer.WriteNumber("layers",entry.Layers);writer.WriteEndObject();}writer.WriteEndArray();}
        writer.WriteEndObject();
    }
    private static void Keys(JsonElement value,params string[] keys)
    {if(value.ValueKind!=JsonValueKind.Object)throw new RenderContractException("RENDER_SHADOW_JSON_SCHEMA");var names=value.EnumerateObject().Select(p=>p.Name).ToArray();if(names.Length!=keys.Length||names.Distinct(StringComparer.Ordinal).Count()!=names.Length||names.Any(n=>!keys.Contains(n,StringComparer.Ordinal)))throw new RenderContractException("RENDER_SHADOW_JSON_SCHEMA");}
    private static Matrix4x4 ReadMatrix(JsonElement value)
    {if(value.ValueKind!=JsonValueKind.Array||value.GetArrayLength()!=16)throw new RenderContractException("RENDER_SHADOW_JSON_SCHEMA");var m=value.EnumerateArray().Select(v=>v.GetSingle()).ToArray();return new(m[0],m[1],m[2],m[3],m[4],m[5],m[6],m[7],m[8],m[9],m[10],m[11],m[12],m[13],m[14],m[15]);}
    private static void OptionalKeys(JsonElement value,string[] required,params string[] optional)
    {if(value.ValueKind!=JsonValueKind.Object)throw new RenderContractException("RENDER_SHADOW_JSON_SCHEMA");var names=value.EnumerateObject().Select(p=>p.Name).ToArray();if(names.Distinct(StringComparer.Ordinal).Count()!=names.Length||required.Any(k=>!names.Contains(k,StringComparer.Ordinal))||names.Any(n=>!required.Contains(n,StringComparer.Ordinal)&&!optional.Contains(n,StringComparer.Ordinal)))throw new RenderContractException("RENDER_SHADOW_JSON_SCHEMA");}
    /// <summary>Schema 5: cascades with update modes, revisions, layer masks or instance layers. The filter is optional (Interpolated only).</summary>
    private static RenderDirectionalShadow ParseDrawOptionCascades(JsonElement root)
    {
        OptionalKeys(root,["schemaVersion","id","sceneId","lightId","directionToLight","selectionView","blendFraction","cascades"],"filter","instanceLayers","comparisonSampler");
        var filter=root.TryGetProperty("filter",out _)?ReadFilteredMode(root):RenderShadowFilter.Nearest;var d=root.GetProperty("directionToLight");var maps=root.GetProperty("cascades");
        if(d.ValueKind!=JsonValueKind.Array||d.GetArrayLength()!=3||maps.ValueKind!=JsonValueKind.Array||maps.GetArrayLength() is <1 or >MaximumCascades)throw new RenderContractException("RENDER_SHADOW_JSON_SCHEMA");
        var copy=new List<RenderShadowCascade>();
        foreach(var m in maps.EnumerateArray())
        {
            OptionalKeys(m,["id","viewProjection","size","nearDepth","farDepth","depthBias","pcfRadius"],"update","revision","layers");
            var update=RenderShadowMapUpdate.EveryFrame;
            if(m.TryGetProperty("update",out var mode)&&(mode.ValueKind!=JsonValueKind.String||!Enum.TryParse(mode.GetString(),false,out update)||!Enum.IsDefined(update)||update==RenderShadowMapUpdate.EveryFrame))throw new RenderContractException("RENDER_SHADOW_JSON_SCHEMA");
            copy.Add(new(m.GetProperty("id").GetString()??"",ReadMatrix(m.GetProperty("viewProjection")),m.GetProperty("size").GetInt32(),m.GetProperty("nearDepth").GetSingle(),m.GetProperty("farDepth").GetSingle(),m.GetProperty("depthBias").GetSingle(),m.GetProperty("pcfRadius").GetInt32())
                {Update=update,Revision=m.TryGetProperty("revision",out var revision)?revision.GetInt64():0,Layers=m.TryGetProperty("layers",out var layers)?layers.GetUInt32():uint.MaxValue});
        }
        RenderViewInstanceLayers[]? entries=null;
        if(root.TryGetProperty("instanceLayers",out var list))
        {
            if(list.ValueKind!=JsonValueKind.Array||list.GetArrayLength() is <1 or >MaximumInstanceLayers)throw new RenderContractException("RENDER_SHADOW_JSON_SCHEMA");
            entries=list.EnumerateArray().Select(e=>{Keys(e,"objectId","layers");return new RenderViewInstanceLayers(e.GetProperty("objectId").GetUInt32(),e.GetProperty("layers").GetUInt32());}).ToArray();
        }
        bool comparison=false;
        if(root.TryGetProperty("comparisonSampler",out var compare)){if(compare.ValueKind!=JsonValueKind.True)throw new RenderContractException("RENDER_SHADOW_JSON_SCHEMA");comparison=true;}
        var shadow=new RenderDirectionalShadow(root.GetProperty("id").GetString()??"",root.GetProperty("sceneId").GetString()??"",root.GetProperty("lightId").GetString()??"",new(d[0].GetSingle(),d[1].GetSingle(),d[2].GetSingle()),ReadMatrix(root.GetProperty("selectionView")),copy,root.GetProperty("blendFraction").GetSingle(),filter,entries,comparison);
        if(!shadow.UsesDrawOptions)throw new RenderContractException("RENDER_SHADOW_JSON_SCHEMA");
        return shadow;
    }
    private static RenderDirectionalShadow ParseCascades(JsonElement root,bool filtered)
    {
        if(filtered)Keys(root,"schemaVersion","id","sceneId","lightId","directionToLight","selectionView","blendFraction","filter","cascades");
        else Keys(root,"schemaVersion","id","sceneId","lightId","directionToLight","selectionView","blendFraction","cascades");
        var filter=filtered?ReadFilteredMode(root):RenderShadowFilter.Nearest;var d=root.GetProperty("directionToLight");var maps=root.GetProperty("cascades");
        if(d.ValueKind!=JsonValueKind.Array||d.GetArrayLength()!=3||maps.ValueKind!=JsonValueKind.Array||maps.GetArrayLength() is <1 or >MaximumCascades)throw new RenderContractException("RENDER_SHADOW_JSON_SCHEMA");
        var copy=new List<RenderShadowCascade>();foreach(var m in maps.EnumerateArray()){Keys(m,"id","viewProjection","size","nearDepth","farDepth","depthBias","pcfRadius");copy.Add(new(m.GetProperty("id").GetString()??"",ReadMatrix(m.GetProperty("viewProjection")),m.GetProperty("size").GetInt32(),m.GetProperty("nearDepth").GetSingle(),m.GetProperty("farDepth").GetSingle(),m.GetProperty("depthBias").GetSingle(),m.GetProperty("pcfRadius").GetInt32()));}
        return new(root.GetProperty("id").GetString()??"",root.GetProperty("sceneId").GetString()??"",root.GetProperty("lightId").GetString()??"",new(d[0].GetSingle(),d[1].GetSingle(),d[2].GetSingle()),ReadMatrix(root.GetProperty("selectionView")),copy,root.GetProperty("blendFraction").GetSingle(),filter);
    }
}
