using Engine.Rendering;
using Engine.Rendering.Vulkan;

internal static class RenderFeatureBoundaryChecks
{
    internal static int Run(RenderAuthoringJob job, RenderDeviceCapabilities capabilities, ShaderDevelopmentCooker cooker)
    {
        int assertions = 0, cookBefore = cooker.CookCount;
        void Check(bool value, string name)
        {
            if (!value) throw new InvalidOperationException("FAILED: feature boundary: " + name);
            assertions++;
        }
        RenderAuthoringBuildResult Build(RenderColorFeatureStack stack) => job.Build(composer =>
            stack.Build(composer, composer.Forward("world", "scene", "view").Color),
            RenderTargetCatalog.Profile("windows", standard: true), capabilities);
        void Failed(RenderAuthoringBuildResult result, string code, string? slot = null)
        {
            Check(!result.Succeeded && result.Plan is null && result.Diagnostics.Single().Code == code, code);
            if (slot is not null)
                Check(result.Diagnostics.Single().Subject == "feature:" + slot, "output failure names the producing slot");
        }

        RenderColor? foreign = null;
        var fixture = job.Build(composer =>
        {
            foreign = composer.Forward("foreign", "other-scene", "other-view").Color;
            return foreign;
        }, RenderTargetCatalog.Profile("windows", standard: true), capabilities);
        Check(fixture.Succeeded, "foreign owner fixture is itself a valid graph");

        int laterCalls = 0;
        var stack = new RenderColorFeatureStack()
            .Use("producer", new BoundaryFeature((_, _) => null!))
            .Use("later", new BoundaryFeature((_, input) => { laterCalls++; return input; }));
        Failed(Build(stack), "AUTHORING_FEATURE_OUTPUT_NULL", "producer");
        Check(laterCalls == 0, "null output never reaches a downstream feature");
        stack.Use("producer", new BoundaryFeature((_, _) => foreign!));
        Failed(Build(stack), "AUTHORING_FEATURE_OUTPUT_OWNER", "producer");
        Check(laterCalls == 0, "foreign output never reaches a downstream feature");
        stack.Use("producer", new BoundaryFeature((_, input) => input));
        Check(Build(stack).Succeeded && laterCalls == 1, "valid same-owner output and repaired recipe");
        stack.Use("producer", new BoundaryFeature((_, _) => null!)).SetEnabled("producer", false);
        Check(Build(stack).Succeeded && laterCalls == 2, "disabled invalid producer is not invoked");

        // A bad incoming handle has no producing feature in this stack. Keep this a stack-level error.
        var empty = new RenderColorFeatureStack();
        var badInput = job.Build(composer => empty.Build(composer, foreign!),
            RenderTargetCatalog.Profile("windows", standard: true), capabilities);
        Failed(badInput, "AUTHORING_FEATURE_INPUT_OWNER");
        var nullInput = job.Build(composer => empty.Build(composer, null!),
            RenderTargetCatalog.Profile("windows", standard: true), capabilities);
        Failed(nullInput, "AUTHORING_FEATURE_INPUT_NULL");

        var inputToken = new RenderFeatureInput<float>("gain", "Current gain");
        var searchable = new RenderColorFeatureStack().Use("look", new InputFeature(inputToken));
        Check(searchable.Find("System.Single").Single().Slot == "look", "find input by CLR type");
        Check(searchable.Find("system.single").Single().Slot == "look", "input type lookup ignores case");
        Check(searchable.Find("System.DateTime").Length == 0, "no invented type matches");
        Check(cooker.CookCount == cookBefore, "boundary tests never cook a shader");
        return assertions;
    }

    private sealed class BoundaryFeature(Func<RenderColorFeatureContext, RenderColor, RenderColor> build) : IRenderColorFeature
    {
        public RenderColorFeatureContract Contract { get; } = new("boundary", 1, "CPU boundary fixture");
        public RenderColor Build(RenderColorFeatureContext context, RenderColor input) => build(context, input);
    }
    private sealed class InputFeature(RenderFeatureInput<float> input) : IRenderColorFeature
    {
        public RenderColorFeatureContract Contract { get; } = new("input", 1, "Typed input fixture") { RequiredInputs = [input] };
        public RenderColor Build(RenderColorFeatureContext context, RenderColor color) => color;
    }
}
