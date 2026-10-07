using System.Globalization;
using System.Text.Json;
using Engine.Development;
using Engine.Physics;

namespace Samples.PhysicsController;

public sealed partial class PhysicsControllerGame
{
    private const string InspectComponent="7e100000-0000-4000-8000-000000000001", StateField="7e200000-0000-4000-8000-000000000001", PoseField="7e200000-0000-4000-8000-000000000002";
    public DevelopmentEntity[] Inspect()
    {
        var observation=Observe(); var world=observation.Physics;
        return observation.Entities.Select(m=>new DevelopmentEntity(m.Entity.ToString(),m.Index,m.Generation,"fixed-mirror/"+m.Kind+"/"+m.ColliderId.ToString(CultureInfo.InvariantCulture),
            (m.ColliderId==ActorId ? new[]{new DevelopmentField(InspectComponent,StateField,"Controller.state","Json",StateInspectJson(),false)} : [])
            .Concat(world.Bodies.Where(b=>b.State.Definition.Id==m.ColliderId).Select(b=>new DevelopmentField(InspectComponent,PoseField,"Controller.pose","Json",PoseJson(b),false))).ToArray())).ToArray();
    }
    public string StateInspectJson()
    {
        var o=Observe(); using var stream=new MemoryStream(); using var writer=new Utf8JsonWriter(stream);
        writer.WriteStartObject(); writer.WriteString("profile",ControllerProfile.ToString()); writer.WriteBoolean("stabilized",Stabilized);
        writer.WriteString("controllerContract",ActiveControllerContract); writer.WriteString("executionContract",ActiveExecutionContract);
        writer.WriteString("identityKind","fixed-presentation-mirror"); writer.WriteNumber("tick",Tick); writer.WriteNumber("actorId",ActorId); writer.WriteNumber("groundId",o.GroundId);
        writer.WriteString("groundEntity",o.Mirror(o.GroundId).Entity.ToString()); writer.WriteNumber("score",Score); writer.WriteNumber("acceptedCommands",TapeCount);
        writer.WriteString("history",PhysicsControllerHistory.Text(History)); writer.WriteNumber("historyStartTick",HistoryStartTick);
        writer.WriteNumber("historyStartSequence",HistoryStartSequence); writer.WriteNumber("retainedHistoryTicks",RetainedHistoryTicks);
        writer.WriteNumber("replayWindowTicks",ReplayWindowTicks); writer.WriteNumber("acceptedCommandSequence",AcceptedCommandSequence);
        Vector(writer,"groundNormal",o.GroundNormal); Vector(writer,"displacement",o.Displacement); Vector(writer,"carry",o.Carry);
        if(o.PendingInput is {} input) { writer.WriteStartObject("pendingInput"); Vector(writer,"translation",input.Translation); writer.WriteBoolean("jump",input.Jump); writer.WriteEndObject(); } else writer.WriteNull("pendingInput");
        if(o.PendingTarget is {} target) { writer.WriteStartObject("pendingTarget"); Quaternion(writer,"orientation",target.Orientation); writer.WriteNumber("durationTicks",target.DurationTicks); writer.WriteEndObject(); } else writer.WriteNull("pendingTarget");
        if(o.YawPlan is {} plan) { writer.WriteStartObject("yawPlan"); Quaternion(writer,"source",plan.Source); Quaternion(writer,"target",plan.Target); writer.WriteNumber("startedTick",plan.StartedTick); writer.WriteNumber("durationTicks",plan.DurationTicks); writer.WriteEndObject(); } else writer.WriteNull("yawPlan");
        writer.WriteStartArray("joints"); foreach(var joint in o.Physics.JointDiagnostics) { writer.WriteStartObject(); writer.WriteNumber("id",joint.JointId); writer.WriteNumber("anchorErrorRaw",joint.AnchorErrorRaw); writer.WriteNumber("axisErrorRaw",joint.AxisErrorRaw); writer.WriteEndObject(); } writer.WriteEndArray();
        writer.WriteEndObject(); writer.Flush(); return DevelopmentFormat.Utf8.GetString(stream.ToArray());
    }
    private static string PoseJson(ContactBody body)
    {
        using var stream=new MemoryStream(); using var writer=new Utf8JsonWriter(stream); writer.WriteStartObject();
        writer.WriteNumber("id",body.State.Definition.Id); writer.WriteString("shape",(body.Geometry?.ShapeKind??(RigidGeometryKind)body.State.Definition.Shape).ToString());
        Vector(writer,"position",body.State.Position); Vector(writer,"velocity",body.State.Velocity); Vector(writer,"angularMomentum",body.State.AngularMomentum); Quaternion(writer,"orientation",body.State.Orientation);
        writer.WriteBoolean("static",body.IsStatic); writer.WriteBoolean("kinematic",body.IsKinematic); writer.WriteEndObject(); writer.Flush(); return DevelopmentFormat.Utf8.GetString(stream.ToArray());
    }
    private static void Vector(Utf8JsonWriter writer,string name,PhysicsVector3 value) { writer.WriteNumber(name+"XRaw",value.XRaw); writer.WriteNumber(name+"YRaw",value.YRaw); writer.WriteNumber(name+"ZRaw",value.ZRaw); }
    private static void Quaternion(Utf8JsonWriter writer,string name,PhysicsQuaternion value) { writer.WriteNumber(name+"XRaw",value.XRaw); writer.WriteNumber(name+"YRaw",value.YRaw); writer.WriteNumber(name+"ZRaw",value.ZRaw); writer.WriteNumber(name+"WRaw",value.WRaw); }
}
