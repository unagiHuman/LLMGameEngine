using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Core;
using Engine.Runner.Verification;

if (args is ["--help"])
{
    Console.WriteLine("Engine.Runner --smoke | --numeric-probe <fixturepath>");
    return 0;
}

if (args is ["--numeric-probe", var fixturePath])
{
    return NumericProbe.Execute(fixturePath);
}

if (args is not ["--smoke"])
{
    Console.Error.WriteLine("Usage: Engine.Runner --smoke | --numeric-probe <fixturepath>");
    return 2;
}

var engineName = EngineBootstrap.Start();
var mode = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT";
var startup = new StartupReport(
    "engine.core.started",
    engineName,
    "bootstrap",
    mode,
    RuntimeInformation.RuntimeIdentifier,
    RuntimeInformation.ProcessArchitecture.ToString(),
    Environment.Version.ToString(),
    RuntimeFeature.IsDynamicCodeSupported);

Console.WriteLine(JsonSerializer.Serialize(startup, StartupJsonContext.Default.StartupReport));
return 0;

internal sealed record StartupReport(
    string Event,
    string Engine,
    string Stage,
    string Mode,
    string RuntimeIdentifier,
    string Architecture,
    string RuntimeVersion,
    bool DynamicCodeSupported);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(StartupReport))]
internal partial class StartupJsonContext : JsonSerializerContext;
