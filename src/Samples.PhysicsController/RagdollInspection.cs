using System.Security.Cryptography;
using System.Text.Json;
using Engine.Physics;
using Engine.Physics.Session;

namespace Samples.PhysicsController;

internal static class RagdollInspection
{
    internal static int Run(string[] args)
    {
        string Argument(string key)=>args.SkipWhile(a=>a!=key).Skip(1).First();
        var bytes=File.ReadAllBytes(Argument("--inspect-ragdoll"));var bridge=RagdollPoseBridge.Load(bytes);
        string output=Argument("--output");if(Path.Exists(output))throw new ArgumentException("new output required");Directory.CreateDirectory(output);
        var world=bridge.Physics;
        using var w=new Utf8JsonWriter(File.Create(Path.Combine(output,"inspect.json")),new(){Indented=true});
        w.WriteStartObject();w.WriteString("format","RAGPOSE1");w.WriteString("contract",RagdollPoseBridge.ContractId);
        w.WriteString("snapshotSha256",Convert.ToHexStringLower(SHA256.HashData(bytes)));w.WriteNumber("instanceId",bridge.InstanceId);
        w.WriteString("mode",bridge.Mode.ToString());w.WriteNumber("simulationGeneration",bridge.SimulationGeneration);w.WriteNumber("physicsTick",bridge.Tick);
        w.WriteNumber("recoveryWeightRaw",bridge.RecoveryWeight.Raw);w.WriteBoolean("discreteJointPosition64",world.DiscreteJointPosition64Enabled);
        w.WriteNumber("bodies",world.Bodies.Length);w.WriteNumber("joints",world.Joints.Length);w.WriteString("numericUnits","signed Q32.32 raw, metres/seconds/kilograms; no float simulation inputs");
        w.WriteStartArray("bindings");foreach(var binding in bridge.BoneBindings)
        {w.WriteStartObject();w.WriteNumber("boneId",binding.BoneId);w.WriteNumber("parentBoneId",binding.ParentBoneId);w.WriteNumber("bodyId",binding.BodyId);Pose(w,"bodyLocalBonePose",binding.BodyLocalBonePose);w.WriteEndObject();}w.WriteEndArray();
        w.WriteStartArray("presentationBones");foreach(var state in bridge.WorldBoneStates)
        {w.WriteStartObject();w.WriteNumber("boneId",state.BoneId);Pose(w,"worldPose",state.WorldPose);Vector(w,"worldBoneOriginVelocity",state.WorldLinearVelocity);Vector(w,"worldAngularVelocity",state.WorldAngularVelocity);w.WriteEndObject();}w.WriteEndArray();
        w.WriteStartArray("physicsBodies");foreach(var body in world.Bodies)
        {w.WriteStartObject();w.WriteNumber("bodyId",body.State.Definition.Id);w.WriteNumber("massRaw",body.State.Definition.MassRaw);Pose(w,"worldComPose",new(body.State.Position,body.State.Orientation));Vector(w,"worldComVelocity",body.State.Velocity);Vector(w,"worldAngularMomentum",body.State.AngularMomentum);w.WriteEndObject();}w.WriteEndArray();
        w.WriteStartArray("jointDiagnostics");foreach(var diagnostic in world.JointDiagnostics)
        {w.WriteStartObject();w.WriteNumber("jointId",diagnostic.JointId);w.WriteNumber("anchorErrorRaw",diagnostic.AnchorErrorRaw);w.WriteNumber("axisErrorRaw",diagnostic.AxisErrorRaw);w.WriteNumber("angleRaw",diagnostic.AngleRaw);w.WriteEndObject();}w.WriteEndArray();
        w.WriteEndObject();return 0;
    }
    private static void Vector(Utf8JsonWriter w,string name,PhysicsVector3 value)
    {w.WriteStartArray(name);w.WriteNumberValue(value.XRaw);w.WriteNumberValue(value.YRaw);w.WriteNumberValue(value.ZRaw);w.WriteEndArray();}
    private static void Pose(Utf8JsonWriter w,string name,FixedBonePose pose)
    {w.WriteStartObject(name);Vector(w,"positionRaw",pose.Position);w.WriteStartArray("orientationRaw");w.WriteNumberValue(pose.Orientation.XRaw);w.WriteNumberValue(pose.Orientation.YRaw);w.WriteNumberValue(pose.Orientation.ZRaw);w.WriteNumberValue(pose.Orientation.WRaw);w.WriteEndArray();w.WriteEndObject();}
}
