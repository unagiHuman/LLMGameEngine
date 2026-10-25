using System.Numerics;
namespace Engine.Rendering;

/// <summary>Explicit unit-height grass deformation. One 64Hz clock drives the retained GPU vertex
/// program; instance transforms remain root placement only. Opaque StandardHalf GBuffer, no Motion/history.</summary>
public static class RenderGrassWind
{
    public const string VertexAbiSuffix=":gpu-grass-v1";
    public static string MaterialEntryPoint(string entry)=>MaterialShaderAuthoring.MaskedShadowEntryPoint("gpuGrass_"+entry);
    public static bool IsMaterial(ShaderProgram p)=>MaterialShaderAuthoring.CastsMaskedShadow(p)&&p.EntryPoint.StartsWith("engineMasked_shadowCaster_gpuGrass_",StringComparison.Ordinal);
    public static float Seconds(long tick){if(tick<0)throw new RenderContractException("GRASS_WIND_CLOCK");return (tick%16384)/64f;}
    public static void Validate(ForwardScene scene)
    {
        if(scene.GpuGrassWindTick is null){if(scene.GpuGrassPopulation is not null||scene.Instances.Any(i=>i.GpuGrassWind))throw new RenderContractException("GRASS_WIND_OPT_IN");return;}
        _=Seconds(scene.GpuGrassWindTick.Value);
        scene.GpuGrassPopulation?.Validate(scene);
        if(scene.LodCrossfadeEnabled||scene.Meshes.Any(m=>m.FixedTopologyMotion)||scene.Materials.Any(m=>m.Blend!=ForwardMaterialBlend.Opaque))throw new RenderContractException("GRASS_WIND_SCOPE");
        foreach(var i in scene.Instances.Where(i=>i.GpuGrassWind)){
            if(i.MeshIndex<0||i.MeshIndex>=scene.Meshes.Length)throw new RenderContractException("INSTANCE_INVALID", $"instance={i.SourceEntityId}; objectId={i.ObjectId}; reason=meshIndex={i.MeshIndex}, allowed=0..{scene.Meshes.Length-1}");
            if(i.World.M14!=0||i.World.M24!=0||i.World.M34!=0||i.World.M44!=1||scene.Meshes[i.MeshIndex].Vertices.Any(v=>v.Position.Y<0||v.Position.Y>1||MathF.Abs(v.Position.X)>.65f||MathF.Abs(v.Position.Z)>.65f))throw new RenderContractException("GRASS_WIND_MESH");
            // Unreferenced corner vertices explicitly retain the entire bending envelope for CPU bounds/caster validation.
            var vertices=scene.Meshes[i.MeshIndex].Vertices;
            if(!new[]{new Vector3(-.65f,0,-.65f),new Vector3(.65f,1,.65f)}.All(p=>vertices.Any(v=>v.Position==p))&&!new[]{new Vector3(-.33f,0,-.25f),new Vector3(.33f,1,.25f)}.All(p=>vertices.Any(v=>v.Position==p)))throw new RenderContractException("GRASS_WIND_BOUNDS");
        }
    }
    public static Vector2 Bend(Vector3 root,long tick)
    {
        float t=Seconds(tick)*(MathF.Tau/256),seed=root.X*.13f+root.Z*.11f;
        return new(.15f*(.65f*MathF.Sin(t*73+seed)+.35f*MathF.Sin(t*127+seed)),.06f*MathF.Sin(t*97+seed*1.7f));
    }
    public static Vector3 Position(Vector3 local,Vector3 root,long tick){var b=Bend(root,tick);return local+new Vector3(b.X,0,b.Y)*(local.Y*local.Y);}
    public static Vector3 Normal(Vector3 local,Vector3 normal,Vector3 root,long tick){var b=Bend(root,tick);return Vector3.Normalize(new(normal.X,normal.Y-2*local.Y*(b.X*normal.X+b.Y*normal.Z),normal.Z));}
    /// <summary>Same vertex calculation in color and masked shadow. Reserved instance n2.w is a checked 0/1 flag;
    /// frame.shadowParameters.z is seconds only in the opt-in GBuffer scene, never legacy Forward PCF.</summary>
    public static Vector2 QualityBend(Vector3 root,long tick){float t=Seconds(tick)*(MathF.Tau/256),seed=root.X*.13f+root.Z*.11f;seed+=(VegetationPlacement.Hash(unchecked((uint)(int)MathF.Round(root.X*1000))^VegetationPlacement.Hash(unchecked((uint)(int)MathF.Round(root.Z*1000))))&1023)*(MathF.Tau/1024);float gust=.55f+.45f*MathF.Sin(t*17-root.X*.19f-root.Z*.23f);return new(.15f*gust*(.65f*MathF.Sin(t*73+seed)+.35f*MathF.Sin(t*127+seed)),.06f*gust*MathF.Sin(t*97+seed*1.7f));}
    public static string WrapVertex(string source)=>WrapVertex(source,false);
    public static string WrapVertex(string source,bool quality)
    {
        const string local="float4 local=engineVertex(i.position);float4 world=local.x*i.m0+local.y*i.m1+local.z*i.m2+local.w*i.m3;";
        if(source.Split(local,StringSplitOptions.None).Length!=3)throw new RenderContractException("GRASS_WIND_VERTEX_SOURCE");
        source=source.Replace(local,"float4 local=engineVertex(i.position);float2 grassBend=_engineGrassBend(i);float3 grassNormal=float3(i.normal.x,i.normal.y-2*local.y*dot(grassBend,i.normal.xz),i.normal.z);local.xz+=grassBend*local.y*local.y;float4 world=local.x*i.m0+local.y*i.m1+local.z*i.m2+local.w*i.m3;",StringComparison.Ordinal);
        const string n="i.normal.x*i.n0.xyz+i.normal.y*i.n1.xyz+i.normal.z*i.n2.xyz";
        if(source.Split(n,StringSplitOptions.None).Length!=2)throw new RenderContractException("GRASS_WIND_NORMAL_SOURCE");
        source=source.Replace(n,"grassNormal.x*i.n0.xyz+grassNormal.y*i.n1.xyz+grassNormal.z*i.n2.xyz",StringComparison.Ordinal);
        if(quality)return source+"\nuint _qualityGrassHash(uint v){v^=v>>16;v*=0x7feb352d;v^=v>>15;v*=0x846ca68b;return v^(v>>16); }\nfloat2 _engineGrassBend(VertexInput i){if(i.n2.w!=1)return float2(0);float t=frame.shadowParameters.z*(6.283185307179586/256),seed=i.m3.x*.13+i.m3.z*.11;seed+=float(_qualityGrassHash(asuint(int(round(i.m3.x*1000)))^_qualityGrassHash(asuint(int(round(i.m3.z*1000)))))&1023)*(6.283185307179586/1024);float gust=.55+.45*sin(t*17-i.m3.x*.19-i.m3.z*.23);return gust*float2(.15*(.65*sin(t*73+seed)+.35*sin(t*127+seed)),.06*sin(t*97+seed*1.7));}\n";
        return source+"\nfloat2 _engineGrassBend(VertexInput i){if(i.n2.w!=1)return float2(0);float t=frame.shadowParameters.z*(6.283185307179586/256),seed=i.m3.x*.13+i.m3.z*.11;return float2(.15*(.65*sin(t*73+seed)+.35*sin(t*127+seed)),.06*sin(t*97+seed*1.7));}\n";
    }
}
