using Engine.Rendering;
using Silk.NET.Vulkan;
using THREE = Engine.Three.THREE;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private const string DisplayPass = "display-fragment";
    private const string FilterPass = "display-fxaa";
    private const string ResizePass = "display-scale";
    private enum DisplayOp : uint { Copy, Encode, Basic, Tone, Aces, Scale, Rectangle, Fxaa }

    // One plan per connection. Keep the original logical graph and its buffers
    // for diagnostic frames and for explicit tensor requests after publication.
    private sealed class ImagePresentation
    {
        internal required DisplayOp First;
        internal required string Input;
        internal required int FirstStep;
        internal required uint Width, Height;
        internal bool Bloom, Fxaa, Scale, ImageInputs, Tiled;
        internal Pipeline HdrInput;
        internal string? Composer, SceneReader;
        internal NativeImage? Source;
        internal float? Exposure;
        internal int Count => 1 + (Fxaa ? 1 : 0) + (Scale ? 1 : 0);
        internal RenderPass Output, Intermediate;
        internal PipelineLayout Layout;
        internal DescriptorPool Pool;
        internal DescriptorSetLayout Binding;
        internal readonly DescriptorSet[] Sets = new DescriptorSet[3];
        internal readonly Pipeline[] Pipelines = new Pipeline[3];
        internal readonly NativeImage?[] Images = new NativeImage?[2];
        internal readonly Framebuffer[] Frames = new Framebuffer[2];
        internal CompiledRenderGraph? Basis, Graph;
        internal RenderPipelineShaderPaths? Paths;
        internal int Index(string id) => id == ResizePass ? Count - 1 : id == FilterPass && Fxaa ? 1 : 0;
        internal string Id(int index) => index == 0 ? (Tiled || First == DisplayOp.Fxaa ? FilterPass : DisplayPass) :
            index == 1 && Fxaa ? FilterPass : ResizePass;
        internal SpirvAsset Shader(int index) => Id(index) != FilterPass ? DirectFrameShaders.Display :
            Tiled ? DirectFrameShaders.TiledFxaa : DirectFrameShaders.Fxaa;
    }

    private ImagePresentation? _presentation;
    private long _presentationDraws;
    internal long InspectPresentationDraws() { CheckOwner(); return _presentationDraws; }
    private readonly bool _allowImagePresentation = Environment.GetEnvironmentVariable("ENGINE_RENDER_DIRECT_FRAME") != "0";

    private ImagePresentation? SelectPresentation(uint width, uint height)
    {
        if (!_allowImagePresentation || _legacyOutputSharedCopy || _fullFrameValidation || _legacyCpuPreparation ||
            _neuralModel is not null || IsDeferred || _transientBufferIds.Count != 0 || _frameRecorder is not null)
            return null;
        if (_pipelineSettings is not { } settings || _threeDirectMode is not null && _threeDirectBlocker is null)
        {
            if (_defaultFxaaShaderPath is null || width != _renderWidth || height != _renderHeight) return null;
            return new() { First = DisplayOp.Fxaa, Source = _color, Input = "color", FirstStep = 0,
                Width = width, Height = height, Paths = _pipelinePaths };
        }
        if (width != settings.OutputWidth || height != settings.OutputHeight ||
            _pipelinePaths is not { DevelopmentNonfiniteCompute: null, AuthoredPost: null } paths ||
            !string.Equals(_effectShaderHash, StandardEffectsSha256, StringComparison.OrdinalIgnoreCase) ||
            UsesFsr1Upscale || UsesNisUpscale || paths.PresentationUpscale == RenderSpatialUpscale.EdgeAware ||
            DevelopmentNonfiniteMarkers || _effectSteps.Count < 2)
            return null;

        int cursor = _effectSteps.Count - 1;
        if (_effectSteps[cursor].Mode == 5) cursor--;
        if (cursor >= 0 && _effectSteps[cursor].Id == "scale-pass") cursor--;
        if (cursor < 0) return null;
        bool fxaa = _effectSteps[cursor].Mode == 3;
        if (fxaa && --cursor < 0) return null;
        var last = _effectSteps[cursor];
        string input = last.Input;
        bool bloom = false;
        float? exposure = null;
        string? composer = null;
        NativeImage? composite = cursor > 0 && _effectSteps[cursor - 1].Output == input &&
            _effectSteps[cursor - 1].Id == "user-" + Engine.Three.Addons.ThreeSampleFrame.PassId ? _sampleResult : null;
        if (composite is null && cursor > 0 && _effectSteps[cursor - 1].Output == input &&
            _fullscreenTargets.TryGetValue(_effectSteps[cursor - 1].Id, out var target))
            composite = target.Image;
        DisplayOp op;
        if (last.Mode == 2 && last.Custom?.Shader is null)
            op = DisplayOp.Tone;
        else if (last.Id == "user-target-tone" && paths.ColorPipeline?.Composition is { ToneMapOperator: ToneMapOperator.AcesFilmic } profile)
        {
            op = DisplayOp.Aces;
            exposure = profile.ToneMapExposure;
        }
        else if (last.Custom is { Kind: "shader", Shader.Program: { } program, AuxiliaryInput: null } &&
            program.ColorOutputEncoding == ColorOutputEncoding.DisplaySrgb)
        {
            // Never infer the meaning of an authored shader from its label.
            if (program.EntryPoint == "threeComposerOutput" &&
                program.IrSha256 == THREE.ComposerProgram(THREE.ThreeDisplay.Default, null, composite is not null).IrSha256)
            {
                composer = last.Id;
                op = DisplayOp.Encode;
            }
            else if (program.EntryPoint == "threeBasicPost" && program.IrSha256 == THREE.BasicScreenProgram().IrSha256)
                op = DisplayOp.Basic;
            else
            {
                // A general authored post owns its output. Consume it at its
                // declared precision, never run the author's shader a second time.
                if (_displayPackPass is not null) return null;
                input = last.Output;
                cursor++;
                op = fxaa ? DisplayOp.Fxaa : DisplayOp.Copy;
                if (fxaa) fxaa = false;
            }
        }
        else return null;

        uint w = UpscaleBeforeDisplay ? width : _renderWidth;
        uint h = UpscaleBeforeDisplay ? height : _renderHeight;
        if (cursor > 0 && _effectSteps[cursor - 1] is { Mode: 1, Input: "extracted" } bright &&
            bright.Output == input && op is DisplayOp.Tone or DisplayOp.Aces)
        {
            input = bright.Input;
            bloom = true;
            cursor--;
        }
        NativeImage? image = input == "extracted" ? _color : composer is not null ? composite : null;
        if (image == _color)
        {
            if (cursor != 1 || _effectSteps[0].Id != "extract-pass") return null;
            cursor = 0;
        }
        if (cursor < 0 || cursor >= _effectSteps.Count) return null;
        // A legacy display shader followed by bilinear scaling is sampled,
        // even at 1:1. Float coordinate rounding is visible in saved replays.
        // Read the author buffer at those coordinates in the final draw.
        if (op == DisplayOp.Copy && _effectSteps[cursor].Id is "scale-pass" or FusedOutputPackPass)
            op = DisplayOp.Scale;
        if (image is null && (!_pipelineBuffers.TryGetValue(input, out var pixels) || pixels.Bytes != (ulong)w * h * 16))
            return null;
        // A chain is eligible only when all removed producers feed the next
        // operation directly. Branches or reordered passes keep their original graph.
        for (int i = cursor + 1; i < _effectSteps.Count; i++)
            if (_effectSteps[i].Input != _effectSteps[i - 1].Output) return null;
        var removed = _effectSteps.Skip(cursor).Select(s => s.Output).ToHashSet(StringComparer.Ordinal);
        var plan = paths.ColorPipeline;
        if (plan is not null && (plan.Histories.Any(h => removed.Contains(h.Source)) ||
            plan.MaterialInputs.Any(m => removed.Contains(m.ResourceId)) ||
            plan.GeometryInputs.Any(g => removed.Contains(g.ResourceId) ||
                g.PreviousWorld is { } previous && removed.Contains(previous.ResourceId)) ||
            _effectSteps.Skip(cursor).Any(s => _targetCopies.ContainsKey(s.Id)))) return null;
        return new() { First = op, Fxaa = fxaa, Bloom = bloom, Scale = op != DisplayOp.Scale && (w != width || h != height),
            Input = input, FirstStep = cursor, Width = w, Height = h, Source = image, Composer = composer,
            Exposure = exposure, Paths = paths };
    }

    private bool CanPresentImage(SharedGpuPublication? publication, ForwardFrameInput input)
        => publication is { Slot.Attachment: not null } && CanPresentImageCandidate(input);

    private bool CanPresentImageCandidate(ForwardFrameInput input)
        => _presentation is { } plan && (!plan.Tiled || input.Ui.Length == 0) &&
            ReferenceEquals(plan.Paths, _pipelinePaths) && input.Scene.Views?.ColorSchedule is null &&
            (_recordingGpuFrame is null || RecordingLocalFrame);

    private CompiledRenderGraph PresentationGraph(ImagePresentation plan, CompiledRenderGraph basis)
        => ReferenceEquals(plan.Basis, basis) ? plan.Graph! : CompilePresentation(plan, basis);

    private CompiledRenderGraph CompilePresentation(ImagePresentation plan, CompiledRenderGraph basis)
    {
        var skip = _effectSteps.Skip(plan.FirstStep).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        skip.UnionWith(["scale-pass", "ui-pack-pass", "output-copy-pass", "forward-fxaa-pass", "forward-fxaa-copy",
            "readback-pass", "host-pass"]);
        // Move the color layout transition to the first actual sampler. A
        // mip request still needs its own blits and is recorded as such.
        plan.ImageInputs = plan.FirstStep > 0 && !_targetCopies.ContainsKey("extract-pass") &&
            (_samples is not null || GetPipelineRecordingPlan(basis) is not null && _pipelineRecordingPlan!.CanDeferExtraction);
        // Only a single bilinear reader may replace extraction. Other
        // consumers (including copies and history) need the original tensor.
        bool hdrInput = plan.HdrInput.Handle != 0 && basis.Passes.Any(p => p.Id == DisplayHdrUpscalePass) &&
            !basis.Passes.Any(p => p.Id is not ("extract-pass" or DisplayHdrUpscalePass) &&
                p.Accesses.Any(a => a.ResourceId == "extracted"));
        // The author may read only the display-sized color sample from the
        // skipped buffer. Every other consumer must still see a materialized tensor.
        plan.SceneReader = null;
        if (hdrInput && _samples is null && plan.FirstStep >= 2 && _effectSteps[plan.FirstStep - 2].Id == DisplayHdrUpscalePass &&
            !_targetCopies.ContainsKey(DisplayHdrUpscalePass) && _effectSteps[plan.FirstStep - 1] is { } reader &&
            UsesSceneImage(reader) && reader.Output == plan.Input &&
            !basis.Passes.Any(p => p.Id != reader.Id && p.Id != DisplayHdrUpscalePass &&
                p.Accesses.Any(a => a.ResourceId == DisplayHdrBuffer)))
        {
            plan.SceneReader = reader.Id;
            skip.Add(DisplayHdrUpscalePass);
        }
        plan.ImageInputs |= hdrInput;
        if (plan.ImageInputs) skip.Add("extract-pass");
        string end = plan.Id(plan.Count - 1);
        var passes = new List<GraphPass>();
        var stores = new List<GraphPass>();
        foreach (var pass in basis.Passes)
        {
            if (skip.Contains(pass.Id)) continue;
            if (pass.Id.StartsWith("history-store-", StringComparison.Ordinal))
                stores.Add(pass with { After = [end] });
            else if (plan.ImageInputs)
                passes.Add(pass with
                {
                    ShaderSha256 = hdrInput && pass.Id == DisplayHdrUpscalePass ? DirectFrameShaders.HdrInput.Sha256 : pass.ShaderSha256,
                    After = pass.After.Where(id => id != "extract-pass" && (plan.SceneReader is null || id != DisplayHdrUpscalePass)).ToArray(),
                    Accesses = pass.Accesses.Select(a => a.ResourceId == "extracted" || pass.Id == plan.SceneReader && a.ResourceId == DisplayHdrBuffer
                        ? new GraphAccess("color", _samples is null ? "compute-sampled-read" : "sampled-read")
                        : a).Distinct().ToArray()
                });
            else passes.Add(pass);
        }
        var resources = basis.Resources.ToList();
        if (!resources.Any(r => r.Id == "output")) resources.Add(new("output", "color", "RGBA8_UNORM", false, null));
        string source = plan.Source == _color ? "color" : plan.Input;
        for (int i = 0; i < plan.Count; i++)
        {
            string id = plan.Id(i);
            string destination = i + 1 == plan.Count ? "output" : id + "-image";
            if (destination != "output") resources.Add(new(destination, "color", "RGBA32_SFLOAT", false, null));
            var shader = plan.Shader(i);
            string read = plan.Tiled ? "compute-read" : i == 0 && plan.Source != _color ? "fragment-read" : "sampled-read";
            passes.Add(new(id, "Direct presentation", [new(source, read),
                new(destination, plan.Tiled ? "compute-image-write" : "color-write")], [], "ForwardRenderer.DrawPresentation", shader.Sha256));
            source = destination;
        }
        passes.AddRange(stores);
        var used = passes.SelectMany(p => p.Accesses).Select(a => a.ResourceId).ToHashSet(StringComparer.Ordinal);
        var graph = RenderGraphCompiler.Compile(new(resources.Where(r => used.Contains(r.Id)).ToArray(), passes.ToArray()),
            PipelineGraphCapacity, _pipelinePaths?.ColorPipeline?.BudgetPolicy.InputBytes ?? RenderBudgetPolicy.DefaultInputBytes);
        plan.Basis = basis;
        return plan.Graph = graph;
    }
}
