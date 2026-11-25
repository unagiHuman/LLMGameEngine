using System.Collections.ObjectModel;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Engine.Rendering;

/// <summary>Three.js-style local light falloff. A zero distance removes the range cutoff.</summary>
public readonly record struct ForwardLightFalloff(float Distance, float Decay = 2, float? Penumbra = null)
{
    internal void Validate(RenderLight light)
    {
        if (light.Type == RenderLightType.Directional || !float.IsFinite(Distance) || Distance < 0 ||
            !float.IsFinite(Decay) || Decay < 0 || Penumbra is { } p &&
            (light.Type != RenderLightType.Spot || !float.IsFinite(p) || p is < 0 or > 1))
            throw new RenderContractException("FORWARD_LIGHT_FALLOFF", $"Invalid distance, decay, or penumbra for light '{light.Id}'.");
    }
}

/// <summary>Linear sky and ground irradiance with an upward axis in world space.</summary>
public sealed class RenderHemisphereLight
{
    public Vector3 SkyColor { get; }
    public Vector3 GroundColor { get; }
    public float Intensity { get; }
    public Vector3 Direction { get; }

    public RenderHemisphereLight(Vector3 skyColor, Vector3 groundColor, float intensity = 1, Vector3? direction = null)
        : this(skyColor, groundColor, intensity, direction ?? Vector3.UnitY, false) { }

    private RenderHemisphereLight(Vector3 skyColor, Vector3 groundColor, float intensity, Vector3 direction, bool preserveDirection)
    {
        if (!ValidColor(skyColor) || !ValidColor(groundColor) || !float.IsFinite(intensity) || intensity < 0 ||
            !RenderMath.Finite(skyColor * intensity) || !RenderMath.Finite(groundColor * intensity))
            throw new RenderContractException("FORWARD_HEMISPHERE_COLOR", "Supply finite, nonnegative linear colors and intensity.");
        float lengthSquared = direction.LengthSquared();
        if (!float.IsFinite(lengthSquared) || lengthSquared <= 0 || (preserveDirection && MathF.Abs(lengthSquared - 1) > 1e-5f))
            throw new RenderContractException("FORWARD_HEMISPHERE_DIRECTION", "Supply a finite, nonzero hemisphere axis.");
        SkyColor = skyColor;
        GroundColor = groundColor;
        Intensity = intensity;
        Direction = preserveDirection ? direction : Vector3.Normalize(direction);
    }

    private static bool ValidColor(Vector3 color) => RenderMath.Finite(color) && color.X >= 0 && color.Y >= 0 && color.Z >= 0;

    internal static RenderHemisphereLight Restore(Vector3 sky, Vector3 ground, float intensity, Vector3 direction)
        => new(sky, ground, intensity, direction, true);
}

/// <summary>Owns additional standard Forward lights without changing the camera's existing lighting.</summary>
public sealed class ForwardSceneLighting
{
    private readonly Vector4[] parameters;
    public RenderLighting DirectLights { get; }
    public RenderHemisphereLight? Hemisphere { get; }
    public IReadOnlyDictionary<string, ForwardLightFalloff> Falloff { get; }
    public const int MaximumLocalShadows = 4;
    public IReadOnlyDictionary<string, ForwardLightShadow> LocalShadows { get; }
    public int Count => DirectLights.Count + (Hemisphere is null ? 0 : 1);
    internal ReadOnlySpan<byte> BufferData => MemoryMarshal.AsBytes(parameters.AsSpan());

    public ForwardSceneLighting(RenderLighting directLights, RenderHemisphereLight? hemisphere = null,
        IReadOnlyDictionary<string, ForwardLightFalloff>? falloff = null) : this(directLights, hemisphere, falloff, null) { }

