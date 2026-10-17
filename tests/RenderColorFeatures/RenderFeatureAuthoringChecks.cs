using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

internal static class RenderFeatureAuthoringChecks
{
    internal static int Run(RenderAuthoringJob job, RenderDeviceCapabilities capabilities, ShaderDevelopmentCooker cooker)
    {
        int assertions = 0;
        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("FAILED: feature authoring: " + name);
            assertions++;
        }
        void Reject<T>(Action action, string name) where T : Exception
        {
            try { action(); }
            catch (T) { assertions++; return; }
            throw new InvalidOperationException("Expected " + typeof(T).Name + ": " + name);
        }
        RenderAuthoringBuildResult Build(RenderColorFeatureStack stack, RenderFeatureBindings? bindings = null)
            => job.Build(composer => stack.Build(composer, composer.Forward("world", "scene", "view").Color,
                bindings ?? RenderFeatureBindings.Empty), RenderTargetCatalog.Profile("windows", standard: true), capabilities);
        void Failed(RenderAuthoringBuildResult result, string code, string slot)
        {
            Check(!result.Succeeded && result.Plan is null && result.Diagnostics.Single().Code == code,
                code + ": " + string.Join("; ", result.Diagnostics.Select(d => d.Code + " " + d.Message)));
            Check(result.Diagnostics.Single().Subject == "feature:" + slot, "logical slot attribution");
        }

        var gain = new RenderFeatureInput<float>("gain", "Linear color gain for the current composition");
        var contract = new RenderColorFeatureContract("test-input", 1, "Typed input fixture") { RequiredInputs = [gain] };
        var observed = new List<float>();
        RenderColorFeatureContext? retained = null;
        var stack = new RenderColorFeatureStack().Use("look", new Feature(contract, (context, input) =>
        {
            retained = context; observed.Add(context.Input(gain));
            return context.Composer.Resources.Bloom(context.Id("bloom"), input);
        }));
        var missing = Build(stack);
        Failed(missing, "AUTHORING_FEATURE_INPUT_MISSING", "look");
        Check(observed.Count == 0 && missing.Diagnostics.Single().Expected == typeof(float).FullName,
            "preflight exposes expected input without calling the feature");
        Check(missing.Diagnostics.Single().ConnectionPath.Contains("input:gain"), "input repair path");
        Check(missing.Diagnostics.Single().Hint is not null && missing.Diagnostics.Single().Target == "windows", "repair and target context");
        var bound = RenderFeatureBindings.Empty.With(gain, 1.25f);
        Check(Build(stack, bound).Succeeded && observed.Last() == 1.25f, "typed input and real graph compile");
        var replaced = bound.With(gain, 2f);
        Check(Build(stack, replaced).Succeeded && observed.Last() == 2f, "new binding value");
        Check(Build(stack, bound).Succeeded && observed.Last() == 1.25f, "previous map is immutable");
        Failed(Build(stack), "AUTHORING_FEATURE_INPUT_MISSING", "look");
        Reject<RenderContractException>(() => retained!.Input(gain), "context expires on return");

        var alias = new RenderFeatureInput<float>("gain", "A different owner with the same name");
        Failed(Build(stack, RenderFeatureBindings.Empty.With(alias, 3f)), "AUTHORING_FEATURE_INPUT_OWNER", "look");
        Reject<RenderingAuthoringFailure>(() => bound.With(alias, 3f), "binding does not conflate equal names");
        var wrongType = new RenderFeatureInput<int>("gain", "Wrong type and owner");
        var mismatched = Build(stack, RenderFeatureBindings.Empty.With(wrongType, 2));
        Failed(mismatched, "AUTHORING_FEATURE_INPUT_OWNER", "look");
        Check(mismatched.Diagnostics.Single().Actual == typeof(int).FullName, "actual type diagnostic");
        var undeclared = new RenderColorFeatureStack().Use("hidden", new Feature(
            new("test-hidden", 1, "Undeclared input"), (context, input) => { _ = context.Input(gain); return input; }));
        Failed(Build(undeclared, bound), "AUTHORING_FEATURE_INPUT_UNDECLARED", "hidden");
        var required = new RenderFeatureInput[] { gain };
        var immutableContract = new RenderColorFeatureContract("immutable", 1, "Copied input declarations") { RequiredInputs = required };
        required[0] = alias; var returned = immutableContract.RequiredInputs; returned[0] = alias;
        Check(ReferenceEquals(immutableContract.RequiredInputs[0], gain), "contract owns its declaration array");
        Reject<RenderContractException>(() => _ = contract with { RequiredInputs = [gain, alias] }, "duplicate required name");
        Reject<RenderContractException>(() => _ = contract with { RequiredInputs = new RenderFeatureInput[33] }, "bounded input contract");
        Reject<ArgumentNullException>(() => RenderFeatureBindings.Empty.With(new RenderFeatureInput<string>("text", "Text"), null!), "null input");
        var full = RenderFeatureBindings.Empty;
        for (int i = 0; i < RenderFeatureBindings.MaximumInputs; i++) full = full.With(new RenderFeatureInput<int>("p" + i, "Bounded fixture"), i);
        Reject<RenderContractException>(() => full.With(new RenderFeatureInput<int>("extra", "Extra"), 0), "bounded binding map");

