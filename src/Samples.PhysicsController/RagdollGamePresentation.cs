using Engine.Rendering;
using Engine.Physics;
using Engine.Core.Numerics.Prototypes;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Samples.PhysicsController;

/// <summary>Game skin from fixed presentation bones. Render values never feed the owned physics.</summary>
public sealed class RagdollGamePresentation
{
    private readonly RagdollSkinPresentation skin=new(RagdollMixedScene.Recipe);
    public ForwardFrameInput Frame(RagdollGame game,string buildHash)
    {
        ArgumentNullException.ThrowIfNull(game);var frame=skin.Frame(game.Bridge,buildHash);
        if(game.Mixed)
        {
            var cube=ForwardGeometry.Cube("ragdoll-mixed/box");
            var boxMaterial=new ForwardMaterial("ragdoll-mixed/box",new(.9f,.45f,.15f,1),0,.65f,[255,255,255,255],
                Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("ragdoll-mixed/box-orange-v1"))),nameof(RagdollGamePresentation));
            var meshes=frame.Scene.Meshes.Append(cube).ToArray();var materials=frame.Scene.Materials.Append(boxMaterial).ToArray();
            var boxes=game.Physics.Bodies.Where(b=>RagdollMixedScene.IsBox(b.State.Definition.Id)).ToArray();
            var instances=frame.Scene.Instances.Concat(boxes.Select(b=>new ForwardInstance(10+b.State.Definition.Id,
                meshes.Length-1,materials.Length-1,Model(b),true,"ragdoll-mixed/box/"+b.State.Definition.Id))).ToArray();
            var assetHash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|',meshes.Select(m=>m.AssetSha256).Concat(materials.Select(m=>m.AssetSha256))))));
            var canonical="RAGGAME2/"+Convert.ToHexStringLower(SHA256.HashData(game.Save()));
            frame=frame with{Scene=frame.Scene with{Meshes=meshes,Materials=materials,Instances=instances},Binding=frame.Binding with{RunId="ragdoll-mixed-game",AssetHash=assetHash,CanonicalState=canonical,StateSha256=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))}};
        }
        return frame with{Binding=frame.Binding with{RunId=game.Mixed?"ragdoll-mixed-game":"ragdoll-game",Tick=(int)(game.Tick%int.MaxValue)}};
    }
    private static Matrix4x4 Model(ContactBody body)
    {
        float F(long raw)=>(float)((double)raw/Fix64.Scale);
        var dimensions=body.Geometry!.Dimensions;var q=body.State.Orientation;var p=body.State.Position;
        return Matrix4x4.CreateScale(F(dimensions.XRaw),F(dimensions.YRaw),F(dimensions.ZRaw))
            *Matrix4x4.CreateFromQuaternion(new(q.XRaw/(float)Fix64.Scale,q.YRaw/(float)Fix64.Scale,q.ZRaw/(float)Fix64.Scale,q.WRaw/(float)Fix64.Scale))
            *Matrix4x4.CreateTranslation(F(p.XRaw),F(p.YRaw),F(p.ZRaw));
    }
}
