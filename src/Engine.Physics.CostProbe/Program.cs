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
        var pendingCloses = new List<MethodInfo>();
        var previousDiagnosticHook = Environment.GetEnvironmentVariable("ENGINE_PHYSICS_DIAGNOSTIC_SKIP_BODY_MATH");
        bool changedDiagnosticHook = false;
        int exitCode = 1;
        try
        {
            if (Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != "0")
                throw new ArgumentException("Set DOTNET_TieredCompilation=0 for the fixed-JIT comparison.");
#if BOX_FACE_CHECKS
            if (args is ["--boxes", var scene, var world, var ticks, var output])
                return FallingBoxChecks.Run(scene, world, int.Parse(ticks, System.Globalization.CultureInfo.InvariantCulture), output);
#endif
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < args.Length; i += 2)
                if (i + 1 >= args.Length || !options.TryAdd(args[i], args[i + 1])) throw new ArgumentException("Use complete unique options.");
            if (options.GetValueOrDefault("--mode") is "mutable-scale" or "mutable-pages" or "mutable-spatial" or "mutable-large" or "mutable-burst" or "mutable-sleep" or "mutable-position-reuse" or "mutable-id-order" or "mutable-plane-reuse" or "large-sphere-ccd" or "large-ragdoll-ecs" or "large-capsule-controller" or "large-static-position" or "large-mixed-shapes" or "mutable-fork")
            {
                foreach (var key in new[] { "--before", "--output" })
                    if (!options.TryGetValue(key, out var path) || !Path.IsPathFullyQualified(path))
                        throw new ArgumentException("Use an absolute " + key);
                string afterPath = options.GetValueOrDefault("--after", "");
                if (afterPath.Length != 0 && !Path.IsPathFullyQualified(afterPath))
                    throw new ArgumentException("Use an absolute --after");
                return options["--mode"] switch
                {
                    "mutable-pages" => MutableScaleRunner.RunPages(options["--before"], afterPath, options["--output"]),
                    "mutable-spatial" => MutableScaleRunner.RunSpatial(options["--before"], afterPath, options["--output"]),
                    "mutable-large" => MutableScaleRunner.RunLarge(options["--before"], afterPath, options["--output"]),
                    "mutable-burst" => MutableScaleRunner.RunBurst(options["--before"], afterPath, options["--output"]),
                    "mutable-sleep" => MutableScaleRunner.RunSleep(options["--before"], afterPath, options["--output"]),
                    "mutable-position-reuse" => MutableScaleRunner.RunPositionReuse(options["--before"], afterPath, options["--output"]),
                    "mutable-id-order" => MutableScaleRunner.RunIdOrder(options["--before"], afterPath, options["--output"]),
                    "mutable-plane-reuse" => MutableScaleRunner.RunPlaneReuse(options["--before"], afterPath, options["--output"]),
                    "large-sphere-ccd" => MutableScaleRunner.RunRawSphereCcd(options["--before"], afterPath, options["--output"]),
                    "large-ragdoll-ecs" => MutableScaleRunner.RunLargeRagdollEcs(options["--before"], afterPath, options["--output"]),
                    "large-capsule-controller" => MutableScaleRunner.RunLargeCapsuleController(options["--before"], afterPath, options["--output"]),
                    "large-static-position" => MutableScaleRunner.RunStaticEmptyPosition(options["--before"], afterPath, options["--output"]),
                    "large-mixed-shapes" => MutableScaleRunner.RunLargeMixedShapes(options["--before"], options["--output"]),
                    "mutable-fork" => MutableScaleRunner.RunMutableFork(options["--before"], options["--output"]),
                    _ => MutableScaleRunner.Run(options["--before"], afterPath, options["--output"])
                };
            }
            foreach (var key in new[] { "--before", "--after", "--checkpoint", "--reference", "--output" })
                if (!options.TryGetValue(key, out var path) || !Path.IsPathFullyQualified(path)) throw new ArgumentException("Use an absolute " + key);
            if (Path.Exists(options["--output"])) throw new ArgumentException("Output must be new.");
            string mode = options.GetValueOrDefault("--mode", "full-diagnosis");
            bool deferredSnapshots = mode == "deferred-snapshots";
            bool coupledProjection = mode == "coupled-projection" || deferredSnapshots;
            if (!coupledProjection && mode != "full-diagnosis")
                throw new ArgumentException("Use --mode full-diagnosis/coupled-projection/deferred-snapshots.");
            string? selectedCell = options.GetValueOrDefault("--cell");
            if (selectedCell is not null && (!coupledProjection || selectedCell is not
                ("raw-world:0" or "raw-world:4" or "shared-ecs-session:0" or "shared-ecs-session:4")))
                throw new ArgumentException("A coupled-projection repeat cell must be raw-world:0/4 or shared-ecs-session:0/4.");
            bool SelectCell(string layer, int workers) => selectedCell is null || selectedCell == layer + ":" + workers;
            var products = new List<Product>();
            Product Load(string name, string directory, bool skipBodyMath)
            {
                if (!coupledProjection)
                {
                    changedDiagnosticHook = true;
                    Environment.SetEnvironmentVariable("ENGINE_PHYSICS_DIAGNOSTIC_SKIP_BODY_MATH", skipBodyMath ? "1" : null);
                }
                var context = new ProductContext(directory);
                var assembly = context.LoadFromAssemblyPath(Path.Combine(directory, "Engine.Physics.CostProbe.dll"));
                var runner = assembly.GetType("Engine.Physics.CostProbe.ComparisonRunner", true)!;
                var close = runner.GetMethod("Close") ?? throw new InvalidOperationException("Product must expose ComparisonRunner.Close.");
                // Initialization can fail after constructing a private scheduler or accepted source.
                pendingCloses.Add(close);
                var initialized = (string)runner.GetMethod("Initialize")!.Invoke(null, [options["--checkpoint"], options["--reference"]])!;
                using var json = JsonDocument.Parse(initialized);
                bool? disabled = null;
                if (!coupledProjection)
                {
                    var physics = context.LoadFromAssemblyName(new("Engine.Physics"));
                    var diagnosticField = physics.GetType("Engine.Physics.RigidBodyMathPreparation")?
                        .GetField("DiagnosticSkip", BindingFlags.Static | BindingFlags.NonPublic);
                    disabled = diagnosticField is null ? null : (bool)diagnosticField.GetValue(null)!;
                    if (name != "before70bd9d0" && disabled != skipBodyMath)
                        throw new InvalidOperationException("Candidate must include the private Begin-only diagnostic hook with the requested value.");
                }
                var product = new Product(name, context, runner.GetMethod("Measure")!, close, json.RootElement.Clone(), disabled);
                products.Add(product);
                return product;
            }
            var before = Load(options.GetValueOrDefault("--before-name", coupledProjection ? "before94ff129" : "before70bd9d0"), options["--before"], false);
            var after = Load(options.GetValueOrDefault("--after-name", coupledProjection ? "new-coupled-optimization" : "after92460ac"), options["--after"], false);
            var noBodyMath = coupledProjection ? null : Load("after-with-body-math-disabled", options["--after"], true);
            JsonElement? focusedChecks = null, continuationChecks = null;
            JsonElement? preparationChecks = null;
            if (deferredSnapshots)
            {
                var probe = after.Context.LoadFromAssemblyName(new("Engine.Physics.CostProbe"));
                using var checks = JsonDocument.Parse((string)probe.GetType("Engine.Physics.CostProbe.DeferredSnapshotChecks", true)!
                    .GetMethod("Run")!.Invoke(null, [options["--reference"]])!);
                preparationChecks = checks.RootElement.Clone();
            }
            if (coupledProjection && options.TryGetValue("--preparation-check", out var preparationCheck))
            {
                string method = preparationCheck switch
                {
                    "factor" => "RunFactor", "contact" => "RunContact", "body-math" => "RunBodyMath", "contact-jobs" => "RunContactJobs",
                    _ => throw new ArgumentException("Use --preparation-check factor/contact/body-math/contact-jobs.")
                };
                var probe = after.Context.LoadFromAssemblyName(new("Engine.Physics.CostProbe"));
                using var checks = JsonDocument.Parse((string)probe.GetType("Engine.Physics.CostProbe.CoupledProjectionChecks", true)!
                    .GetMethod(method)!.Invoke(null, [])!);
                preparationChecks = checks.RootElement.Clone();
            }
            if (coupledProjection && selectedCell is null)
            {
                var probe = after.Context.LoadFromAssemblyName(new("Engine.Physics.CostProbe"));
                if (!deferredSnapshots)
                {
                    using var focused = JsonDocument.Parse((string)probe.GetType("Engine.Physics.CostProbe.CoupledProjectionChecks", true)!
                        .GetMethod("Run")!.Invoke(null, [])!);
                    focusedChecks = focused.RootElement.Clone();
                }
                using var continuation = JsonDocument.Parse((string)probe.GetType("Engine.Physics.CostProbe.ComparisonRunner", true)!
                    .GetMethod("VerifyCoupledContinuation")!.Invoke(null, [options["--reference"]])!);
                continuationChecks = continuation.RootElement.Clone();
            }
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
                    foreach (int workers in new[] { 0, 4 })
                        if (SelectCell(layer, workers)) _ = Measure(product, layer, workers, true, false, false);
            void Paired(string experiment, Product a, Product b, bool collect, bool observerA, bool observerB, int pairs, bool phase = false)
            {
                foreach (var layer in new[] { "raw-world", "shared-ecs-session" })
                foreach (int workers in new[] { 0, 4 })
                for (int pair = 0; pair < pairs; pair++)
                {
                    if (!SelectCell(layer, workers)) continue;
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
            if (coupledProjection)
            {
                Paired("controlled-coupled-projection", before, after, true, false, false, 4);
                // One raw phase comparison per worker count, separate from the 32 clean blocks.
                foreach (int workers in selectedCell is null ? new[] { 0, 4 } : Array.Empty<int>())
                {
                    Product[] order = workers == 0 ? [before, after] : [after, before];
                    for (int i = 0; i < order.Length; i++)
                        blocks.Add(("raw-phase-observation", 0, i, order[i].Name,
                            Measure(order[i], "raw-world", workers, true, false, true)));
                }
            }
            else
            {
                Paired("controlled-original-vs-current", before, after, true, false, false, 4);
                Paired("controlled-body-math-ablation", after, noBodyMath!, true, false, false, 4);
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
                foreach (var product in new[] { after, noBodyMath! })
                    blocks.Add(("raw-phase-observation", 0, 0, product.Name, Measure(product, "raw-world", workers, true, false, true)));
            }
            CloseProducts(pendingCloses);
            Directory.CreateDirectory(options["--output"]);
            using var stream = File.Create(Path.Combine(options["--output"], "report.json"));
            using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
            writer.WriteStartObject(); writer.WriteString("status", "passed");
            if (coupledProjection) writer.WriteString("mode", mode);
            if (selectedCell is not null) writer.WriteString("repeatCell", selectedCell);
            writer.WriteString("scope", coupledProjection
                ? "Same host, two independent managed product load contexts; AB/BA/BA/AB four pairs per selected cell, same accepted Tick90, warm91-92/timed93-100. Full measured event and final state checks; intermediate state checks use an untimed companion replay. Forced GC is a controlled diagnostic, not playtest latency. Default covers32 clean blocks plus separate raw phase observations and focused/128Tick continuation checks; --cell repeats only the selected cell and omits those already completed checks. No private BodyMath hook is required or changed."
                : "Same host, independent managed product load contexts; AB/BA/BA/AB four pairs, same accepted Tick90, warm91-92/timed93-100. Full measured event and final state checks; intermediate state checks use an untimed companion replay. Forced GC is a controlled diagnostic, not playtest latency. Natural GC, external observers and raw phase instrumentation are reported separately.");
            writer.WriteString("runtime", System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
            writer.WriteString("tieredCompilation", Environment.GetEnvironmentVariable("DOTNET_TieredCompilation"));
            writer.WriteBoolean("serverGc", System.Runtime.GCSettings.IsServerGC);
            writer.WriteNumber("processorCount", Environment.ProcessorCount);
            if (focusedChecks is { } focusedResult) { writer.WritePropertyName("focusedChecks"); focusedResult.WriteTo(writer); }
            if (continuationChecks is { } continuationResult) { writer.WritePropertyName("continuationChecks"); continuationResult.WriteTo(writer); }
            if (preparationChecks is { } preparationResult) { writer.WritePropertyName("preparationChecks"); preparationResult.WriteTo(writer); }
            writer.WriteString("checkpointSha256", Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(options["--checkpoint"]))));
            writer.WriteString("referenceSha256", Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(options["--reference"]))));
            writer.WriteStartArray("products");
            foreach (var product in products)
            {
                writer.WriteStartObject(); writer.WriteString("name", product.Name);
                if (!coupledProjection)
                {
                    if (product.BodyMathDisabled is { } disabled) writer.WriteBoolean("bodyMathDisabledVerified", disabled);
                    else writer.WriteNull("bodyMathDisabledVerified");
                }
                writer.WritePropertyName("initialization"); product.Initialization.WriteTo(writer); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteStartArray("blocks");
            foreach (var block in blocks)
            {
                writer.WriteStartObject(); writer.WriteString("experiment", block.Experiment); writer.WriteNumber("pair", block.Pair); writer.WriteNumber("order", block.Order); writer.WriteString("product", block.Product); writer.WritePropertyName("measurement"); block.Result.WriteTo(writer); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteEndObject();
            Console.WriteLine($"Physics cost diagnosis passed: {blocks.Count} short blocks.");
            exitCode = 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error is TargetInvocationException { InnerException: { } inner } ? inner : error);
        }
        finally
        {
            try { CloseProducts(pendingCloses); }
            catch (Exception error) { Console.Error.WriteLine(error); exitCode = 1; }
            if (changedDiagnosticHook)
                Environment.SetEnvironmentVariable("ENGINE_PHYSICS_DIAGNOSTIC_SKIP_BODY_MATH", previousDiagnosticHook);
        }
        return exitCode;
    }

    private static void CloseProducts(List<MethodInfo> pendingCloses)
    {
        List<Exception>? failures = null;
        foreach (var close in pendingCloses.ToArray())
        {
            try
            {
                _ = close.Invoke(null, []);
                pendingCloses.Remove(close);
            }
            catch (Exception error)
            {
                (failures ??= []).Add(error is TargetInvocationException { InnerException: { } inner } ? inner : error);
            }
        }
        if (failures is not null) throw new AggregateException("One or more product runners failed to close.", failures);
    }
}
