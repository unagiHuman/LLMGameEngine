using System.Numerics;
using System.Text.Json.Serialization;

namespace Engine.Rendering;

/// <summary>One typed numerical value in an instance attribute stream. Components beyond the declared type are zero.</summary>
public readonly record struct ForwardInstanceAttribute(string Name, ShaderValueType Type, Vector4 Value);

internal readonly record struct BoundRetainedShadowCaster(int MaterialIndex, int MeshIndex);
internal sealed record RetainedDrawOptions(uint? Layers, BoundRetainedShadowCaster? ShadowCaster);

// Runtime metadata for rows that share one position in the transparent draw queue.
internal sealed record TransparentInstanceBatch(uint FirstObjectId, Vector3 SortPosition);

public sealed partial record ForwardInstance
{
    private readonly IReadOnlyList<ForwardInstanceAttribute>? instanceAttributes;

    /// <summary>Optional finite, nonnegative linear RGB multiplier. Values above one brighten the material; alpha is unchanged.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Vector3? InstanceColor { get; init; }

    /// <summary>Optional named values for this instance. The instance owns a copy of the list.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ForwardInstanceAttribute>? InstanceAttributes
    {
        get => instanceAttributes;
        init => instanceAttributes = value is { Count: > 0 } ? Array.AsReadOnly(value.ToArray()) : null;
    }

    internal IReadOnlyList<ForwardInstanceAttribute>? OwnedInstanceAttributes { init => instanceAttributes = value; }
    internal const int MaximumInstanceAttributes = 4;
    internal bool BatchInstance { get; init; }
    internal TransparentInstanceBatch? TransparentBatch { get; init; }
    internal RetainedDrawOptions? RetainedDraw { get; init; }
    internal uint? RetainedLayers => RetainedDraw?.Layers;
    internal BoundRetainedShadowCaster? RetainedShadow => RetainedDraw?.ShadowCaster;
    internal int ShadowMeshIndex => RetainedShadow?.MeshIndex ?? MeshIndex;
    internal int ShadowMaterialIndex => RetainedShadow?.MaterialIndex ?? MaterialIndex;
    internal RetainedInstanceSet.GeometryReceipt? RetainedGeometry { get; init; }
    internal bool HasInstanceValues => InstanceColor is not null || instanceAttributes is not null || BatchInstance;
    internal int InstanceAttributeBytes => (instanceAttributes?.Count ?? 0) * 16;

    internal static void ValidateTint(string id, Vector3 tint)
    {
        if (!RenderMath.Finite(tint) || Vector3.Min(tint, Vector3.Zero) != Vector3.Zero)
            throw new RenderContractException("INSTANCE_COLOR_VALUE", $"Instance '{id}' requires finite, nonnegative linear RGB. Use values greater than 1 for HDR tint, or a named InstanceAttribute for signed shader data.");
    }

    internal void ValidateInstanceValues(bool deviceBudget = false)
        => ValidateInstanceValues(SourceEntityId, InstanceColor, instanceAttributes, deviceBudget);

    internal static void ValidateInstanceValues(string SourceEntityId, Vector3? InstanceColor,
        IReadOnlyList<ForwardInstanceAttribute>? instanceAttributes, bool deviceBudget = false)
    {
        if (InstanceColor is { } tint) ValidateTint(SourceEntityId, tint);
        if (instanceAttributes is null) return;
        if (!deviceBudget && instanceAttributes.Count > MaximumInstanceAttributes)
            throw new RenderContractException("INSTANCE_ATTRIBUTE_CAPACITY", $"Instance '{SourceEntityId}' has {instanceAttributes.Count} attributes, maximum {MaximumInstanceAttributes}.");
        for (int i = 0; i < instanceAttributes.Count; i++)
        {
            var value = instanceAttributes[i];
            ForwardAttribute.ValidateName(value.Name);
            for (int before = 0; before < i; before++)
                if (instanceAttributes[before].Name == value.Name)
                    throw new RenderContractException("INSTANCE_ATTRIBUTE_VALUE", $"Instance '{SourceEntityId}' has duplicate attribute '{value.Name}'.");
            if (!RenderMath.Finite(value.Value) || !(value.Type switch
                {
                    ShaderValueType.Float => value.Value.Y == 0 && value.Value.Z == 0 && value.Value.W == 0,
                    ShaderValueType.Float2 => value.Value.Z == 0 && value.Value.W == 0,
                    ShaderValueType.Float3 => value.Value.W == 0,
                    ShaderValueType.Float4 => true,
                    _ => false
                }))
                throw new RenderContractException("INSTANCE_ATTRIBUTE_VALUE", $"Instance '{SourceEntityId}' attribute '{value.Name}' has an invalid value or type.");
        }
    }
}
