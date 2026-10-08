using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Rendering;

namespace Samples.PhysicsController;

/// <summary>One-way fixed bone poses to a small CPU-skinned test mesh. Float vertices never feed physics.</summary>
public sealed class RagdollSkinPresentation
{
    private readonly uint[] _boneIds;
    private readonly SkinDefinition _skin;
    private readonly uint[] _indices;
    private readonly ForwardVertex[] _bindVertices;
    public RagdollSkinPresentation(HumanoidRagdollRecipe recipe)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        var states = recipe.BindWorldBoneStates; _boneIds = states.Select(s => s.BoneId).ToArray();
        var bindings = recipe.BoneBindings; var bodies = recipe.Bodies.ToDictionary(b => b.State.Definition.Id);
        var vertices = new List<SkinVertex>(); var bindVertices = new List<ForwardVertex>(); var indices = new List<uint>();
        var inverseBind = new Matrix4x4[states.Length]; var cube = ForwardGeometry.Cube();
        for (int bone = 0; bone < states.Length; bone++)
        {
            if (!Matrix4x4.Invert(Matrix(states[bone].WorldPose), out inverseBind[bone])) throw new RenderContractException("RAGDOLL_SKIN_BIND");
            var body = bodies[bindings[bone].BodyId]; var d = body.Geometry!.Dimensions;
            var extent = body.Geometry.ShapeKind switch
            {
                RigidGeometryKind.Sphere => new Vector3(F(d.XRaw)),
                RigidGeometryKind.Capsule => new Vector3(F(d.XRaw), F(checked(d.XRaw+d.YRaw)), F(d.XRaw)),
                RigidGeometryKind.Box => V(d),
                _ => throw new RenderContractException("RAGDOLL_SKIN_GEOMETRY")
            };
            var model = Matrix4x4.CreateScale(extent) * Matrix(new(body.State.Position, body.State.Orientation));
            uint start = (uint)vertices.Count;
            foreach (var vertex in cube.Vertices)
            {
                var position = Vector3.Transform(vertex.Position, model);
                var normal = Vector3.Normalize(Vector3.Transform(vertex.Normal, Q(body.State.Orientation)));
                vertices.Add(new(position, normal, vertex.Uv, [bone,0,0,0], [1,0,0,0]));
                bindVertices.Add(new(position, normal, vertex.Uv));
            }
            indices.AddRange(cube.Indices.Select(i => start + i));
        }
        _skin = new(vertices.ToArray(), inverseBind); _indices = indices.ToArray(); _bindVertices = bindVertices.ToArray();
    }
    public ForwardMesh Mesh(IEnumerable<FixedBoneState> fixedWorldBoneStates)
    {
        ArgumentNullException.ThrowIfNull(fixedWorldBoneStates);
        var states = fixedWorldBoneStates.Take(_boneIds.Length + 1).OrderBy(s => s.BoneId).ToArray();
        if (!states.Select(s => s.BoneId).SequenceEqual(_boneIds)) throw new RenderContractException("RAGDOLL_SKIN_MAPPING");
        var vertices = new ForwardVertex[_skin.Vertices.Length];
        CpuSkinning.Apply(_skin, states.Select(s => Matrix(s.WorldPose)).ToArray(), vertices);
        var indices = (uint[])_indices.Clone();
        var bytes = MemoryMarshal.AsBytes(vertices.AsSpan()).ToArray().Concat(MemoryMarshal.AsBytes(indices.AsSpan()).ToArray()).ToArray();
        return new("ragdoll/skinned-test-mannequin", vertices, indices, Hash(bytes), nameof(RagdollSkinPresentation));
    }
    public ForwardFrameInput Frame(RagdollPoseBridge bridge, string buildHash)
    {
        var mesh = Mesh(bridge.WorldBoneStates); var ground = ForwardGeometry.Ground("ragdoll/ground");
        ForwardMaterial Material(string id, Vector4 color) => new(id,color,0,.7f,[255,255,255,255],Hash(Encoding.UTF8.GetBytes(id)),nameof(RagdollSkinPresentation));
        ForwardMaterial[] materials = [Material("ragdoll/body",new(.2f,.65f,.9f,1)), Material("ragdoll/floor",new(.25f,.28f,.32f,1))];
        var canonical = "RAGPOSE1/"+Hash(bridge.Save());
        var assetHash = Hash(Encoding.UTF8.GetBytes(string.Join('|',new[]{mesh.AssetSha256,ground.AssetSha256}.Concat(materials.Select(m=>m.AssetSha256)))));
        var binding = new ForwardBinding("ragdoll-authoring",buildHash,canonical,Hash(Encoding.UTF8.GetBytes(canonical)),assetHash,(int)(bridge.Tick%int.MaxValue),1,1);
        var scene = new ForwardScene([mesh,ground],materials,[new(1,0,0,Matrix4x4.Identity,true,"ragdoll/bones"),new(2,1,1,Matrix4x4.Identity,true,"ragdoll/floor")],ForwardCamera.Create(new(3,2.7f,4.5f),new(0,1,0),new(4,7,3),new(0,1,0)));
        scene.Validate(); return new(binding,scene,"Desktop",true,false,[]);
    }
    internal ForwardVertex[] BindVertices => (ForwardVertex[])_bindVertices.Clone();
    private static float F(long value) => (float)((double)value/Fix64.Scale);
    private static Vector3 V(PhysicsVector3 value) => new(F(value.XRaw),F(value.YRaw),F(value.ZRaw));
    private static Quaternion Q(PhysicsQuaternion value) => new(F(value.XRaw),F(value.YRaw),F(value.ZRaw),F(value.WRaw));
    private static Matrix4x4 Matrix(FixedBonePose pose)
    {
        _ = pose.Orientation.ToMatrix3();
        return Matrix4x4.CreateFromQuaternion(Q(pose.Orientation))*Matrix4x4.CreateTranslation(V(pose.Position));
    }
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