        // Missing input in a later feature must fail before an earlier feature can execute or cook.
        int called = 0;
        var preflight = new RenderColorFeatureStack()
            .Use("early", new Feature(new("early", 1, "No input"), (_, input) => { called++; return input; }))
            .Use("later", new Feature(contract, (_, input) => input));
        Failed(Build(preflight), "AUTHORING_FEATURE_INPUT_MISSING", "later");
        Check(called == 0, "all enabled contracts are checked first");
        preflight.SetEnabled("later", false);
        Check(Build(preflight).Succeeded && called == 1, "disabled feature requires no input and does not execute");
        preflight.Use("later", new Feature(contract, (_, input) => { called += 100; return input; }));
        Check(!preflight.Describe()[1].Enabled && Build(preflight).Succeeded && called == 2, "replacement preserves disabled state");
        preflight.SetEnabled("later", true);
        Failed(Build(preflight), "AUTHORING_FEATURE_INPUT_MISSING", "later");

        var order = new List<string>();
        Feature Ordered(string id) => new(new(id, 1, "Ordering fixture"), (_, input) => { order.Add(id); return input; });
        var reordered = new RenderColorFeatureStack().Use("a", Ordered("a")).Use("b", Ordered("b")).Use("c", Ordered("c"));
        reordered.MoveBefore("c", "a");
        Check(Build(reordered).Succeeded && order.SequenceEqual(new[] { "c", "a", "b" }), "explicit move order");
        string before = reordered.DescribeJson();
        Reject<RenderContractException>(() => reordered.MoveBefore("a", "unknown"), "bad move destination");
        Reject<RenderContractException>(() => reordered.SetEnabled("unknown", false), "bad enable slot");
        Check(reordered.DescribeJson() == before, "invalid edits preserve the recipe");
        reordered.MoveBefore("a", "a");
        Check(reordered.DescribeJson() == before, "moving before itself is a no-op");
        var description = stack.Describe(); description[0].RequiredInputs[0] = new("tampered", "type", "description");
        Check(stack.Find("Linear color gain").Single().RequiredInputs.Single().Key == "gain", "description edits cannot mutate contract");
        using (var json = JsonDocument.Parse(stack.DescribeJson()))
        {
            var entry = json.RootElement.GetProperty("features")[0];
            Check(entry.GetProperty("enabled").GetBoolean() && entry.GetProperty("requiredInputs")[0].GetProperty("key").GetString() == "gain",
                "machine-readable inputs and enablement");
        }

        // Bind real current-Graph handles, not a globally cached resource or a magic producer name.
        var color = new RenderFeatureInput<RenderColor>("source-color", "Color from this composition's producer");
        var sources = new List<RenderColor>();
        var wired = new RenderColorFeatureStack().Use("wired", new Feature(
            new("wired", 1, "Typed render input") { RequiredInputs = [color] }, (context, _) =>
            {
                var source = context.Input(color); sources.Add(source);
                return context.Composer.Resources.Bloom(context.Id("bloom"), source);
            }));
        for (int i = 0; i < 2; i++)
        {
            var result = job.Build(composer =>
            {
                var source = composer.Forward("world", "scene", "view").Color;
                return wired.Build(composer, source, RenderFeatureBindings.Empty.With(color, source));
            }, RenderTargetCatalog.Profile("windows", standard: true), capabilities);
            Check(result.Succeeded, "fresh render handle composition " + i);
        }
        Check(sources.Count == 2, "feature executed against both fresh compositions");

