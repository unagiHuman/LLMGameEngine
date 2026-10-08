using Engine.Contracts;
using Engine.Development;
using Engine.Physics;

namespace Samples.PhysicsController;

public sealed partial class PhysicsControllerGame
{
    public const int MaximumHullBodyDescriptorCharacters=16384;
    // Host contract is stable across Scene edits; current numeric contracts remain inspectable.
    private string StableControllerContract=>coupledOwner is null?ActiveControllerContract:CoupledCapsuleControllers.ContractId+(SupportsJointTypes?"|"+RigidDynamicsWorld.JointTypesContractId:"")+(SupportsMaterials?"|"+RigidDynamicsWorld.MaterialContractId:"");
    private string StableExecutionContract=>coupledOwner is null?ActiveExecutionContract:Engine.Physics.Session.CoupledControllerSession.ContractId+(SupportsJointTypes?"|"+Engine.Physics.Session.CoupledControllerSession.JointTypesContractId:"")+(SupportsMaterials?"|"+Engine.Physics.Session.CoupledControllerSession.MaterialContractId:"");
    public bool SupportsHullBodies=>SupportsCoupledControllers;
    public bool ConvexHullEnabled=>coupledOwner?.ConvexHullEnabled==true;
    public bool UsesConvexHullSaveFormat=>ConvexHullEnabled||IsHullSession(initial)
        ||IsHullSession(checkpoint.Numeric)||IsHullSession(latestCheckpoint.Numeric)
        ||tape.Any(t=>t.Command.Action=="hull-body-spawn");
    private static bool IsHullSession(ReadOnlySpan<byte> bytes)=>bytes.Length>=8&&bytes[..8].SequenceEqual("CPLSES30"u8);

    /// <summary>Owns complete centered Hull/Compound geometry, pose and mass in a bounded canonical command.</summary>
    public static DevelopmentCommand CreateBodyCommand(EntityId entity,ContactBody body)
        =>new("hull-body-spawn",[entity.ToString(),HullBodyDescriptor(body)]);
    public static string HullBodyDescriptor(ContactBody body)
    {
        if(body.Geometry?.ContainsConvexHull!=true)throw new DevelopmentException("CONTROLLER_GAME_HULL_REQUIRED");
        var world=new RigidDynamicsWorld([body],kinematicBodies:body.IsKinematic?[body.State.Definition.Id]:[]);
        string text=Convert.ToBase64String(world.Save());
        if(text.Length>MaximumHullBodyDescriptorCharacters)throw new DevelopmentException("CONTROLLER_GAME_HULL_DESCRIPTOR_SIZE");
        return text;
    }
    private static ContactBody ParseHullBody(string text)
    {
        if(text.Length is 0 or >MaximumHullBodyDescriptorCharacters)throw new DevelopmentException("CONTROLLER_GAME_HULL_DESCRIPTOR_SIZE");
        byte[] bytes;try{bytes=Convert.FromBase64String(text);}catch(FormatException){throw new DevelopmentException("CONTROLLER_GAME_HULL_DESCRIPTOR_BASE64");}
        var world=RigidDynamicsWorld.Load(bytes);
        if(world.Bodies.Length!=1)throw new DevelopmentException("CONTROLLER_GAME_HULL_DESCRIPTOR_BODY");
        var body=world.Bodies[0];
        if(HullBodyDescriptor(body)!=text)throw new DevelopmentException("CONTROLLER_GAME_HULL_DESCRIPTOR_CANONICAL");
        return body;
    }
    public RigidGeometry BodyGeometry(EntityId entity)
        =>Scene().Physics.Bodies.Single(b=>b.State.Definition.Id==Scene().GetColliderId(entity)).Geometry
            ??throw new DevelopmentException("CONTROLLER_GAME_GEOMETRY_REQUIRED");
    public static RigidGeometry HullPresetGeometry(bool compound=false)
    {
        long s=ControllerScene.S;var hull=RigidGeometry.ConvexHull(RigidConvexHull.Cook([new(s/4,0,0),new(0,s/4,0),new(0,0,s/4),new(-s/4,-s/4,-s/4)]));
        return compound?RigidGeometry.Compound([new(7,hull,new(-3*s/8,0,0),PhysicsQuaternion.Identity,s),new(11,hull,new(3*s/8,0,0),PhysicsQuaternion.Identity,s)]):hull;
    }
}
