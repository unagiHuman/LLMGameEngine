using System.Globalization;
using System.Text.Json;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;

namespace Samples.PhysicsController;

public sealed partial class PhysicsControllerGame
{
    private const string InspectComponent="7e100000-0000-4000-8000-000000000001", StateField="7e200000-0000-4000-8000-000000000001", PoseField="7e200000-0000-4000-8000-000000000002";
    public DevelopmentEntity[] Inspect()
    {
        var observation=Observe(); var world=observation.Physics;
        return observation.Entities.Select(m=>new DevelopmentEntity(m.Entity.ToString(),m.Index,m.Generation,(SceneEditing?"editable-owner/":"fixed-mirror/")+m.Kind+"/"+m.ColliderId.ToString(CultureInfo.InvariantCulture),
            (m.ColliderId==ActorId ? StateFields() : [])
            .Concat(SceneEditing?new[]{new DevelopmentField(InspectComponent,"7e200000-0000-4000-8000-000000000003","physics-binding.colliderId","UInt32",m.ColliderId.ToString(CultureInfo.InvariantCulture),false)}:[])
            .Concat(world.Bodies.Where(b=>b.State.Definition.Id==m.ColliderId).Select(b=>new DevelopmentField(InspectComponent,PoseField,"Controller.pose","Json",PoseJson(b),false))).ToArray())).ToArray();
    }
    private DevelopmentField[] StateFields()=>SceneEditing?[new(InspectComponent,StateField,"Controller.state","Json",StateInspectJson(),false),new("77000000-0000-4000-8000-000000000004","77100000-0000-4000-8000-000000000006","PhysicsAuthoring.definitions","Json",AuthoringInspectJson(),false),new("77000000-0000-4000-8000-000000000003","77100000-0000-4000-8000-000000000005","PhysicsJoints.bindings","Json",JointInspectJson(),false)]:[new(InspectComponent,StateField,"Controller.state","Json",StateInspectJson(),false)];
    public string StateInspectJson()
    {
        var o=Observe(); using var stream=new MemoryStream(); using var writer=new Utf8JsonWriter(stream);
        writer.WriteStartObject(); writer.WriteString("profile",ControllerProfile.ToString()); writer.WriteBoolean("stabilized",Stabilized);
        writer.WriteString("controllerContract",ActiveControllerContract); writer.WriteString("executionContract",ActiveExecutionContract);
        writer.WriteBoolean("sceneEditing",SceneEditing);writer.WriteNumber("pendingCommands",StructuralPendingCount);
        writer.WriteStartObject("queries"); writer.WriteString("geometryContract",RigidDynamicsWorld.QueryContractId);
        writer.WriteString("convenienceContract",EntityPhysicsQueries.ContractId); writer.WriteBoolean("entityOwners",SupportsEntityQueries);
        writer.WriteString("readScene","committed-current-pose-pending-not-applied"); writer.WriteString("distanceUnit","Q32.32-metres");
        writer.WriteNumber("maximumRayDistanceRaw",64*ControllerScene.S); writer.WriteNumber("maximumCastComponentRaw",ControllerScene.S/8);
        writer.WriteNumber("maximumHits",RigidDynamicsWorld.MaximumQueryHits); writer.WriteBoolean("rotatingCast",false);
        writer.WriteBoolean("internalAllocation",true); writer.WriteString("castAccuracy","noninitial-proximity-band4096raw");
        writer.WriteStartArray("shapes"); foreach(var shape in new[]{"Sphere","Box","Capsule","FromBody"})writer.WriteStringValue(shape); writer.WriteEndArray();
        writer.WriteStartArray("collectors"); foreach(var collector in new[]{"All","TryNearest","Any","Write"})writer.WriteStringValue(collector); writer.WriteEndArray(); writer.WriteEndObject();
        writer.WriteString("identityKind",SceneEditing?"ecs-fullhandle-owner":"fixed-presentation-mirror"); writer.WriteNumber("tick",Tick); writer.WriteNumber("actorId",ActorId); writer.WriteNumber("groundId",o.GroundId);
        if(o.GroundId!=0)writer.WriteString("groundEntity",o.Mirror(o.GroundId).Entity.ToString());else writer.WriteNull("groundEntity"); writer.WriteNumber("score",Score); writer.WriteNumber("acceptedCommands",TapeCount);
        writer.WriteString("history",PhysicsControllerHistory.Text(History)); writer.WriteNumber("historyStartTick",HistoryStartTick);
        writer.WriteNumber("historyStartSequence",HistoryStartSequence); writer.WriteNumber("retainedHistoryTicks",RetainedHistoryTicks);
        writer.WriteNumber("replayWindowTicks",ReplayWindowTicks); writer.WriteNumber("acceptedCommandSequence",AcceptedCommandSequence);
        Vector(writer,"groundNormal",o.GroundNormal); Vector(writer,"displacement",o.Displacement); Vector(writer,"carry",o.Carry);
        if(o.PendingInput is {} input) { writer.WriteStartObject("pendingInput"); Vector(writer,"translation",input.Translation); writer.WriteBoolean("jump",input.Jump); writer.WriteEndObject(); } else writer.WriteNull("pendingInput");
        if(o.PendingTarget is {} target) { writer.WriteStartObject("pendingTarget"); Quaternion(writer,"orientation",target.Orientation); writer.WriteNumber("durationTicks",target.DurationTicks); writer.WriteEndObject(); } else writer.WriteNull("pendingTarget");
        if(o.YawPlan is {} plan) { writer.WriteStartObject("yawPlan"); Quaternion(writer,"source",plan.Source); Quaternion(writer,"target",plan.Target); writer.WriteNumber("startedTick",plan.StartedTick); writer.WriteNumber("durationTicks",plan.DurationTicks); writer.WriteEndObject(); } else writer.WriteNull("yawPlan");
        writer.WriteStartObject("capabilities"); var caps=Capabilities;
        writer.WriteBoolean("walk",caps.Walk);writer.WriteBoolean("jump",caps.Jump);writer.WriteBoolean("steps",caps.Steps);writer.WriteBoolean("translationPlatforms",caps.TranslationPlatforms);writer.WriteBoolean("yawPlatforms",caps.YawPlatforms);writer.WriteBoolean("dynamicPush",caps.DynamicPush);writer.WriteBoolean("joints",caps.Joints);writer.WriteBoolean("sceneEditing",caps.SceneEditing);writer.WriteEndObject();
        if(o.LocomotionState is {} state){writer.WriteBoolean("grounded",state.Grounded);writer.WriteNumber("verticalSpeedRaw",state.VerticalSpeedRaw);writer.WriteBoolean("stepped",state.Stepped);}else writer.WriteBoolean("grounded",o.GroundId!=0);
        writer.WriteStartArray("platformMotions");foreach(var m in o.PlatformMotions){writer.WriteStartObject();writer.WriteString("entity",m.Entity.ToString());writer.WriteNumber("index",m.Handle.Index);writer.WriteNumber("generation",m.Handle.Generation);writer.WriteNumber("colliderId",m.ColliderId);writer.WriteNumber("startTick",m.StartTick);writer.WriteNumber("durationTicks",m.DurationTicks);Vector(writer,"start",m.StartPosition);Vector(writer,"target",m.TargetPosition);Quaternion(writer,"orientation",m.Orientation);writer.WriteEndObject();}writer.WriteEndArray();
        if(ControllerProfile is PhysicsControllerProfile.Integrated24 or PhysicsControllerProfile.Route25){writer.WriteString("platformYawLaw","prescribed-rate-normalized-Euler-per-certified-drift");writer.WriteStartArray("platformYawRates");foreach(var m in o.IntegratedPlatformMotions){writer.WriteStartObject();writer.WriteString("entity",m.Entity.ToString());writer.WriteNumber("index",m.Handle.Index);writer.WriteNumber("generation",m.Handle.Generation);writer.WriteNumber("yawSpeedRaw",m.YawSpeedRaw);writer.WriteEndObject();}writer.WriteEndArray();}
        writer.WriteBoolean("jointTypesEnabled",SupportsJointTypes);
        writer.WriteStartArray("supportedJointKinds");foreach(var kind in SupportsJointTypes?Enum.GetValues<JointKind>():[JointKind.BallSocket,JointKind.Hinge])writer.WriteStringValue(kind.ToString());writer.WriteEndArray();
        if(SupportsJointTypes){writer.WriteString("jointTypesContract",RigidDynamicsWorld.JointTypesContractId+"|"+CoupledControllerSession.JointTypesContractId);writer.WriteStartArray("pendingJointEdits");foreach(var edit in coupledOwner!.PendingJointEdits){writer.WriteStartObject();writer.WriteNumber("id",edit.Joint.Id);writer.WriteNumber("generation",edit.Joint.Generation);writer.WriteString("expectedDescriptor",JointDescriptor(edit.Expected));writer.WriteString("replacementDescriptor",JointDescriptor(edit.Replacement));writer.WriteEndObject();}writer.WriteEndArray();}
        writer.WriteBoolean("materialsEnabled",SupportsMaterials);
        if(SupportsMaterials){writer.WriteString("materialContract",RigidDynamicsWorld.MaterialContractId+"|"+CoupledControllerSession.MaterialContractId);writer.WriteStartArray("pendingMaterials");foreach(var edit in coupledOwner!.PendingMaterialEdits){var entity=coupledOwner.Get(edit.Handle);writer.WriteStartObject();writer.WriteString("entity",entity.Id.ToString());writer.WriteNumber("index",edit.Handle.Index);writer.WriteNumber("generation",edit.Handle.Generation);writer.WriteNumber("colliderId",coupledOwner.GetColliderId(entity.Id));InspectMaterial(writer,"expected",edit.Expected);InspectMaterial(writer,"replacement",edit.Replacement);writer.WriteEndObject();}writer.WriteEndArray();}
        writer.WriteBoolean("coupledControllersEnabled",SupportsCoupledControllers);
        if(SupportsCoupledControllers)
        {
            writer.WriteStartArray("controllers");foreach(var actor in o.CoupledControllers)
            {writer.WriteStartObject();writer.WriteString("entity",actor.Entity.ToString());writer.WriteNumber("index",actor.Handle.Index);writer.WriteNumber("generation",actor.Handle.Generation);writer.WriteNumber("bodyId",actor.Settings.BodyId);writer.WriteBoolean("grounded",actor.State.Grounded);writer.WriteNumber("groundId",actor.State.GroundId);Vector(writer,"groundNormal",actor.State.GroundNormal);Vector(writer,"carry",actor.State.Carry);Vector(writer,"displacement",actor.State.Displacement);if(actor.PendingInput is {} pending){writer.WriteStartObject("pendingInput");Vector(writer,"translation",pending.Translation);writer.WriteBoolean("jump",pending.Jump);writer.WriteEndObject();}else writer.WriteNull("pendingInput");writer.WriteEndObject();}writer.WriteEndArray();
            writer.WriteStartArray("platformAngularRates");foreach(var motion in o.CoupledPlatformMotions){writer.WriteStartObject();writer.WriteNumber("bodyId",motion.ColliderId);Vector(writer,"angularVelocity",motion.AngularVelocity);writer.WriteEndObject();}writer.WriteEndArray();
            writer.WriteStartArray("bodyImpulses");foreach(var impulse in coupledOwner!.PendingBodyImpulses){writer.WriteStartObject();writer.WriteString("entity",impulse.Entity.ToString());writer.WriteNumber("index",impulse.Handle.Index);writer.WriteNumber("generation",impulse.Handle.Generation);Vector(writer,"impulse",impulse.Impulse);Vector(writer,"worldOffset",impulse.WorldOffset);writer.WriteEndObject();}writer.WriteEndArray();
        }
        writer.WriteBoolean("platformRoutesEnabled",SupportsPlatformRoutes);
        if(SupportsPlatformRoutes)
        {
            writer.WriteStartArray("platformRoutes");foreach(var route in o.PlatformRoutes)
            {
                writer.WriteStartObject();writer.WriteString("entity",route.Entity.ToString());writer.WriteNumber("index",route.Handle.Index);writer.WriteNumber("generation",route.Handle.Generation);
                writer.WriteNumber("colliderId",route.ColliderId);writer.WriteNumber("startTick",route.StartTick);writer.WriteString("mode",route.Mode.ToString());Vector(writer,"start",route.StartPosition);
                writer.WriteStartArray("legs");foreach(var leg in route.Legs){writer.WriteStartObject();Vector(writer,"target",leg.TargetPosition);writer.WriteNumber("durationTicks",leg.DurationTicks);writer.WriteNumber("yawSpeedRaw",leg.YawSpeedRaw);writer.WriteEndObject();}writer.WriteEndArray();writer.WriteEndObject();
            }writer.WriteEndArray();
        }
        writer.WriteStartArray("platformTargets");foreach(var t in o.PlatformTargets){writer.WriteStartObject();writer.WriteString("entity",t.Entity.ToString());writer.WriteNumber("index",t.Handle.Index);writer.WriteNumber("generation",t.Handle.Generation);Vector(writer,"position",t.Position);Quaternion(writer,"orientation",t.Orientation);writer.WriteEndObject();}writer.WriteEndArray();
        writer.WriteStartArray("joints"); foreach(var joint in o.Physics.JointDiagnostics) { writer.WriteStartObject(); writer.WriteNumber("id",joint.JointId); writer.WriteNumber("anchorErrorRaw",joint.AnchorErrorRaw); writer.WriteNumber("axisErrorRaw",joint.AxisErrorRaw); writer.WriteEndObject(); } writer.WriteEndArray();
        writer.WriteEndObject(); writer.Flush(); return DevelopmentFormat.Utf8.GetString(stream.ToArray());
    }
    public string AuthoringInspectJson()
    {
        var scene=Scene();var physics=scene.Physics;var owners=scene.PhysicsBindings.ToDictionary(b=>b.ColliderId,b=>scene.Get(b.EntityId));
        using var stream=new MemoryStream();using var writer=new Utf8JsonWriter(stream);
        void Owner(uint id,string kind){var o=owners[id];writer.WriteNumber("id",id);writer.WriteString("kind",kind);writer.WriteString("entity",o.Id.ToString());writer.WriteNumber("index",o.Handle.Index);writer.WriteNumber("generation",o.Handle.Generation);if(SupportsMaterials){var material=physics.MaterialFor(id);InspectMaterial(writer,"material",material);InspectMaterial(writer,"effectiveMaterial",material??new PhysicsMaterial(physics.Settings.FrictionRaw,physics.Settings.FrictionRaw,physics.Settings.RestitutionRaw));}}
        writer.WriteStartObject();writer.WriteStartArray("bodies");foreach(var body in physics.Bodies){var d=body.State.Definition;writer.WriteStartObject();Owner(d.Id,(body.Geometry?.ShapeKind??(RigidGeometryKind)d.Shape).ToString());Vector(writer,"dimensions",d.Dimensions);writer.WriteNumber("massRaw",d.MassRaw);if(body.Geometry?.ContainsConvexHull==true){writer.WriteBoolean("primitiveEditSupported",false);InspectHullGeometry(writer,body.Geometry);}writer.WriteBoolean("static",body.IsStatic);writer.WriteBoolean("kinematic",body.IsKinematic);writer.WriteBoolean("continuous",physics.ContinuousBodies.Contains(d.Id));writer.WriteBoolean("pinned",IsController(d.Id));var inertia=RigidShapeMassProperties.BodyInertia(body);writer.WriteNumber("inertiaXXRaw",inertia.M11Raw);writer.WriteNumber("inertiaYYRaw",inertia.M22Raw);writer.WriteNumber("inertiaZZRaw",inertia.M33Raw);writer.WriteEndObject();}writer.WriteEndArray();
        writer.WriteStartArray("terrain");foreach(var p in physics.Planes){writer.WriteStartObject();Owner(p.Id,"Plane");Vector(writer,"normal",p.Normal);writer.WriteNumber("offsetRaw",p.OffsetRaw);writer.WriteEndObject();}foreach(var m in physics.Meshes){writer.WriteStartObject();Owner(m.Id,"Mesh");Vector(writer,"position",m.Position);writer.WriteString("cookHash",m.Mesh.AssetHash);writer.WriteNumber("triangleCount",m.Mesh.Triangles.Length);writer.WriteString("sidedness",m.Mesh.Sidedness.ToString());writer.WriteEndObject();}writer.WriteEndArray();writer.WriteEndObject();writer.Flush();return DevelopmentFormat.Utf8.GetString(stream.ToArray());
    }
    private string JointInspectJson()
    {
        var scene=Scene();var diagnostics=scene.Physics.JointDiagnostics;using var stream=new MemoryStream();using var writer=new Utf8JsonWriter(stream);writer.WriteStartArray();foreach(var b in scene.JointBindings){writer.WriteStartObject();writer.WriteNumber("id",b.Handle.Id);writer.WriteNumber("generation",b.Handle.Generation);writer.WriteString("kind",b.Definition.Kind.ToString());if(SupportsJointTypes)writer.WriteString("descriptor",JointDescriptor(b.Definition));writer.WriteString("entityA",b.EntityA.ToString());writer.WriteNumber("indexA",b.HandleA.Index);writer.WriteNumber("generationA",b.HandleA.Generation);writer.WriteString("entityB",b.EntityB.ToString());writer.WriteNumber("indexB",b.HandleB.Index);writer.WriteNumber("generationB",b.HandleB.Generation);var d=diagnostics.SingleOrDefault(d=>d.JointId==b.Handle.Id);writer.WriteNumber("anchorErrorRaw",d.AnchorErrorRaw);writer.WriteNumber("axisErrorRaw",d.AxisErrorRaw);writer.WriteNumber("angleRaw",d.AngleRaw);if(SupportsJointTypes){writer.WriteNumber("softErrorRaw",d.SoftErrorRaw);Vector(writer,"linearCoordinate",d.LinearCoordinate);Vector(writer,"angularCoordinate",d.AngularCoordinate);}writer.WriteEndObject();}writer.WriteEndArray();writer.Flush();return DevelopmentFormat.Utf8.GetString(stream.ToArray());
    }
    private static void InspectMaterial(Utf8JsonWriter writer,string name,PhysicsMaterial? material)
    {if(material is not {} m){writer.WriteNull(name);return;}writer.WriteStartObject(name);writer.WriteNumber("staticFrictionRaw",m.StaticFrictionRaw);writer.WriteNumber("dynamicFrictionRaw",m.DynamicFrictionRaw);writer.WriteNumber("restitutionRaw",m.RestitutionRaw);writer.WriteString("frictionCombine",m.FrictionCombine.ToString());writer.WriteString("restitutionCombine",m.RestitutionCombine.ToString());writer.WriteEndObject();}
    private static void InspectHullGeometry(Utf8JsonWriter writer,RigidGeometry geometry)
    {
        writer.WriteStartObject("geometry");writer.WriteString("kind",geometry.ShapeKind.ToString());Vector(writer,"dimensions",geometry.Dimensions);
        if(geometry.Hull is {} hull){writer.WriteString("assetSha256",Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(hull.Save())));writer.WriteStartArray("vertices");foreach(var v in hull.Vertices){writer.WriteStartArray();writer.WriteNumberValue(v.XRaw);writer.WriteNumberValue(v.YRaw);writer.WriteNumberValue(v.ZRaw);writer.WriteEndArray();}writer.WriteEndArray();}
        if(geometry.ShapeKind==RigidGeometryKind.Compound){writer.WriteStartArray("children");foreach(var c in geometry.Children){writer.WriteStartObject();writer.WriteNumber("id",c.Id);Vector(writer,"position",c.LocalPosition);Quaternion(writer,"orientation",c.LocalOrientation);writer.WriteNumber("weightRaw",c.WeightRaw);InspectHullGeometry(writer,c.Geometry);writer.WriteEndObject();}writer.WriteEndArray();}writer.WriteEndObject();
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
