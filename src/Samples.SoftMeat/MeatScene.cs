using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Samples.SoftMeat;

internal sealed class MeatScene
{
    private readonly string hash;
    private readonly ForwardMesh table;
    private readonly ForwardMaterial[] materials;
    private readonly bool sliceMode;
    private readonly ForwardInstance[]?[] instanceLayouts=new ForwardInstance[8][];
    private int[] outerIndexSource=[],cutIndexSource=[];
    private uint[] outerIndices=[],cutIndices=[];
    private ForwardCamera? camera;
    private float cameraYaw,cameraPitch;
    internal float Yaw, Pitch = .20f;
    internal Vector3 Eye { get; private set; }
    internal Vector3 Forward { get; private set; }
    internal Vector3 Right { get; private set; }
    internal Vector3 Up { get; private set; }
    internal MeatScene(string buildHash, bool slice=false)
    {
        hash = buildHash;
        sliceMode = slice;
        if(slice) { Yaw=.70f;Pitch=.42f; }
        table = slice ? Box("board",new(-.25f,.48f,-.18f),new(.32f,.50f,.18f))
            : Box("table", new(-1.4f, .44f, -.8f), new(1.4f, .50f, .8f));
        materials = [Material("outer-meat", new(.32f,.035f,.050f,1), .40f),
            Material("fresh-cut", new(.50f,.090f,.105f,1), .52f),
            Material("table", slice ? new(.32f,.23f,.14f,1) : new(.19f,.22f,.25f,1), .76f), Material("knife", new(.58f,.62f,.68f,1), .20f)];
        Camera();
    }
    private ForwardMaterial Material(string id, Vector4 color, float roughness)
        => new(id, color, id == "knife" ? .8f : 0, roughness, [255,255,255,255], hash, "Samples.SoftMeat.MeatScene");
    internal ForwardCamera Camera()
    {
        if(camera is not null&&cameraYaw==Yaw&&cameraPitch==Pitch)return camera;
        var target = sliceMode ? new Vector3(.035f,.535f,0) : new Vector3(0,.66f,0);
        Eye = target + (sliceMode ? .48f : 1.40f) * new Vector3(MathF.Sin(Yaw)*MathF.Cos(Pitch),MathF.Sin(Pitch),MathF.Cos(Yaw)*MathF.Cos(Pitch));
        Forward = Vector3.Normalize(target - Eye); Right = Vector3.Normalize(Vector3.Cross(Forward,Vector3.UnitY));
        Up = Vector3.Normalize(Vector3.Cross(Right,Forward));
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(.67f,16f/9,.02f,20); projection.M22 *= -1;
        var light = Matrix4x4.CreateOrthographic(4,4,.1f,10); light.M22 *= -1;
        cameraYaw=Yaw;cameraPitch=Pitch;
        return camera=new(Matrix4x4.CreateLookAt(Eye,target,Vector3.UnitY)*projection,Eye,-Forward,false,
            Matrix4x4.CreateLookAt(new(1.5f,3,2),target,Vector3.UnitY)*light,Vector3.Normalize(new Vector3(.5f,1,.6f)),new(1,.94f,.87f),2.5f,.18f,1);
    }
    internal (Vector3 Origin, Vector3 Direction) Ray(MouseState mouse)
    {
        Camera(); float nx=2f*mouse.X/Math.Max(1,mouse.Width)-1, ny=1-2f*mouse.Y/Math.Max(1,mouse.Height);
        float scale=MathF.Tan(.67f/2);
        return (Eye,Vector3.Normalize(Forward+Right*(nx*scale*16f/9)+Up*(ny*scale)));
    }
    internal Vector3 OnPlane(MouseState mouse, Vector3 point, Vector3 normal)
    {
        var ray=Ray(mouse); float denominator=Vector3.Dot(ray.Direction,normal);
        if(MathF.Abs(denominator)<.001f) return point;
        float t=Math.Clamp(Vector3.Dot(point-ray.Origin,normal)/denominator,.05f,4);
        var p=ray.Origin+ray.Direction*t;
        return new(MathF.Round(p.X*10000)/10000,MathF.Round(p.Y*10000)/10000,MathF.Round(p.Z*10000)/10000);
    }
    internal ForwardFrameInput Frame(SoftMeatModel model, int tick, Vector3? bladeA=null, Vector3? bladeB=null)
    {
        var surface=model.ExportSurface();
        int layout=(surface.Indices.Length>0?1:0)|(surface.CutIndices.Length>0?2:0)|(bladeA is not null&&bladeB is not null?4:0);
        int count=1+((layout&1)!=0?1:0)+((layout&2)!=0?1:0)+((layout&4)!=0?1:0);
        var meshes=new ForwardMesh[count];int next=0;
        void Add(ForwardMesh mesh)
        { meshes[next++]=mesh; }
        var vertices=new ForwardVertex[surface.Positions.Length];
        for(int i=0;i<vertices.Length;i++) vertices[i]=new(surface.Positions[i],surface.Normals[i],new(surface.Positions[i].X,surface.Positions[i].Z));
        // Compare actual indices, including current winding and degenerate-face
        // filtering. Only the unchanged, privately owned conversion is reused.
        if(surface.Indices.Length>0) Add(new("meat",vertices,ConvertIndices(surface.Indices,ref outerIndexSource,ref outerIndices),hash,"Samples.SoftMeat.SoftMeatModel"));
        if(surface.CutIndices.Length>0) Add(new("cut",vertices,ConvertIndices(surface.CutIndices,ref cutIndexSource,ref cutIndices),hash,"Samples.SoftMeat.SoftMeatModel.CutSweep"));
        Add(table);
        if(bladeA is {} a && bladeB is {} b)
        {
            var d=Vector3.Normalize(b-a); var across=Vector3.Normalize(Vector3.Cross(d,Up))*(sliceMode ? .003f : .012f);
            Vector3 n=Vector3.Normalize(Vector3.Cross(across,d));
            Add(new("knife",[new(a-across,n,Vector2.Zero),new(a+across,n,Vector2.UnitX),new(b+across,n,Vector2.One),new(b-across,n,Vector2.UnitY)],
                [0,1,2,0,2,3,2,1,0,3,2,0],hash,"Samples.SoftMeat.MeatScene.Knife"));
        }
        string state=$"sample=soft-meat;tick={tick};topology={model.TopologyRevision};nodes={model.NodeCount};tets={model.TetCount};pieces={model.PieceCount}";
        var binding=new ForwardBinding("soft-meat",hash,state,Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state))),hash,tick,1,1);
        return new(binding,new(meshes,materials,Instances(layout),Camera()),"Desktop",false,false,[]);
    }
    private static uint[] ConvertIndices(int[] source,ref int[] previous,ref uint[] converted)
    {
        if(!source.AsSpan().SequenceEqual(previous))
        {converted=Array.ConvertAll(source,i=>(uint)i);previous=source;}
        return converted;
    }
    private ForwardInstance[] Instances(int layout)
    {
        if(instanceLayouts[layout] is {} instances)return instances;
        var result=new List<ForwardInstance>(4);
        void Add(int material,uint id)=>result.Add(new(id,result.Count,material,Matrix4x4.Identity,false,"soft-meat-"+id));
        if((layout&1)!=0)Add(0,1);
        if((layout&2)!=0)Add(1,2);
        Add(2,3);
        if((layout&4)!=0)Add(3,4);
        return instanceLayouts[layout]=result.ToArray();
    }
    private ForwardMesh Box(string id,Vector3 lo,Vector3 hi)
    {
        var v=new List<ForwardVertex>(); var idx=new List<uint>();
        void Face(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector3 n)
        { uint start=(uint)v.Count; v.AddRange([new(a,n,Vector2.Zero),new(b,n,Vector2.UnitX),new(c,n,Vector2.One),new(d,n,Vector2.UnitY)]);idx.AddRange([start,start+1,start+2,start,start+2,start+3]); }
        Face(new(lo.X,hi.Y,lo.Z),new(lo.X,hi.Y,hi.Z),hi,new(hi.X,hi.Y,lo.Z),Vector3.UnitY);
        Face(lo,new(hi.X,lo.Y,lo.Z),new(hi.X,lo.Y,hi.Z),new(lo.X,lo.Y,hi.Z),-Vector3.UnitY);
        Face(new(lo.X,lo.Y,hi.Z),new(hi.X,lo.Y,hi.Z),hi,new(lo.X,hi.Y,hi.Z),Vector3.UnitZ);
        Face(lo,new(lo.X,hi.Y,lo.Z),new(hi.X,hi.Y,lo.Z),new(hi.X,lo.Y,lo.Z),-Vector3.UnitZ);
        Face(new(hi.X,lo.Y,lo.Z),new(hi.X,hi.Y,lo.Z),hi,new(hi.X,lo.Y,hi.Z),Vector3.UnitX);
        Face(lo,new(lo.X,lo.Y,hi.Z),new(lo.X,hi.Y,hi.Z),new(lo.X,hi.Y,lo.Z),-Vector3.UnitX);
        return new(id,v.ToArray(),idx.ToArray(),hash,"Samples.SoftMeat.MeatScene.Table");
    }
}
