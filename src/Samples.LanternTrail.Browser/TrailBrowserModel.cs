using System.Numerics;
using System.Text;
using System.Text.Json;
using Samples.LanternTrail;

namespace Samples.LanternTrail.Browser;

// The game, layout, materials and camera remain the same C# implementation. This is only a host ABI.
public sealed class TrailBrowserModel
{
    public TrailGame Game { get; } = new();
    public TrailScene Scene { get; }
    public TrailLook Look { get; private set; } = TrailLook.Day;
    public bool CloseCamera { get; set; }
    public TrailBrowserModel(string sourceHash) => Scene = new(Game.State, sourceHash);
    public void Tick(int x, int z, bool dash) => Game.Step(new(x, z, dash));
    public void SetLook(int night) => Look = night == 0 ? TrailLook.Day : TrailLook.Night;
    public string Save() => Convert.ToBase64String(Game.World.Save());
    public void Restore(string text) => Game.World.Restore(Convert.FromBase64String(text));
    public string State()
    {
        var snapshot = Game.Capture(); var p = snapshot.Get("player"); var progress = snapshot.Get("progress");
        return $"{{\"tick\":{snapshot.Tick},\"x\":{p.Read(Game.State.X)},\"z\":{p.Read(Game.State.Z)},\"count\":{progress.Read(Game.State.Count)},\"open\":{progress.Read(Game.State.Open).ToString().ToLowerInvariant()},\"won\":{progress.Read(Game.State.Won).ToString().ToLowerInvariant()}}}";
    }
    public string Frame()
    {
        var scene = Scene.Bind(Game.Capture(), Look, Game.World.Save(), CloseCamera).ToForwardFrameInput().Scene;
        using var stream = new MemoryStream(); using var w = new Utf8JsonWriter(stream);
        var c = scene.Camera; var d = Vector3.Normalize(c.DirectionToLight);
        float[] Matrix(Matrix4x4 m) => [m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44];
        void Numbers(string name, float[] values) { w.WriteStartArray(name); foreach(float f in values)w.WriteNumberValue(f);w.WriteEndArray(); }
        w.WriteStartArray();
        foreach (var page in scene.Instances.Chunk(32))
        {
            w.WriteStartObject(); Numbers("uniform",[..Matrix(c.ViewProjection),..Matrix(c.LightViewProjection),c.Eye.X,c.Eye.Y,c.Eye.Z,c.Exposure,c.ViewDirection.X,c.ViewDirection.Y,c.ViewDirection.Z,c.Orthographic?1:0,d.X,d.Y,d.Z,c.LightIntensity,c.LightColor.X,c.LightColor.Y,c.LightColor.Z,c.Ambient,0,1,0,.001f]);
            Numbers("clear",[.02f,.025f,.04f,1]); w.WriteStartArray("instances");
            foreach(var i in page)
            {
                var m=scene.Materials[i.MaterialIndex]; Matrix4x4.Invert(i.World,out var inverse); var n=Matrix4x4.Transpose(inverse);
                w.WriteStartObject(); w.WriteString("meshId",scene.Meshes[i.MeshIndex].Id); w.WriteString("materialId",m.Id);w.WriteNumber("objectId",i.ObjectId);
                Numbers("values",[..Matrix(i.World),n.M11,n.M12,n.M13,0,n.M21,n.M22,n.M23,0,n.M31,n.M32,n.M33,0,m.BaseColorLinear.X,m.BaseColorLinear.Y,m.BaseColorLinear.Z,m.BaseColorLinear.W,m.Metallic,m.Roughness,m.BaseTexture?.Filter==Engine.Rendering.TextureFilter.Linear?1:0,m.BaseTexture?.Address==Engine.Rendering.TextureAddress.Repeat?1:0,0,0,0,0]);
                w.WriteEndObject();
            }
            w.WriteEndArray(); w.WriteEndObject();
        }
        w.WriteEndArray(); w.Flush(); return Encoding.UTF8.GetString(stream.ToArray());
    }
}
