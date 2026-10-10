using System.Buffers.Binary;
using System.Security.Cryptography;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;

namespace Samples.PhysicsController;

internal static class RagdollProfileChecks
{
    internal static IReadOnlyList<string> Run()
    {
        var checks=new List<string>();
        void Check(bool value,string name){if(!value)throw new InvalidOperationException(name);checks.Add(name);}
        bool Reject(Action action,string code){try{action();return false;}catch(RigidBodyException e)when(e.Code==code){return true;}}
        var recipe=HumanoidRagdollRecipe.Create(1,1,new(new(0,2*Fix64.Scale,0),PhysicsQuaternion.Identity));
        var world=recipe.CreateWorld(new(default));var bytes=world.Save();
        var old=recipe.CreateWorld(new(default),discreteJointPosition64:false).WithJointTypes().Save();
        int oldNestedLength=BinaryPrimitives.ReadInt32LittleEndian(old.AsSpan(48,4));int prefixLength=old.Length-32-oldNestedLength;
        var payload=new byte[prefixLength+bytes.Length];old.AsSpan(0,prefixLength).CopyTo(payload);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(48,4),bytes.Length);bytes.CopyTo(payload,prefixLength);
        byte[] nestedAttack=[..payload,..SHA256.HashData(payload)];
        Check(Reject(()=>RigidDynamicsWorld.Load(nestedAttack),"JOINT_POSITION64_SNAPSHOT_NESTED"),"ragdoll-old-joint28-wrapper-cannot-hide-position64");
        Check(RigidDynamicsWorld.Load(bytes).Save().AsSpan().SequenceEqual(bytes),"ragdoll-nested-refusal-does-not-poison-next-load");
        Check(Reject(()=>world.WithJointTypes(),"JOINT_POSITION64_PROFILE_UNSUPPORTED")&&world.Save().AsSpan().SequenceEqual(bytes),"ragdoll-position64-advanced-profile-exchange-refused-held");
        Check(world.WithMaterialChanges([]).Save().AsSpan().SequenceEqual(bytes),"ragdoll-position64-material-fork-preserves-profile");
        world.Step();var after=world.Save();
        Check(Reject(()=>world.WithDiscreteJointPosition64(),"JOINT_POSITION64_INITIAL_TICK")&&world.Save().AsSpan().SequenceEqual(after),"ragdoll-position64-cannot-change-lifetime-after-tick0");
        return checks;
    }
}
