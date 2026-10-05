using System.Globalization;
using System.Text.Json;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsMutableController;

public sealed partial class PhysicsMutableControllerGame
{
    public static readonly Engine.Contracts.ComponentId InspectComponentId=Engine.Contracts.ComponentId.Parse("7c000000-0000-4000-8000-000000000003");
    public static readonly Engine.Contracts.FieldId SupportsFieldId=Engine.Contracts.FieldId.Parse("7c100000-0000-4000-8000-000000000005"),DefinitionsFieldId=Engine.Contracts.FieldId.Parse("7c100000-0000-4000-8000-000000000006");
    public DevelopmentEntity[] Inspect()
    {
        var world=session.World;return world.Entities.Select(entity=>new DevelopmentEntity(entity.Id.ToString(),entity.Handle.Index,entity.Handle.Generation,entity.Name,
            entity.Components.SelectMany(component=>component.Fields.Select(field=>{
                var schema=world.Schemas.Single(s=>s.Id==component.ComponentId);var definition=schema.Fields.Single(f=>f.Id==field.FieldId);
                string value=field.Value.Kind switch{EcsValueKind.String=>field.Value.Text!,EcsValueKind.EntityReference=>field.Value.Reference?.ToString()??"null",EcsValueKind.Boolean=>field.Value.Raw==1?"true":"false",_=>field.Value.Raw.ToString(CultureInfo.InvariantCulture)};
                return new DevelopmentField(component.ComponentId.ToString(),field.FieldId.ToString(),schema.Name+"."+definition.Name,field.Value.Kind.ToString(),value,component.ComponentId==ScoreId||component.ComponentId==LabelId);
            })).Concat(entity.Id==MutableControllerScene.ActorEntity?[new DevelopmentField(InspectComponentId.ToString(),SupportsFieldId.ToString(),"Controller.supports","Json",SupportsInspectJson(),false),
                new DevelopmentField(InspectComponentId.ToString(),DefinitionsFieldId.ToString(),"Controller.definitions","Json",DefinitionsInspectJson(),false)]:[]).ToArray())).ToArray();
    }
    public string SupportsInspectJson()
    {
        using var stream=new MemoryStream();using var writer=new Utf8JsonWriter(stream);writer.WriteStartObject();
        void Support(string name,MutableControllerSupport? support)
        {
            if(support is not {} s){writer.WriteNull(name);return;}writer.WriteStartObject(name);Owner(writer,s.Entity,s.Handle,s.ColliderId,s.Kind.ToString());
            writer.WriteString("definitionSha256",s.DefinitionSha256);writer.WriteEndObject();
        }
        Support("ground",session.Ground);Support("stepTarget",session.StepTarget);var state=session.State;
        writer.WriteStartObject("state");writer.WriteBoolean("grounded",state.Grounded);writer.WriteNumber("groundId",state.GroundId);VectorJson(writer,"groundNormal",state.GroundNormal);
        writer.WriteNumber("verticalSpeedRaw",state.VerticalSpeedRaw);writer.WriteBoolean("stepped",state.Stepped);VectorJson(writer,"carry",state.Carry);VectorJson(writer,"displacement",state.Displacement);
        if(state.StepProgress is {} step){writer.WriteStartObject("stepProgress");VectorJson(writer,"origin",step.Origin);VectorJson(writer,"target",step.Target);VectorJson(writer,"direction",step.Direction);writer.WriteNumber("targetId",step.TargetId);writer.WriteNumber("startedTick",step.StartedTick);writer.WriteEndObject();}else writer.WriteNull("stepProgress");
        writer.WriteEndObject();writer.WriteNumber("structuralPending",session.PendingCount);
        if(session.PendingInput is {} input){writer.WriteStartObject("pendingInput");VectorJson(writer,"translation",input.Translation);writer.WriteBoolean("jump",input.Jump);writer.WriteEndObject();}else writer.WriteNull("pendingInput");
        writer.WriteStartArray("pendingTargets");foreach(var target in session.PendingKinematicTargets){writer.WriteStartObject();Owner(writer,target.Entity,target.Handle,session.GetColliderId(target.Entity),"Body");VectorJson(writer,"position",target.Position);writer.WriteEndObject();}writer.WriteEndArray();
        writer.WriteEndObject();writer.Flush();return DevelopmentFormat.Utf8.GetString(stream.ToArray());
    }
    public string DefinitionsInspectJson()
    {
        var world=session.Physics;var owners=session.PhysicsBindings.ToDictionary(b=>b.ColliderId,b=>session.Get(b.EntityId));
        using var stream=new MemoryStream();using var writer=new Utf8JsonWriter(stream);writer.WriteStartObject();writer.WriteStartArray("bodies");
        foreach(var body in world.Bodies)
        {
            var d=body.State.Definition;var entity=owners[d.Id];writer.WriteStartObject();Owner(writer,entity.Id,entity.Handle,d.Id,(body.Geometry?.ShapeKind??(RigidGeometryKind)d.Shape).ToString());
            VectorJson(writer,"dimensions",d.Dimensions);writer.WriteNumber("massRaw",d.MassRaw);writer.WriteBoolean("static",body.IsStatic);writer.WriteBoolean("kinematic",body.IsKinematic);writer.WriteBoolean("pinned",entity.Id==MutableControllerScene.ActorEntity);
            var inertia=RigidShapeMassProperties.BodyInertia(body);writer.WriteNumber("inertiaXXRaw",inertia.M11Raw);writer.WriteNumber("inertiaYYRaw",inertia.M22Raw);writer.WriteNumber("inertiaZZRaw",inertia.M33Raw);writer.WriteEndObject();
        }
        writer.WriteEndArray();writer.WriteStartArray("terrain");
        foreach(var plane in world.Planes){var entity=owners[plane.Id];writer.WriteStartObject();Owner(writer,entity.Id,entity.Handle,plane.Id,"Plane");VectorJson(writer,"normal",plane.Normal);writer.WriteNumber("offsetRaw",plane.OffsetRaw);writer.WriteEndObject();}
        foreach(var mesh in world.Meshes){var entity=owners[mesh.Id];writer.WriteStartObject();Owner(writer,entity.Id,entity.Handle,mesh.Id,"Mesh");VectorJson(writer,"position",mesh.Position);writer.WriteString("cookHash",mesh.Mesh.AssetHash);writer.WriteNumber("triangleCount",mesh.Mesh.Triangles.Length);writer.WriteString("sidedness",mesh.Mesh.Sidedness.ToString());VectorJson(writer,"boundsMin",mesh.Mesh.Bounds.Min);VectorJson(writer,"boundsMax",mesh.Mesh.Bounds.Max);writer.WriteEndObject();}
        writer.WriteEndArray();writer.WriteEndObject();writer.Flush();return DevelopmentFormat.Utf8.GetString(stream.ToArray());
    }
    private static void Owner(Utf8JsonWriter writer,Engine.Contracts.EntityId entity,EcsEntityHandle handle,uint id,string kind)
    {writer.WriteString("entity",entity.ToString());writer.WriteNumber("index",handle.Index);writer.WriteNumber("generation",handle.Generation);writer.WriteNumber("id",id);writer.WriteString("kind",kind);}
    private static void VectorJson(Utf8JsonWriter writer,string prefix,PhysicsVector3 v){writer.WriteNumber(prefix+"XRaw",v.XRaw);writer.WriteNumber(prefix+"YRaw",v.YRaw);writer.WriteNumber(prefix+"ZRaw",v.ZRaw);}
}
