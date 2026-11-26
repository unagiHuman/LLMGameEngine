using System.Numerics;
using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

/// <summary>Game-owned rules and presentation; host-owned input projection, ABI and frame packing.</summary>
public abstract class CodeGameSession
{
    public abstract string GameId { get; }
    public abstract string Title { get; }
    public abstract string Description { get; }
    public abstract int SaveSchema { get; }
    public abstract Vector3 PlayerPosition { get; }
    protected abstract ForwardCamera InputCamera { get; }
    public abstract void Tick(int x, int z, bool dash);
    protected abstract void Direction(int x, int z, bool dash);
    public abstract void SetLook(int appearance);
    public bool CloseCamera { get; set; }
    public abstract string Save();
    public abstract void Restore(string text);
    public abstract string State();
    public abstract ForwardFrameInput Render();
    public abstract RenderAuthoringPlan Plan(bool portable);
    public virtual bool UsesPointer => false;
    public virtual string[] AppearanceNames => ["見た目1", "見た目2"];
    public virtual float[] AppearanceTint(int index) => [1,1,1,1];
    public virtual QuantizedAim Aim(PointerSample pointer) => PointerInput.OnPlane(InputCamera,pointer,0);
    public virtual void PointerTick(QuantizedAim aim, PrimaryAction? primary) => Tick(0,0,false);
    /// <summary>Optional game-owned commands; shared hosts forward them without embedding game rules.</summary>
    public virtual void Command(string action,string payload)=>throw new ArgumentException("GAME_COMMAND_UNSUPPORTED");
    public string Frame() {var frame=Render();return WebGpuScenePacket.Encode(frame.Scene,frame.ColorUniforms);}
    public void Controls(int right, int up, bool dash)
    {
        Tick(right,up,dash);
    }
}

/// <summary>The existing WebGPU paged-frame ABI. Authors supply RenderScene, never packed float arrays.</summary>
public static class WebGpuScenePacket
{
    public static string Encode(ForwardScene scene,IReadOnlyDictionary<string,IReadOnlyDictionary<string,float[]>>? colorUniforms=null)
    {
        if (scene.Meshes.Any(mesh => mesh.GpuMorph is not null))
            throw new RenderContractException("WEBGPU_MORPH_UNSUPPORTED", "GPU morph requires the Windows Vulkan deformation path.");
        if (scene.Instances.Length is < 1 or > 128) throw new RenderContractException("WEBGPU_PAGE_CAPACITY");
        using var stream = new MemoryStream(); using var w = new Utf8JsonWriter(stream);
        var c = scene.Camera; var d = Vector3.Normalize(c.DirectionToLight);
        float[] Matrix(Matrix4x4 m) => [m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44];
        void Numbers(string name, float[] values) { w.WriteStartArray(name); foreach(float f in values)w.WriteNumberValue(f);w.WriteEndArray(); }
        w.WriteStartArray();
        foreach (var page in scene.Instances.Chunk(32))
        {
            w.WriteStartObject(); Numbers("uniform",[..Matrix(c.ViewProjection),..Matrix(c.LightViewProjection),c.Eye.X,c.Eye.Y,c.Eye.Z,c.Exposure,c.ViewDirection.X,c.ViewDirection.Y,c.ViewDirection.Z,c.Orthographic?1:0,d.X,d.Y,d.Z,c.LightIntensity,c.LightColor.X,c.LightColor.Y,c.LightColor.Z,c.Ambient,0,1,0,.001f]);
            Numbers("clear",[.02f,.025f,.04f,1]); if(colorUniforms is not null){w.WriteStartObject("colorUniforms");foreach(var pass in colorUniforms){w.WriteStartObject(pass.Key);foreach(var u in pass.Value)Numbers(u.Key,u.Value);w.WriteEndObject();}w.WriteEndObject();} w.WriteStartArray("instances");
            foreach(var i in page)
            {
                var m=scene.Materials[i.MaterialIndex];
                if(!Matrix4x4.Invert(i.World,out var inverse))throw new RenderContractException("WEBGPU_INSTANCE_SINGULAR");
                var n=Matrix4x4.Transpose(inverse);
                w.WriteStartObject(); w.WriteString("meshId",scene.Meshes[i.MeshIndex].Id); w.WriteString("materialId",m.Id);w.WriteNumber("objectId",i.ObjectId);
                Numbers("values",[..Matrix(i.World),n.M11,n.M12,n.M13,0,n.M21,n.M22,n.M23,0,n.M31,n.M32,n.M33,0,m.BaseColorLinear.X,m.BaseColorLinear.Y,m.BaseColorLinear.Z,m.BaseColorLinear.W,m.Metallic,m.Roughness,m.BaseTexture?.Filter==TextureFilter.Linear?1:0,m.BaseTexture?.Address==TextureAddress.Repeat?1:0,0,0,0,0]);
                w.WriteEndObject();
            }
            w.WriteEndArray(); w.WriteEndObject();
        }
        w.WriteEndArray(); w.Flush(); return Encoding.UTF8.GetString(stream.ToArray());
    }
}
