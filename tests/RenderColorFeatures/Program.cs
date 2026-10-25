using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

if (args.Length != 2 || args[0] != "--output") throw new ArgumentException("Usage: --output <new-directory>");
string outputDirectory = Path.GetFullPath(args[1]);
if (Directory.Exists(outputDirectory) || File.Exists(outputDirectory)) throw new IOException("OUTPUT_EXISTS");
Directory.CreateDirectory(outputDirectory);
int assertions = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException("FAILED: " + name);
    assertions++;
}
void RejectKey(Action action, string name)
{
    try { action(); }
    catch (RenderContractException error) when (error.Message == "AUTHORING_FEATURE_KEY") { assertions++; return; }
    throw new InvalidOperationException("Expected AUTHORING_FEATURE_KEY: " + name);
}

// These are declared CPU compilation facts. No selected GPU or GPU resource is used.
var capabilities = new RenderDeviceCapabilities("declared-feature-fixture", "1.3", true, true, true, true, true,
    4, 128u * 1024 * 1024, 256, 128, "D32", false);
using var cooker = new ShaderDevelopmentCooker(AppContext.BaseDirectory, Path.Combine(outputDirectory, "unused-cook"));
var job = new RenderAuthoringJob(cooker);
var contract = new RenderColorFeatureContract("test-feature", 1, "CPU composition fixture");
RenderAuthoringBuildResult Build(RenderColorFeatureStack stack) => job.Build(composer =>
{
    var geometry = composer.Forward("world", "scene", "view");
    return stack.Build(composer, geometry.Color);
}, RenderTargetCatalog.Profile("windows", standard: true), capabilities);
bool GraphIdentifier(string value) => value.Length is > 0 and <= 48
    && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

// Include the decimal prefix-width change and both sides of the existing 48-character limit.
foreach (var (slotLength, localLength, legacyLength) in new[]
    { (1, 1, 6), (9, 24, 37), (10, 24, 39), (24, 18, 47), (24, 19, 48), (24, 20, 49), (24, 24, 53) })
{
    string slot = new('s', slotLength), local = new('p', localLength);
    string legacy = "s" + slotLength.ToString(System.Globalization.CultureInfo.InvariantCulture) + "_" + slot + "_" + local;
    Check(legacy.Length == legacyLength, "fixture boundary length");
    var generated = new List<string>();
    var stack = new RenderColorFeatureStack().Use(slot, new Feature(contract, (context, input) =>
    {
        string id = context.Id(local);
        generated.Add(id);
        return context.Composer.Resources.Bloom(id, input);
    }));
    var first = Build(stack);
    Check(first.Succeeded, $"graph accepts slot={slotLength}/local={localLength}: " + string.Join(",", first.Diagnostics.Select(d => d.Code)));
    Check(GraphIdentifier(generated[0]), "generated identifier fits the unchanged Graph contract");
    Check(first.RequirePlan().Inspect().Any(pass => pass.Id == "user-" + generated[0]), "generated identifier reaches the actual public graph");
    if (legacyLength <= 48) Check(generated[0] == legacy, "valid legacy identifiers are byte-for-byte unchanged");
    else Check(generated[0] != legacy, "overlong identifier is compacted");
    Check(Build(stack).Succeeded && generated.Count == 2 && generated[0] == generated[1], "identifier is stable across fresh compositions");
    Check(stack.Describe().Single().Slot == slot, "inspection retains the full logical slot");
}

// Long names with the same prefix must not collapse by truncation, or collide with the short namespace.
string longSlot = new('s', 24), localPrefix = new('p', 23);
var distinctIds = new List<string>();
var distinct = new RenderColorFeatureStack()
    .Use(longSlot, new Feature(contract, (context, input) =>
    {
        foreach (string local in new[] { localPrefix + "a", localPrefix + "b" })
        {
            string id = context.Id(local); distinctIds.Add(id);
            input = context.Composer.Resources.Bloom(id, input);
        }
        return input;
    }))
    .Use(new string('s', 23) + "t", new Feature(contract, (context, input) =>
    {
        string id = context.Id(localPrefix + "a"); distinctIds.Add(id);
        return context.Composer.Resources.Bloom(id, input);
    }))
    .Use("a_b", new Feature(contract, (context, input) => { distinctIds.Add(context.Id("c")); return input; }))
    .Use("a", new Feature(contract, (context, input) => { distinctIds.Add(context.Id("b_c")); return input; }));
var combined = Build(distinct);
Check(combined.Succeeded, "long names compose in one graph without a duplicate-ID rejection");
Check(distinctIds.Count == 5 && distinctIds.Distinct(StringComparer.Ordinal).Count() == 5, "local suffix, slot suffix and ambiguous concatenations remain distinct");
Check(distinctIds.All(GraphIdentifier), "all generated names fit the graph");
Check(combined.RequirePlan().Inspect().Count(pass => distinctIds.Any(id => pass.Id == "user-" + id)) == 3,
    "all three named Bloom passes survive graph compilation");
Check(distinct.Describe().Select(entry => entry.Slot).SequenceEqual(new[] { longSlot, new string('s', 23) + "t", "a_b", "a" }),
    "logical slot names and order remain inspectable");

// Compact names are produced only after normal public-name validation, never to accept invalid input.
foreach (string invalid in new[] { "", new string('x', 25), "Upper", "has.dot", "has space" })
{
    RejectKey(() => new RenderColorFeatureStack().Use(invalid, new Feature(contract, (_, input) => input)), "invalid slot");
    var invalidLocal = new RenderColorFeatureStack().Use(longSlot, new Feature(contract,
        (context, input) => context.Composer.Resources.Bloom(context.Id(invalid), input)));
    var result = Build(invalidLocal);
    Check(!result.Succeeded && result.Diagnostics.Single().Code == "AUTHORING_FEATURE_KEY", "invalid local name stays rejected");
}
var allowed = new RenderColorFeatureStack().Use("a-0_b", new Feature(contract,
    (context, input) => context.Composer.Resources.Bloom(context.Id("p-1_q"), input)));
Check(Build(allowed).Succeeded, "allowed punctuation remains accepted");
Check(cooker.CookCount == 0, "boundary tests do not invoke shader compilation");
assertions += RenderFeatureAuthoringChecks.Run(job, capabilities, cooker);
assertions += RenderFeatureBoundaryChecks.Run(job, capabilities, cooker);

using var stream = new MemoryStream();
using (var writer = new Utf8JsonWriter(stream))
{
    writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteNumber("assertions", assertions);
    writer.WriteString("scope", "render-color-features-cpu"); writer.WriteBoolean("gpuExecuted", false); writer.WriteEndObject();
}
byte[] report = stream.ToArray();
File.WriteAllBytes(Path.Combine(outputDirectory, "report.json"), report);
Console.WriteLine(System.Text.Encoding.UTF8.GetString(report));

sealed class Feature(RenderColorFeatureContract contract, Func<RenderColorFeatureContext, RenderColor, RenderColor> build) : IRenderColorFeature
{
    public RenderColorFeatureContract Contract => contract;
    public RenderColor Build(RenderColorFeatureContext context, RenderColor input) => build(context, input);
}
