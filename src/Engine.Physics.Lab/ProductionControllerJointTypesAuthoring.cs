using System.Globalization;
using Engine.Development;
using Samples.PhysicsController;

namespace Engine.Physics.Lab;

/// <summary>Visible presets use the same owned immutable definition CAS as game C#.</summary>
internal static class ProductionControllerJointTypesAuthoring
{
    internal static readonly JointKind[] Kinds=Enum.GetValues<JointKind>();
    internal static (ControllerMirror A,ControllerMirror B)? Endpoints(PhysicsControllerGame game)
    {
        var state=game.Observe();const long bound=16*ControllerScene.S;
        var bodies=state.Physics.Bodies.Where(b=>!b.IsStatic&&!b.IsKinematic&&!game.IsController(b.State.Definition.Id)).OrderBy(b=>b.State.Definition.Id).ToArray();
        Int128 Distance(FreeRigidBody a,FreeRigidBody b)
        {Int128 x=(Int128)a.Position.XRaw-b.Position.XRaw,y=(Int128)a.Position.YRaw-b.Position.YRaw,z=(Int128)a.Position.ZRaw-b.Position.ZRaw;return x*x+y*y+z*z;}
        var remoteA=Array.FindIndex(bodies,b=>b.State.Definition.Id==102);var remoteB=Array.FindIndex(bodies,b=>b.State.Definition.Id==103);
        if(remoteA>=0&&remoteB>=0&&Distance(bodies[remoteA].State,bodies[remoteB].State)<=(Int128)bound*bound)return(state.Mirror(102),state.Mirror(103));
        (ControllerMirror A,ControllerMirror B)? pair=null;Int128 nearest=Int128.MaxValue;
        for(int i=0;i<bodies.Length;i++)for(int j=i+1;j<bodies.Length;j++)
        {Int128 distance=Distance(bodies[i].State,bodies[j].State);if(distance>(Int128)bound*bound||distance>=nearest)continue;nearest=distance;pair=(state.Mirror(bodies[i].State.Definition.Id),state.Mirror(bodies[j].State.Definition.Id));}
        return pair;
    }
    internal static void Create(ProductionControllerLabOwner owner,JointKind kind)
    {
        var game=owner.Game;if(!game.SupportsJointTypes)throw new InvalidDataException("LAB_JOINT_TYPES_PROFILE");
        var pair=Endpoints(game)??throw new InvalidDataException("LAB_JOINT_TYPES_ENDPOINTS");uint id=checked(game.Observe().JointBindings.Select(j=>j.Handle.Id).DefaultIfEmpty().Max()+1);
        owner.Execute(game.CreateJointCommand(game.JointPresetDefinition(id,kind,pair.A.Entity,pair.B.Entity),pair.A.Entity,pair.B.Entity));
    }
    internal static void Apply(ProductionControllerLabOwner owner,JointKind kind)
    {
        if(!owner.Game.SupportsJointTypes)throw new InvalidDataException("LAB_JOINT_TYPES_PROFILE");var joint=owner.SelectedJoint??throw new InvalidDataException("LAB_JOINT_TYPES_SELECTION");
        static string Text<T>(T value)where T:IFormattable=>value.ToString(null,CultureInfo.InvariantCulture);
        owner.Execute(new DevelopmentCommand("joint-edit-preset",[Text(joint.Handle.Id),Text(joint.Handle.Generation),joint.EntityA.ToString(),Text(joint.HandleA.Index),Text(joint.HandleA.Generation),joint.EntityB.ToString(),Text(joint.HandleB.Index),Text(joint.HandleB.Generation),PhysicsControllerGame.JointDescriptor(joint.Definition),kind.ToString()]));
    }
    internal static string Summary(ProductionControllerLabOwner owner)
    {
        var joint=owner.SelectedJoint;if(joint is null)return "Joint28: Joint Next selects an owned Joint; Create uses remote 102/103 or a nearby pair.";
        var value=joint.Value;var diagnostics=owner.World.JointDiagnostics.SingleOrDefault(d=>d.JointId==value.Handle.Id);
        return $"Joint {value.Handle.Id}:{value.Handle.Generation} {value.Definition.Kind} | pending {owner.Game.CoupledSession.PendingJointEdits.Length}\r\nEndpoints [{value.HandleA.Index}:{value.HandleA.Generation}] / [{value.HandleB.Index}:{value.HandleB.Generation}] | anchor {diagnostics.AnchorErrorRaw} axis {diagnostics.AxisErrorRaw} soft {diagnostics.SoftErrorRaw}";
    }
}
