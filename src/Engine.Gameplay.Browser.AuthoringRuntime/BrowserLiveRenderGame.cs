using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Engine.Gameplay.Browser;
public enum BrowserSourceCameraMode {Source,Host}

/// <summary>Static source-game adapter. It initializes the original public declarations once, without Cook/files/devices;
/// subsequent proposals call the same pure Frame/Parameters paths at time derived only from accepted state.</summary>
public sealed class BrowserLiveRenderGame:IBrowserRenderGame,IDisposable
{
    private readonly IRenderLiveModule module;
    private readonly IReadOnlyDictionary<string,string?> configuration;
    private readonly IReadOnlyDictionary<string,string> passIds;
    private readonly BrowserSourceCameraMode cameraMode;
    private readonly Dictionary<string,(int Count,string Indices,string Vertices)> meshes=new(StringComparer.Ordinal);
    public string InitialState=>"0";
    public BrowserLiveRenderGame(Func<IRenderLiveModule> factory,IReadOnlyDictionary<string,string?> config,BrowserSourceCameraMode cameraMode=BrowserSourceCameraMode.Source)
    {
        ArgumentNullException.ThrowIfNull(factory);if(!Enum.IsDefined(cameraMode))throw new GameException("BROWSER_SOURCE_CAMERA_MODE");this.cameraMode=cameraMode;configuration=new Dictionary<string,string?>(config,StringComparer.Ordinal);
        using(RenderBuildConfiguration.Own(configuration))
        {
            module=factory();var initial=module.Frame(0).ToForwardFrameInput().Scene;
            if(module is IRenderLiveView view)view.SetViewCamera(initial.Camera);
            var captured=RenderAuthoringComposer.InitializeDeclarations(module.Compose,MaterialShaderAuthoring.SurfaceFragment());
            if(captured.CompilerInvocations!=0)throw new GameException("BROWSER_SOURCE_RUNTIME_COMPILER");
            passIds=captured.PassIds;
            foreach(var mesh in initial.Meshes)meshes.Add(mesh.Id,(mesh.Vertices.Length,Hash(MemoryMarshal.AsBytes(mesh.Indices.AsSpan())),Hash(MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()))));
        }
    }
    public BrowserRenderUpdate Update(string acceptedState,BrowserRenderInput input)
    {
        using var ownedConfiguration=RenderBuildConfiguration.Own(configuration);
        double time=double.Parse(acceptedState,CultureInfo.InvariantCulture)+input.DeltaSeconds;
        if(!double.IsFinite(time)||time>86400)throw new GameException("BROWSER_SOURCE_CLOCK_BOUNDS");
        var scene=module.Frame((float)time).ToForwardFrameInput().Scene;
        // Source remains the exact default path. An explicit browser camera candidate must reach
        // the public View/Parameters path before camera-dependent Geometry/optics are evaluated.
        var camera=cameraMode==BrowserSourceCameraMode.Source&&!input.CameraOverride?scene.Camera:Camera(input.FrameUniform,scene.Camera);
        camera.Validate();
        if(module is IRenderLiveView view)view.SetViewCamera(camera);
        var patches=new List<BrowserRenderUniform>();
        if(module is IRenderLiveParameters parameters)
            foreach(var update in parameters.Parameters((float)time))
            {
                if(!passIds.TryGetValue(update.PassId,out string? pass))throw new GameException("BROWSER_SOURCE_PARAMETER_PASS");
                foreach(var uniform in update.Values.Uniforms)patches.Add(new(pass,uniform.Key,uniform.Value));
            }
        var geometry=new List<BrowserRenderMeshUpdate>();
        foreach(var mesh in scene.Meshes)
        {
            if(!meshes.TryGetValue(mesh.Id,out var initial)||initial.Count!=mesh.Vertices.Length||initial.Indices!=Hash(MemoryMarshal.AsBytes(mesh.Indices.AsSpan())))
                throw new GameException("BROWSER_SOURCE_FIXED_TOPOLOGY");
            var vertices=MemoryMarshal.AsBytes(mesh.Vertices.AsSpan());
            if(mesh.FixedTopologyMotion||initial.Vertices!=Hash(vertices))
                geometry.Add(new(mesh.Id,mesh.Vertices.Length,Convert.ToBase64String(vertices),initial.Indices));
        }
        return new(time.ToString("R",CultureInfo.InvariantCulture),Uniform(camera),scene.Instances.Select(i=>Instance(scene,i)).ToArray(),patches.ToArray(),geometry.ToArray());
    }
    private static string Hash(ReadOnlySpan<byte> bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static float[] Matrix(Matrix4x4 m)=>[m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44];
    private static float[] Uniform(ForwardCamera camera)
    {
        var direction=Vector3.Normalize(camera.DirectionToLight);
        return [..Matrix(camera.ViewProjection),..Matrix(camera.LightViewProjection),camera.Eye.X,camera.Eye.Y,camera.Eye.Z,camera.Exposure,
            camera.ViewDirection.X,camera.ViewDirection.Y,camera.ViewDirection.Z,camera.Orthographic?1:0,direction.X,direction.Y,direction.Z,camera.LightIntensity,
            camera.LightColor.X,camera.LightColor.Y,camera.LightColor.Z,camera.Ambient,0,1,0,.001f];
    }
    private static ForwardCamera Camera(float[] v,ForwardCamera camera)=>camera with
    {ViewProjection=new(v[0],v[1],v[2],v[3],v[4],v[5],v[6],v[7],v[8],v[9],v[10],v[11],v[12],v[13],v[14],v[15]),Eye=new(v[32],v[33],v[34]),ViewDirection=new(v[36],v[37],v[38]),Orthographic=v[39]==1};
    private static BrowserRenderInstance Instance(ForwardScene scene,ForwardInstance instance)
    {
        var material=scene.Materials[instance.MaterialIndex];
        if(!Matrix4x4.Invert(instance.World,out var inverse))throw new GameException("BROWSER_SOURCE_INSTANCE_INVERSE");
        var n=Matrix4x4.Transpose(inverse);
        return new(instance.ObjectId,[..Matrix(instance.World),n.M11,n.M12,n.M13,0,n.M21,n.M22,n.M23,0,n.M31,n.M32,n.M33,0,
            material.BaseColorLinear.X,material.BaseColorLinear.Y,material.BaseColorLinear.Z,material.BaseColorLinear.W,
            material.Metallic,material.Roughness,material.BaseTexture?.Filter==TextureFilter.Linear?1:0,material.BaseTexture?.Address==TextureAddress.Repeat?1:0,0,0,0,0]);
    }
    public void Dispose(){using var ownedConfiguration=RenderBuildConfiguration.Own(configuration);if(module is IDisposable disposable)disposable.Dispose();}
}