        // Factory is evaluated for each candidate; reject the deliberately wrong kind before shader Cook.
        int factories = 0;
        var factory = new RenderColorFeatureStack().Use("factory", ShaderColorFeature.FromFactory(contract, context =>
        {
            factories++; _ = context.Input(gain);
            var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
            return shader.Build("wrongKind", shader.Graph.Constant(Vector4.One));
        }));
        Failed(Build(factory, bound), "AUTHORING_SHADER_KIND", "factory");
        Failed(Build(factory, bound), "AUTHORING_SHADER_KIND", "factory");
        Check(factories == 2, "factory re-evaluates for a fresh candidate");
        factory.SetEnabled("factory", false);
        Check(Build(factory).Succeeded && factories == 2, "disabled factory never runs");

        var sourceDiagnostic = RenderingAuthoringDiagnostics.Create("TEST_SOURCE", "Original error", expected: "finite",
            actual: "invalid", hint: "Repair expression", source: new("feature.cs", 12, 3, "Shade"), nodeId: 7,
            connectionPath: ["node:7"]);
        var errors = new RenderColorFeatureStack()
            .Use("previous", new Feature(new("previous", 1, "Earlier success"), (context, input) =>
                context.Composer.Resources.Bloom(context.Id("bloom"), input)))
            .Use("broken", new Feature(new("broken", 1, "Failure before adding any pass"), (_, _) =>
                throw new RenderingAuthoringFailure(sourceDiagnostic)));
        var rejected = Build(errors);
        Failed(rejected, "TEST_SOURCE", "broken");
        var diagnostic = rejected.Diagnostics.Single();
        Check(diagnostic.Source == sourceDiagnostic.Source && diagnostic.NodeId == 7 && diagnostic.Hint == "Repair expression"
            && diagnostic.Expected == "finite" && diagnostic.Actual == "invalid", "original repair details retained");
        Check(diagnostic.ConnectionPath.SequenceEqual(new[] { "feature:broken", "implementation:broken", "node:7" }), "exact feature path");
        var ownedFailure = new RenderingAuthoringFailure(sourceDiagnostic);
        ownedFailure.Diagnostic.ConnectionPath[0] = "tampered";
        Check(ownedFailure.Diagnostic.ConnectionPath[0] == "node:7", "diagnostic path copy");
        errors.Use("broken", new Feature(new("broken", 1, "Cancellation"), (_, _) => throw new OperationCanceledException()));
        Check(Build(errors).Diagnostics.Single().Code == nameof(OperationCanceledException), "cancellation is not mislabeled");
        errors.Use("broken", new Feature(new("broken", 1, "Explicitly non-recoverable fixture"), (_, _) => throw new NotImplementedException()));
        Reject<NotImplementedException>(() => Build(errors), "unknown exceptions propagate");
        errors.Use("broken", new Feature(new("broken", 1, "Recovered"), (_, input) => input));
        Check(Build(errors).Succeeded, "build guard released after non-recoverable failure");

        var reentrant = new RenderColorFeatureStack();
        reentrant.Use("edit", new Feature(new("edit", 1, "Illegal edit during build"), (_, input) =>
        { reentrant.SetEnabled("edit", false); return input; }));
        Failed(Build(reentrant), "AUTHORING_FEATURE_REENTRANT", "edit");
        var crossThread = new RenderColorFeatureStack().Use("thread", new Feature(new("thread", 1, "Thread guard"), (context, input) =>
        {
            Reject<RenderContractException>(() => Task.Run(() => context.Id("bad")).GetAwaiter().GetResult(), "context thread");
            return input;
        }));
        Check(Build(crossThread).Succeeded, "thread guard does not corrupt candidate");
        Check(cooker.CookCount == 0, "these CPU tests never invoke the shader compiler");
        return assertions;
    }
}
