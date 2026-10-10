using System.Text.Json;
using System.Text.RegularExpressions;
using Engine.Rendering;
using Engine.Rendering.WebGpu.Cook;

try
{
    if (args.Length == 0 || args[0] is not ("cook" or "verify"))
        throw new ArgumentException("Usage: cook --source <slang> --entry <identifier> --stage vertex|fragment|compute --compiler <slangc> --cache <directory> --output <directory> [--name <identifier>] [--source-root <directory>] [--native-bridge <DLL>] | verify --repository <directory> --compiler <slangc> --output <new directory> [--native-bridge <DLL>]");
    var options = new Dictionary<string, string>(StringComparer.Ordinal);
    for (int i = 1; i < args.Length; i += 2)
    {
        if (i + 1 >= args.Length || !args[i].StartsWith("--", StringComparison.Ordinal) || !options.TryAdd(args[i][2..], args[i + 1]))
            throw new ArgumentException("Arguments must be unique --name value pairs.");
    }
    string Required(string name) => options.TryGetValue(name, out string? value) ? value : throw new ArgumentException("Missing --" + name);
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