    public ForwardSceneLighting(RenderLighting directLights, RenderHemisphereLight? hemisphere,
        IReadOnlyDictionary<string, ForwardLightFalloff>? falloff, IReadOnlyDictionary<string, ForwardLightShadow>? localShadows)
    {
        ArgumentNullException.ThrowIfNull(directLights);
        DirectLights = directLights;
        Hemisphere = hemisphere;
        long bytes = 16L + Count * 64L;
        if (Count > (directLights.DeviceBudget is null ? RenderLighting.MaximumLights : 16_777_216))
            throw new RenderContractException("RENDER_LIGHT_CAPACITY");
        directLights.DeviceBudget?.ValidateInput(bytes);
        var orderedLights = directLights.Lights;
        var byId = orderedLights.ToDictionary(light => light.Id, StringComparer.Ordinal);
        var values = new Dictionary<string, ForwardLightFalloff>(StringComparer.Ordinal);
        if (falloff is not null)
        {
            foreach (var (id, value) in falloff)
            {
                if (!byId.TryGetValue(id, out var light))
                    throw new RenderContractException("FORWARD_LIGHT_FALLOFF", $"Light '{id}' is missing from the scene light set.");
                value.Validate(light);
                values.Add(id, value);
            }
        }
        Falloff = new ReadOnlyDictionary<string, ForwardLightFalloff>(values);
        if (localShadows?.Count > MaximumLocalShadows)
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_CAPACITY", $"At most {MaximumLocalShadows} point and spot shadow lights may be used together.");
        var shadows = new Dictionary<string, ForwardLightShadow>(StringComparer.Ordinal);
        if (localShadows is not null)
        {
            foreach (var light in orderedLights)
                if (localShadows.TryGetValue(light.Id, out var value))
                {
                    if (value is null) throw new RenderContractException("FORWARD_LOCAL_SHADOW_PROJECTION", $"Light '{light.Id}' requires shadow settings.");
                    value.Validate(light);
                    shadows.Add(light.Id, value);
                }
            if (shadows.Count != localShadows.Count)
                throw new RenderContractException("FORWARD_LOCAL_SHADOW_LIGHT_ID", "A local shadow refers to a missing Forward light.");
        }
        LocalShadows = new ReadOnlyDictionary<string, ForwardLightShadow>(shadows);
        parameters = new Vector4[1 + Count * 4];
        parameters[0].X = Count;
        int offset = 1;
        int shadowIndex = 0;
        foreach (var light in orderedLights)
        {
            if (light.CastShadow)
                throw new RenderContractException("FORWARD_LIGHT_SHADOW_UNSUPPORTED", $"Additional light '{light.Id}' requests a shadow map. The camera's directional shadow remains available.");
            if (!RenderMath.Finite(light.LinearColor * light.Intensity))
                throw new RenderContractException("FORWARD_LIGHT_RADIANCE", $"Light '{light.Id}' has nonfinite scaled color.");
            float inner = light.InnerRadians;
            float decay = 2;
            float distance = light.Range;
            if (values.TryGetValue(light.Id, out var settings))
            {
                distance = settings.Distance;
                decay = settings.Decay;
                if (settings.Penumbra is { } penumbra) inner = light.OuterRadians * (1 - penumbra);
            }
            parameters[offset++] = new(light.Position, (float)light.Type);
            parameters[offset++] = new(light.Direction, distance);
            parameters[offset++] = new(light.LinearColor * light.Intensity, decay);
            parameters[offset++] = new(MathF.Cos(light.OuterRadians), MathF.Cos(inner), shadows.ContainsKey(light.Id) ? ++shadowIndex : 0, 0);
        }
        if (hemisphere is not null)
        {
            parameters[offset] = new(hemisphere.GroundColor * hemisphere.Intensity, 3);
            parameters[offset + 1] = new(hemisphere.Direction, 0);
            parameters[offset + 2] = new(hemisphere.SkyColor * hemisphere.Intensity, 0);
        }
    }

    internal void ValidateBudget(RenderBudgetPolicy? sceneBudget)
    {
        if (Count > RenderLighting.MaximumLights && sceneBudget is null)
            throw new RenderContractException("RENDER_LIGHT_DEVICE_BUDGET_REQUIRED", "Declare a scene DeviceBudget for more than 16 Forward lights.");
        sceneBudget?.ValidateInput(BufferData.Length);
    }
}
