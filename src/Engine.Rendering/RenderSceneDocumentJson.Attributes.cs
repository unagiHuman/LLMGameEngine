using System.Numerics;
using System.Text.Json;

namespace Engine.Rendering;

public static partial class RenderSceneDocumentJson
{
    private static Vector4[]? ReadStream(JsonElement parent, string name, int count, Action<long> charge)
    {
        if (parent.GetProperty(name).ValueKind == JsonValueKind.Null) return null;
        charge((long)count * 16);
        int length = checked(count * 4);
        var values = FloatArray(parent, name, length, length);
        var result = new Vector4[count];
        for (int i = 0; i < result.Length; i++)
            result[i] = new(values[i * 4], values[i * 4 + 1], values[i * 4 + 2], values[i * 4 + 3]);
        return result;
    }

    private static ForwardAttribute[] ReadAttributes(JsonElement parent, string key, int count, Action<long> charge, RenderBudgetPolicy? budget)
    {
        return Array(parent, key, 0, budget is null ? ForwardMesh.MaximumVertexAttributes : (int)Math.Min(int.MaxValue, budget.InputBytes / (16L * Math.Max(count, 1)))).Select(element =>
        {
            Fields(element, "name", "type", "values");
            string name = Text(element, "name");
            var type = EnumValue<ShaderValueType>(element, "type");
            var values = ReadStream(element, "values", count, charge)
                ?? throw new RenderContractException("SCENE_DOCUMENT_ATTRIBUTE_VALUES", name);
            foreach (var value in values)
                if (!(type switch
                {
                    ShaderValueType.Float => value.Y == 0 && value.Z == 0 && value.W == 0,
                    ShaderValueType.Float2 => value.Z == 0 && value.W == 0,
                    ShaderValueType.Float3 => value.W == 0,
                    ShaderValueType.Float4 => true,
                    _ => false
                }))
                    throw new RenderContractException("SCENE_DOCUMENT_ATTRIBUTE_TYPE", name);
            return ForwardAttribute.Restore(name, type, values);
        }).ToArray();
    }

    private static void WriteStream(Utf8JsonWriter writer, string name, ReadOnlySpan<Vector4> values)
    {
        if (values.IsEmpty) { writer.WriteNull(name); return; }
        writer.WriteStartArray(name);
        foreach (var value in values)
        {
            writer.WriteNumberValue(value.X);
            writer.WriteNumberValue(value.Y);
            writer.WriteNumberValue(value.Z);
            writer.WriteNumberValue(value.W);
        }
        writer.WriteEndArray();
    }

    private static void WriteAttributes(Utf8JsonWriter writer, string key, IReadOnlyList<ForwardAttribute> attributes)
    {
        writer.WriteStartArray(key);
        foreach (var attribute in attributes)
        {
            writer.WriteStartObject();
            writer.WriteString("name", attribute.Name);
            writer.WriteString("type", attribute.Type.ToString());
            WriteStream(writer, "values", attribute.Data);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static ForwardInstanceAttribute[] ReadInstanceAttributes(JsonElement instance, Action<long> charge, RenderBudgetPolicy? budget)
    {
        return Array(instance, "instanceAttributes", 0, budget is null ? ForwardInstance.MaximumInstanceAttributes : (int)Math.Min(int.MaxValue, budget.InputBytes / 16)).Select(element =>
        {
            Fields(element, "name", "type", "value");
            charge(16);
            return new ForwardInstanceAttribute(Text(element, "name"), EnumValue<ShaderValueType>(element, "type"),
                Vector4Value(element, "value"));
        }).ToArray();
    }

    private static void WriteInstanceAttributes(Utf8JsonWriter writer, ForwardInstance instance)
    {
        writer.WriteBoolean("batchInstance", instance.BatchInstance);
        if (instance.InstanceColor is { } tint) Numbers(writer, "instanceColor", [tint.X, tint.Y, tint.Z]);
        else writer.WriteNull("instanceColor");
        writer.WriteStartArray("instanceAttributes");
        foreach (var attribute in instance.InstanceAttributes ?? [])
        {
            writer.WriteStartObject();
            writer.WriteString("name", attribute.Name);
            writer.WriteString("type", attribute.Type.ToString());
            var value = attribute.Value;
            Numbers(writer, "value", [value.X, value.Y, value.Z, value.W]);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
}
