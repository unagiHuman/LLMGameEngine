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
    public RenderHemisphereLight? Hemisphere => Hemispheres.Count == 0 ? null : Hemispheres[0];
    public IReadOnlyList<RenderHemisphereLight> Hemispheres { get; }
    public IReadOnlyDictionary<string, ForwardLightFalloff> Falloff { get; }
    public const int MaximumLocalShadows = 4;
    internal int ShadowWidth { get; }
    internal int ShadowHeight { get; }
    public IReadOnlyDictionary<string, ForwardLightShadow> LocalShadows { get; }
    /// <summary>Color maps projected along spotlights. They can be used with or without shadow maps.</summary>
    public IReadOnlyDictionary<string, Texture2DAsset> SpotCookies { get; }
    public const int MaximumRectAreaLights = 8;
    private const int RectLookupVectors = 2 * 64 * 64;
    private static readonly Lazy<byte[]> RectLookup = new(() =>
    {
        using var stream = typeof(ForwardSceneLighting).Assembly.GetManifestResourceStream("llmge/three-r187-ltc.bin")
            ?? throw new InvalidOperationException("Missing r187 LTC data.");
        var bytes = new byte[RectLookupVectors * 16];
        stream.ReadExactly(bytes);
        return bytes;
    });
    internal static void PrepareRectLookup() => _ = RectLookup.Value;
    public IReadOnlyList<RenderRectAreaLight> RectAreaLights { get; }
    private int PunctualAndHemisphereCount => DirectLights.Count + Hemispheres.Count;
    public int Count => PunctualAndHemisphereCount + RectAreaLights.Count;
    internal ReadOnlySpan<byte> BufferData => MemoryMarshal.AsBytes(parameters.AsSpan());

    public ForwardSceneLighting(RenderLighting directLights, RenderHemisphereLight? hemisphere = null,
        IReadOnlyDictionary<string, ForwardLightFalloff>? falloff = null) : this(directLights, hemisphere, falloff, null) { }

    public ForwardSceneLighting(RenderLighting directLights, RenderHemisphereLight? hemisphere,
        IReadOnlyDictionary<string, ForwardLightFalloff>? falloff, IReadOnlyDictionary<string, ForwardLightShadow>? localShadows)
        : this(directLights, hemisphere, falloff, localShadows, null) { }

    public ForwardSceneLighting(RenderLighting directLights, RenderHemisphereLight? hemisphere,
        IReadOnlyDictionary<string, ForwardLightFalloff>? falloff, IReadOnlyDictionary<string, ForwardLightShadow>? localShadows,
        IReadOnlyDictionary<string, Texture2DAsset>? spotCookies)
        : this(directLights, hemisphere, falloff, localShadows, spotCookies, null) { }

    public ForwardSceneLighting(RenderLighting directLights, RenderHemisphereLight? hemisphere,
        IReadOnlyDictionary<string, ForwardLightFalloff>? falloff, IReadOnlyDictionary<string, ForwardLightShadow>? localShadows,
        IReadOnlyDictionary<string, Texture2DAsset>? spotCookies, IEnumerable<RenderRectAreaLight>? rectAreaLights)
        : this(directLights, falloff, localShadows, spotCookies, rectAreaLights, hemisphere is null ? [] : [hemisphere]) { }

    internal ForwardSceneLighting(RenderLighting directLights, IReadOnlyDictionary<string, ForwardLightFalloff>? falloff,
        IReadOnlyDictionary<string, ForwardLightShadow>? localShadows, IReadOnlyDictionary<string, Texture2DAsset>? spotCookies,
        IEnumerable<RenderRectAreaLight>? rectAreaLights, RenderHemisphereLight[] hemispheres,
        IReadOnlyDictionary<string, Vector4>? threeCascades = null)
    {
        ArgumentNullException.ThrowIfNull(directLights);
        DirectLights = directLights;
        Hemispheres = Array.AsReadOnly(hemispheres);
        int rectangleLimit = directLights.DeviceBudget is { } budget
            ? (int)Math.Min(16_777_216, budget.InputBytes / 64) : MaximumRectAreaLights;
        var rectangles = rectAreaLights?.Take(rectangleLimit + 1).ToArray() ?? [];
        if (rectangles.Length > rectangleLimit)
            throw new RenderContractException("FORWARD_RECT_AREA_CAPACITY", $"At most {rectangleLimit} rectangle lights per scene.");
        if (rectangles.Any(light => light is null)) throw new RenderContractException("FORWARD_RECT_AREA_VALUE");
        RectAreaLights = System.Array.AsReadOnly(rectangles.OrderBy(light => light.Id, StringComparer.Ordinal).ToArray());
        if (Count > (directLights.DeviceBudget is null ? RenderLighting.MaximumLights : 16_777_216))
            throw new RenderContractException("RENDER_LIGHT_CAPACITY");
        var orderedLights = directLights.Lights;
        var byId = orderedLights.ToDictionary(light => light.Id, StringComparer.Ordinal);
        if (rectangles.Any(light => byId.ContainsKey(light.Id)) ||
            rectangles.Select(light => light.Id).Distinct(StringComparer.Ordinal).Count() != rectangles.Length)
            throw new RenderContractException("RENDER_LIGHT_DUPLICATE_ID");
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
        if (directLights.DeviceBudget is null && localShadows?.Count > MaximumLocalShadows)
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_CAPACITY", $"At most {MaximumLocalShadows} lights may share the Forward shadow array.");
        var shadows = new Dictionary<string, ForwardLightShadow>(StringComparer.Ordinal);
        if (localShadows is not null)
        {
            foreach (var light in orderedLights)
                if (localShadows.TryGetValue(light.Id, out var value))
                {
                    if (value is null) throw new RenderContractException("FORWARD_LOCAL_SHADOW_PROJECTION", $"Light '{light.Id}' requires shadow settings.");
                    value.Validate(light, directLights.DeviceBudget is not null);
                    ShadowWidth = Math.Max(ShadowWidth, value.MapSize);
                    ShadowHeight = Math.Max(ShadowHeight, value.MapHeight);
                    shadows.Add(light.Id, value);
                }
            if (shadows.Count != localShadows.Count)
                throw new RenderContractException("FORWARD_LOCAL_SHADOW_LIGHT_ID", "A local shadow refers to a missing Forward light.");
        }
        LocalShadows = new ReadOnlyDictionary<string, ForwardLightShadow>(shadows);
        var cookies = new Dictionary<string, Texture2DAsset>(StringComparer.Ordinal);
        int cookieOffset = 1 + Count * 4;
        long vectors = cookieOffset;
        if (spotCookies is not null)
        {
            foreach (var (id, texture) in spotCookies)
            {
                if (!byId.TryGetValue(id, out var spot) || spot.Type != RenderLightType.Spot || spot.OuterRadians >= MathF.PI / 2)
                    throw new RenderContractException("FORWARD_SPOT_COOKIE_LIGHT", $"Cookie '{id}' requires a spot light with an outer angle below 90 degrees.");
                if (texture is null || texture.IsBlockCompressed || !texture.HasLegacySampler || texture.Address != TextureAddress.Clamp || texture.GenerateMips)
                    throw new RenderContractException("FORWARD_SPOT_COOKIE_SAMPLER", $"Cookie '{id}' requires an RGBA8 nearest or linear clamp texture without mipmaps.");
                vectors += 5 + (texture.LogicalBytes + 15L) / 16;
                cookies.Add(id, texture);
            }
            if (vectors > 16_777_216 || directLights.DeviceBudget is null && vectors * 16 > RenderBudgetPolicy.DefaultInputBytes)
                throw new RenderContractException("FORWARD_SPOT_COOKIE_BUDGET", "Spot cookie texels and projection must fit the Forward light buffer and input budget.");
        }
        SpotCookies = new ReadOnlyDictionary<string, Texture2DAsset>(cookies);
        int lookupOffset = (int)vectors;
        if (rectangles.Length > 0) vectors += RectLookupVectors;
        if (rectangles.Length > 0 && vectors > 16_777_216)
            throw new RenderContractException("FORWARD_RECT_AREA_BUDGET", "Forward light offsets must fit the existing buffer address range.");
        directLights.DeviceBudget?.ValidateInput(vectors * 16);
        parameters = new Vector4[(int)vectors];
        parameters[0] = new(PunctualAndHemisphereCount, rectangles.Length, rectangles.Length > 0 ? lookupOffset : 0, 0);
        int offset = 1;
        int shadowIndex = 0;
        // Header.w certifies a complete, non-overlapping sun in buffer order.
        // IDs are sorted lexically, so even a single CSM can be out of order.
        bool singleSun = threeCascades is not null && threeCascades.Count == directLights.Count;
        Vector4 previous = default;
        foreach (var light in orderedLights)
        {
            if (light.CastShadow && !shadows.ContainsKey(light.Id))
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
            // Directional lights use neither position nor distance. Store the normalized
            // interval, signed depth range (fade) and signed receiver group (soft PCF) there.
            var position = light.Position;
            if (threeCascades is not null && threeCascades.TryGetValue(light.Id, out var cascade))
            {
                position = new(cascade.X, cascade.Y, cascade.Z);
                distance = cascade.W;
                singleSun &= light.Type == RenderLightType.Directional && cascade.X == previous.Y &&
                    cascade.Y > cascade.X && cascade.Z > 0 &&
                    (offset == 1 || cascade.Z == previous.Z && cascade.W == previous.W);
                previous = cascade;
            }
            else singleSun = false;
            parameters[offset++] = new(position, (float)light.Type);
            parameters[offset++] = new(light.Direction, distance);
            parameters[offset++] = new(light.LinearColor * light.Intensity, decay);
            var cookie = cookies.GetValueOrDefault(light.Id);
            parameters[offset++] = new(MathF.Cos(light.OuterRadians), MathF.Cos(inner), shadows.ContainsKey(light.Id) ? ++shadowIndex : 0,
                cookie is null ? 0 : cookieOffset);
            if (cookie is not null)
                cookieOffset = PackCookie(cookieOffset, cookie, light, shadows.GetValueOrDefault(light.Id));
        }
        if (singleSun && previous.Y == 1) parameters[0].W = directLights.Count;
        foreach (var hemisphere in Hemispheres)
        {
            parameters[offset] = new(hemisphere.GroundColor * hemisphere.Intensity, 3);
            parameters[offset + 1] = new(hemisphere.Direction, 0);
            parameters[offset + 2] = new(hemisphere.SkyColor * hemisphere.Intensity, 0);
            offset += 4;
        }
        foreach (var light in RectAreaLights)
        {
            parameters[offset++] = new(light.Position, 0);
            parameters[offset++] = new(light.Right * (light.Width * .5f), 0);
            parameters[offset++] = new(light.Up * (light.Height * .5f), 0);
            parameters[offset++] = new(light.LinearColor * light.Intensity, 0);
        }
        if (rectangles.Length > 0)
            RectLookup.Value.AsSpan().CopyTo(MemoryMarshal.AsBytes(parameters.AsSpan(lookupOffset)));
    }

    private int PackCookie(int offset, Texture2DAsset texture, RenderLight light, ForwardLightShadow? shadow)
    {
        var projection = Matrix4x4.Transpose(ForwardLightShadow.SpotProjection(light, shadow?.Near ?? .5f, shadow?.Far ?? 500, shadow?.Aspect ?? 1));
        parameters[offset++] = new(texture.Width, texture.Height, texture.Filter == TextureFilter.Linear ? 1 : 0,
            texture.ColorSpace == TextureColorSpace.Srgb ? 1 : 0);
        parameters[offset++] = new(projection.M11, projection.M12, projection.M13, projection.M14);
        parameters[offset++] = new(projection.M21, projection.M22, projection.M23, projection.M24);
        parameters[offset++] = new(projection.M31, projection.M32, projection.M33, projection.M34);
        parameters[offset++] = new(projection.M41, projection.M42, projection.M43, projection.M44);
        texture.Mip(0).CopyTo(MemoryMarshal.AsBytes(parameters.AsSpan(offset)));
        return offset + (int)((texture.LogicalBytes + 15L) / 16);
    }

    internal void ValidateBudget(RenderBudgetPolicy? sceneBudget)
    {
        if (Count > RenderLighting.MaximumLights && sceneBudget is null)
            throw new RenderContractException("RENDER_LIGHT_DEVICE_BUDGET_REQUIRED", "Declare a scene DeviceBudget for more than 16 Forward lights.");
        sceneBudget?.ValidateInput(BufferData.Length);
    }
}
