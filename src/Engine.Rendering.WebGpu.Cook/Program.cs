using System.Text.Json;
using System.Text.RegularExpressions;
using Engine.Rendering;
using Engine.Rendering.WebGpu.Cook;

try
{
    if (args.Length == 0 || args[0] is not ("cook" or "verify" or "verify-sample-reuse" or "verify-compute-reuse" or "verify-image-filter-tiling" or "verify-native-predicate-reuse" or "verify-screen-tile-classification" or "verify-zero-interval-reuse" or "verify-sample-specialization" or "verify-volume-resolution" or "verify-fixed-field-lod" or "verify-geometry-distance-lod" or "verify-geometry-topology-lod" or "verify-layer-raster-projection"))
        throw new ArgumentException("Usage: cook --source <slang> --entry <identifier> --stage vertex|fragment|compute --compiler <slangc> --cache <directory> --output <directory> [--name <identifier>] [--source-root <directory>] [--native-bridge <DLL>] | verify --repository <directory> --compiler <slangc> --output <new directory> [--native-bridge <DLL>] | verify-sample-reuse|verify-compute-reuse|verify-image-filter-tiling|verify-native-predicate-reuse|verify-screen-tile-classification|verify-zero-interval-reuse|verify-sample-specialization|verify-volume-resolution --output <new directory> [--compiler <slangc>] [--native-bridge <DLL>]");
    var options = new Dictionary<string, string>(StringComparer.Ordinal);
    for (int i = 1; i < args.Length; i += 2)
    {
        if (i + 1 >= args.Length || !args[i].StartsWith("--", StringComparison.Ordinal) || !options.TryAdd(args[i][2..], args[i + 1]))
            throw new ArgumentException("Arguments must be unique --name value pairs.");
    }
    string Required(string name) => options.TryGetValue(name, out string? value) ? value : throw new ArgumentException("Missing --" + name);
    if (args[0] == "verify-geometry-topology-lod")
    {
        if (options.Keys.Any(key => key is not ("output" or "compiler" or "native-bridge" or "fixtures"))) throw new ArgumentException("Unknown geometry topology verification argument.");
        await WebGpuGeometryTopologyLodVerification.RunAsync(Required("output"),Required("fixtures"),options.GetValueOrDefault("compiler"),options.GetValueOrDefault("native-bridge"));
        return 0;
    }
    if (args[0] == "verify-layer-raster-projection")
    {
        if (options.Keys.Any(key => key != "output")) throw new ArgumentException("Unknown layer raster projection verification argument.");
        await WebGpuLayerRasterProjectionVerification.RunAsync(Required("output"));
        return 0;
    }
    if (args[0] == "verify-geometry-distance-lod")
    {
        if (options.Keys.Any(key => key is not ("output" or "compiler" or "native-bridge" or "fixtures"))) throw new ArgumentException("Unknown geometry distance verification argument.");
        await WebGpuGeometryDistanceLodVerification.RunAsync(Required("output"), Required("fixtures"), options.GetValueOrDefault("compiler"), options.GetValueOrDefault("native-bridge"));
        return 0;
    }
    if (args[0] == "verify-fixed-field-lod")
    {
        if (options.Keys.Any(key => key is not ("output" or "compiler" or "native-bridge" or "fixtures"))) throw new ArgumentException("Unknown fixed field verification argument.");
        await WebGpuFixedFieldLodVerification.RunAsync(Required("output"), options.GetValueOrDefault("compiler"), options.GetValueOrDefault("native-bridge"), options.GetValueOrDefault("fixtures"));
        return 0;
    }
    if (args[0] == "verify-volume-resolution")
    {
        if (options.Keys.Any(key => key is not ("output" or "compiler" or "native-bridge"))) throw new ArgumentException("Unknown volume resolution verification argument.");
        await WebGpuVolumeResolutionVerification.RunAsync(Required("output"), options.GetValueOrDefault("compiler"), options.GetValueOrDefault("native-bridge"));
        return 0;
    }
    if (args[0] == "verify-sample-specialization")
    {
        if (options.Keys.Any(key => key is not ("output" or "compiler" or "native-bridge"))) throw new ArgumentException("Unknown immutable sampling verification argument.");
        await WebGpuSampleSpecializationVerification.RunAsync(Required("output"), options.GetValueOrDefault("compiler"), options.GetValueOrDefault("native-bridge"));
        return 0;
    }
    if (args[0] == "verify-zero-interval-reuse")
    {
        if (options.Keys.Any(key => key is not ("output" or "compiler" or "native-bridge"))) throw new ArgumentException("Unknown zero interval verification argument.");
        await WebGpuZeroIntervalReuseVerification.RunAsync(Required("output"), options.GetValueOrDefault("compiler"), options.GetValueOrDefault("native-bridge"));
        return 0;
    }
    if (args[0] == "verify-screen-tile-classification")
    {
        if (options.Keys.Any(key => key is not ("output" or "compiler" or "native-bridge"))) throw new ArgumentException("Unknown screen tile verification argument.");
        await WebGpuScreenTileClassificationVerification.RunAsync(Required("output"), options.GetValueOrDefault("compiler"), options.GetValueOrDefault("native-bridge"));
        return 0;
    }
    if (args[0] == "verify-native-predicate-reuse")
    {
        if (options.Keys.Any(key => key is not ("output" or "compiler" or "native-bridge"))) throw new ArgumentException("Unknown Native predicate verification argument.");
        await WebGpuNativePredicateReuseVerification.RunAsync(Required("output"), options.GetValueOrDefault("compiler"), options.GetValueOrDefault("native-bridge"));
        return 0;
    }
    if (args[0] == "verify-image-filter-tiling")
    {
        if (options.Keys.Any(key => key is not ("output" or "compiler" or "native-bridge"))) throw new ArgumentException("Unknown image filter verification argument.");
        await WebGpuImageFilterTilingVerification.RunAsync(Required("output"), options.GetValueOrDefault("compiler"), options.GetValueOrDefault("native-bridge"));
        return 0;
    }
    if (args[0] == "verify-sample-reuse")
    {
        if (options.Keys.Any(key => key is not ("output" or "compiler" or "native-bridge"))) throw new ArgumentException("Unknown sample verification argument.");
        await WebGpuSampleReadReuseVerification.RunAsync(Required("output"), options.GetValueOrDefault("compiler"), options.GetValueOrDefault("native-bridge"));
        return 0;
    }
    if (args[0] == "verify-compute-reuse")
    {
        if (options.Keys.Any(key => key is not ("output" or "compiler" or "native-bridge"))) throw new ArgumentException("Unknown compute verification argument.");
        await WebGpuComputeValueReuseVerification.RunAsync(Required("output"), options.GetValueOrDefault("compiler"), options.GetValueOrDefault("native-bridge"));
        return 0;
    }
    if (args[0] == "verify")
    {
        await WebGpuShaderVerification.RunAsync(Required("repository"), Required("compiler"), Required("output"), options.GetValueOrDefault("native-bridge"));
        return 0;
    }
    string[] accepted = ["source", "entry", "stage", "compiler", "cache", "output", "name", "source-root", "native-bridge"];
    if (options.Keys.Any(k => !accepted.Contains(k, StringComparer.Ordinal))) throw new ArgumentException("Unknown cook argument.");
    if (!Enum.TryParse(Required("stage"), true, out ShaderStage stage) || !Enum.IsDefined(stage)) throw new ArgumentException("Unknown --stage.");
    string name = options.GetValueOrDefault("name", "shader");
    if (!Regex.IsMatch(name, @"^[A-Za-z0-9_-]{1,128}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2))) throw new ArgumentException("Invalid artifact name.");
    var request = WebGpuShaderInputs.FromFile(Required("source"), Required("entry"), stage, options.GetValueOrDefault("source-root"));
    using var cooker = new WebGpuShaderCooker(Required("compiler"), Required("cache"), options.GetValueOrDefault("native-bridge"));
    WebGpuShaderResult result = await cooker.CookAsync(request);
    WebGpuShaderCliReceipt receipt = WebGpuShaderArtifacts.Write(result, Required("output"), name);
    Console.WriteLine(JsonSerializer.Serialize(receipt, WebGpuShaderJson.Default.WebGpuShaderCliReceipt));
    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}
