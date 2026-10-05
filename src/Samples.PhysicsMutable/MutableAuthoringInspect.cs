using System.Text.Json;
using Engine.Physics;

namespace Samples.PhysicsMutable;

public sealed partial class PhysicsMutableGame
{
    /// <summary>Compact read-only raw definitions. Mesh vertex payloads remain in owned Session/Game saves.</summary>
    public string AuthoringInspectJson()
    {
        RequireAuthoringProfile(); var physics = session.Physics;
        var owners = session.PhysicsBindings.ToDictionary(b => b.ColliderId, b => session.Get(b.EntityId));
        using var stream = new MemoryStream(); using var writer = new Utf8JsonWriter(stream);
        void Owner(uint id, string kind)
        {
            var owner = owners[id]; writer.WriteNumber("id", id); writer.WriteString("kind", kind);
            writer.WriteString("entity", owner.Id.ToString()); writer.WriteNumber("index", owner.Handle.Index);
            writer.WriteNumber("generation", owner.Handle.Generation);
        }
        writer.WriteStartObject(); writer.WriteStartArray("bodies");
        foreach (var body in physics.Bodies)
        {
            var d = body.State.Definition; writer.WriteStartObject(); Owner(d.Id, (body.Geometry?.ShapeKind ?? (RigidGeometryKind)d.Shape).ToString());
            WriteJsonVector(writer, "dimensions", d.Dimensions); writer.WriteNumber("massRaw", d.MassRaw);
            writer.WriteBoolean("static", body.IsStatic); writer.WriteBoolean("kinematic", body.IsKinematic);
            writer.WriteBoolean("continuous", physics.ContinuousBodies.Contains(d.Id));
            writer.WriteBoolean("pinned", MutableScene.IsPinned(owners[d.Id].Id));
            var inertia = RigidShapeMassProperties.BodyInertia(body);
            writer.WriteNumber("inertiaXXRaw", inertia.M11Raw); writer.WriteNumber("inertiaYYRaw", inertia.M22Raw); writer.WriteNumber("inertiaZZRaw", inertia.M33Raw);
            writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteStartArray("terrain");
        foreach (var plane in physics.Planes)
        {
            writer.WriteStartObject(); Owner(plane.Id, "Plane"); WriteJsonVector(writer, "normal", plane.Normal);
            writer.WriteNumber("offsetRaw", plane.OffsetRaw); writer.WriteEndObject();
        }
        foreach (var mesh in physics.Meshes)
        {
            writer.WriteStartObject(); Owner(mesh.Id, "Mesh"); WriteJsonVector(writer, "position", mesh.Position);
            writer.WriteString("cookHash", mesh.Mesh.AssetHash); writer.WriteNumber("triangleCount", mesh.Mesh.Triangles.Length);
            writer.WriteString("sidedness", mesh.Mesh.Sidedness.ToString());
            WriteJsonVector(writer, "boundsMin", mesh.Mesh.Bounds.Min); WriteJsonVector(writer, "boundsMax", mesh.Mesh.Bounds.Max);
            writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteEndObject(); writer.Flush(); return Engine.Development.DevelopmentFormat.Utf8.GetString(stream.ToArray());
    }
}
