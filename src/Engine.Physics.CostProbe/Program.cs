using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;

namespace Engine.Physics.CostProbe;

internal static class Program
{
    private sealed class ProductContext(string directory) : AssemblyLoadContext(isCollectible: false)
    {
        protected override Assembly? Load(AssemblyName name)
        {
            var path = Path.Combine(directory, name.Name + ".dll");
            return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
        }
    }
    private sealed record Product(string Name, ProductContext Context, MethodInfo Measure, MethodInfo Close, JsonElement Initialization, bool? BodyMathDisabled);

    private static int Main(string[] args)
    {
        try
        {
            if (Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != "0")
                throw new ArgumentException("Set DOTNET_TieredCompilation=0 for the fixed-JIT comparison.");
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < args.Length; i += 2)
                if (i + 1 >= args.Length || !options.TryAdd(args[i], args[i + 1])) throw new ArgumentException("Use complete unique options.");
            foreach (var key in new[] { "--before", "--after", "--checkpoint", "--reference", "--output" })
                if (!options.TryGetValue(key, out var path) || !Path.IsPathFullyQualified(path)) throw new ArgumentException("Use an absolute " + key);
            if (Path.Exists(options["--output"])) throw new ArgumentException("Output must be new.");
            var products = new List<Product>();
            Product Load(string name, string directory, bool skipBodyMath)
            {
                Environment.SetEnvironmentVariable("ENGINE_PHYSICS_DIAGNOSTIC_SKIP_BODY_MATH", skipBodyMath ? "1" : null);
                var context = new ProductContext(directory);
                var assembly = context.LoadFromAssemblyPath(Path.Combine(directory, "Engine.Physics.CostProbe.dll"));
                var runner = assembly.GetType("Engine.Physics.CostProbe.ComparisonRunner", true)!;
                var initialized = (string)runner.GetMethod("Initialize")!.Invoke(null, [options["--checkpoint"], options["--reference"]])!;
                using var json = JsonDocument.Parse(initialized);
                var physics = context.LoadFromAssemblyName(new("Engine.Physics"));
                var diagnosticField = physics.GetType("Engine.Physics.RigidBodyMathPreparation")?
                    .GetField("DiagnosticSkip", BindingFlags.Static | BindingFlags.NonPublic);
                bool? disabled = diagnosticField is null ? null : (bool)diagnosticField.GetValue(null)!;
                if (name != "before70bd9d0" && disabled != skipBodyMath)
                    throw new InvalidOperationException("Candidate must include the private Begin-only diagnostic hook with the requested value.");
                var product = new Product(name, context, runner.GetMethod("Measure")!, runner.GetMethod("Close")!, json.RootElement.Clone(), disabled);
                products.Add(product);
                return product;
            }
            var before = Load("before70bd9d0", options["--before"], false);
            var after = Load("after92460ac", options["--after"], false);
            var noBodyMath = Load("after-with-body-math-disabled", options["--after"], true);
            var blocks = new List<(string Experiment, int Pair, int Order, string Product, JsonElement Result)>();
            JsonElement Measure(Product product, string layer, int workers, bool collect, bool observers, bool phase)
            {
                var result = (string)product.Measure.Invoke(null, [layer, workers, collect, observers, phase])!;
                using var json = JsonDocument.Parse(result);
                return json.RootElement.Clone();
            }
            // Both assemblies execute every measured path before retained comparisons.
            foreach (var product in products)
                foreach (var layer in new[] { "raw-world", "shared-ecs-session" })
                    foreach (int workers in new[] { 0, 4 }) _ = Measure(product, layer, workers, true, false, false);
            void Paired(string experiment, Product a, Product b, bool collect, bool observerA, bool observerB, int pairs, bool phase = false)
            {
                foreach (var layer in new[] { "raw-world", "shared-ecs-session" })
                foreach (int workers in new[] { 0, 4 })
                for (int pair = 0; pair < pairs; pair++)
                {
                    bool reverse = pair % 4 is 1 or 2; // AB, BA, BA, AB.
                    Product[] order = reverse ? [b, a] : [a, b];
                    for (int i = 0; i < order.Length; i++)
                    {
                        var product = order[i];
                        bool observer = ReferenceEquals(product, a) ? observerA : observerB;
                        blocks.Add((experiment, pair, i, product.Name,
                            Measure(product, layer, workers, collect, observer, phase)));
                    }
                }
            }
            Paired("controlled-original-vs-current", before, after, true, false, false, 4);
            Paired("controlled-body-math-ablation", after, noBodyMath, true, false, false, 4);
            // Natural GC and old external observers are separate from the controlled result.
            Paired("natural-original-vs-current", before, after, false, false, false, 2);
            foreach (var layer in new[] { "raw-world", "shared-ecs-session" })
            foreach (int workers in new[] { 0, 4 })
            for (int pair = 0; pair < 2; pair++)
            {
                bool[] order = pair == 0 ? [false, true] : [true, false];
                for (int i = 0; i < order.Length; i++)
                    blocks.Add(("external-observer-ablation", pair, i, after.Name,
                        Measure(after, layer, workers, true, order[i], false)));
            }
            // Timing instrumentation itself stays outside the primary comparison.
            foreach (int workers in new[] { 0, 4 })
            foreach (var product in new[] { after, noBodyMath })
                blocks.Add(("raw-phase-observation", 0, 0, product.Name, Measure(product, "raw-world", workers, true, false, true)));
            foreach (var product in products) _ = product.Close.Invoke(null, []);
            Environment.SetEnvironmentVariable("ENGINE_PHYSICS_DIAGNOSTIC_SKIP_BODY_MATH", null);
            Directory.CreateDirectory(options["--output"]);
            using var stream = File.Create(Path.Combine(options["--output"], "report.json"));
            using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
            writer.WriteStartObject(); writer.WriteString("status", "passed");
            writer.WriteString("scope", "Same host, independent managed product load contexts; AB/BA/BA/AB four pairs, same accepted Tick90, warm91-92/timed93-100. Full measured event and final state checks; intermediate state checks use an untimed companion replay. Forced GC is a controlled diagnostic, not playtest latency. Natural GC, external observers and raw phase instrumentation are reported separately.");
            writer.WriteString("runtime", System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
            writer.WriteString("tieredCompilation", Environment.GetEnvironmentVariable("DOTNET_TieredCompilation"));
            writer.WriteBoolean("serverGc", System.Runtime.GCSettings.IsServerGC);
            writer.WriteNumber("processorCount", Environment.ProcessorCount);
            writer.WriteString("checkpointSha256", Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(options["--checkpoint"]))));
            writer.WriteString("referenceSha256", Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(options["--reference"]))));
            writer.WriteStartArray("products");
            foreach (var product in products)
            {
                writer.WriteStartObject(); writer.WriteString("name", product.Name);
                if (product.BodyMathDisabled is { } disabled) writer.WriteBoolean("bodyMathDisabledVerified", disabled);
                else writer.WriteNull("bodyMathDisabledVerified");
                writer.WritePropertyName("initialization"); product.Initialization.WriteTo(writer); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteStartArray("blocks");
            foreach (var block in blocks)
            {
                writer.WriteStartObject(); writer.WriteString("experiment", block.Experiment); writer.WriteNumber("pair", block.Pair); writer.WriteNumber("order", block.Order); writer.WriteString("product", block.Product); writer.WritePropertyName("measurement"); block.Result.WriteTo(writer); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteEndObject();
            Console.WriteLine($"Physics cost diagnosis passed: {blocks.Count} short blocks.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error is TargetInvocationException { InnerException: { } inner } ? inner : error);
            return 1;
        }
    }
}
