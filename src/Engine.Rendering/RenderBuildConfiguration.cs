namespace Engine.Rendering;

/// <summary>Owned source-game configuration for a static build. Without an explicit scope, desktop callers retain normal environment behavior.</summary>
public static class RenderBuildConfiguration
{
    [ThreadStatic] private static IReadOnlyDictionary<string,string?>? values;
    // Target export must select this explicitly. An ordinary desktop process environment
    // cannot silently change the eager declaration contract.
    internal static bool UseScopedComputeDomains => values?.GetValueOrDefault("__ENGINE_RENDER_SCOPED_COMPUTE_DOMAINS") is "webgpu-scoped-v1" or "webgpu-scoped-v2" or "webgpu-scoped-v4";
    internal static bool UseScopedWaterColourDomain => values?.GetValueOrDefault("__ENGINE_RENDER_SCOPED_COMPUTE_DOMAINS") is "webgpu-scoped-v2" or "webgpu-scoped-v4";
    // v4 explicitly defines shared Signal shading only on front water. Older scopes retain
    // their eager callback evaluation and all-pixel authored normal/footprint values.
    internal static bool UseScopedWaterSignalShadingDomain => values?.GetValueOrDefault("__ENGINE_RENDER_SCOPED_COMPUTE_DOMAINS") is "webgpu-scoped-v4";
    // Explicit target-owned tessellation quality; an ordinary desktop environment cannot
    // change the authored mesh or Geometry/Motion layouts.
    internal static int GeometryGridDownsampleLevel => values?.GetValueOrDefault("__ENGINE_RENDER_GEOMETRY_GRID_DOWNSAMPLE") switch
    {
        null or "0" => 0,
        "1" => 1,
        "2" => 2,
        _ => throw new RenderContractException("BUILD_CONFIGURATION_GEOMETRY_GRID_DOWNSAMPLE")
    };
    // A process environment variable never activates this approximation on desktop.
    internal static bool UseGeometryDistanceLod => values?.GetValueOrDefault("__ENGINE_RENDER_GEOMETRY_DISTANCE_LOD") switch
    {
        null or "false" => false,
        "true" => true,
        _ => throw new RenderContractException("BUILD_CONFIGURATION_GEOMETRY_DISTANCE_LOD")
    };
    // Volume evaluation domains and termination are explicit target-owned policies. Process
    // environment variables alone never alter the desktop declaration or validation contract.
    internal static bool UseVolumeSpatialSkipping => values?.GetValueOrDefault("__ENGINE_RENDER_VOLUME_SPACE_SKIP") switch
    {
        null or "false" => false,
        "true" => true,
        _ => throw new RenderContractException("BUILD_CONFIGURATION_VOLUME_SPACE_SKIP")
    };
    internal static float VolumeTransmittanceCutoff
    {
        get
        {
            string? value = values?.GetValueOrDefault("__ENGINE_RENDER_VOLUME_TRANSMITTANCE_CUTOFF");
            if (value is null) return 0f;
            if (!float.TryParse(value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out float cutoff)
                || !float.IsFinite(cutoff) || cutoff < 0f || cutoff > .01f)
                throw new RenderContractException("BUILD_CONFIGURATION_VOLUME_TRANSMITTANCE_CUTOFF");
            return cutoff;
        }
    }
    // A source export owns this explicit approximation policy. Do not use the process
    // environment here: an ordinary desktop build must retain its authored resolution.
    internal static VolumeTransportResolutionOptions ResolveVolumeTransportResolution(VolumeTransportResolutionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options); options.Validate();
        if (values is null || !values.TryGetValue("__ENGINE_RENDER_VOLUME_DOWNSAMPLE", out string? value)) return options;
        int level = value switch { "0" => 0, "1" => 1, "2" => 2, "3" => 3,
            _ => throw new RenderContractException("BUILD_CONFIGURATION_VOLUME_DOWNSAMPLE") };
        // A transport already owns its effective extent. Reconstruction of that returned
        // options record must not silently acquire a different extent in a nested scope.
        return options.OwnedDownsampleLevel == options.DownsampleLevel ? options
            : options with { DownsampleLevel = level, OwnedDownsampleLevel = level };
    }
    public static string? GetEnvironmentVariable(string name) => values is {} owned?owned.GetValueOrDefault(name):Environment.GetEnvironmentVariable(name);
    public static IDisposable Own(IReadOnlyDictionary<string,string?> configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);var previous=values;
        values=configuration.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
        return new Scope(previous,Environment.CurrentManagedThreadId);
    }
    private sealed class Scope(IReadOnlyDictionary<string,string?>? previous,int thread):IDisposable
    {
        private bool disposed;
        public void Dispose()
        {if(disposed)return;if(thread!=Environment.CurrentManagedThreadId)throw new RenderContractException("BUILD_CONFIGURATION_THREAD");values=previous;disposed=true;}
    }
}
