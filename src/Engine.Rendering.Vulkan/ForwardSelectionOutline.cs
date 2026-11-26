using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Thickness is in render pixels. Edge colors are scene-linear and strength is additive.</summary>
public sealed record ForwardOutlineSettings(float Thickness = 2f, float Strength = 1f,
    Vector3? VisibleColor = null, Vector3? HiddenColor = null, float PulsePeriod = 0f);

public static class ForwardSelectionOutline
{
    internal const string EntryPoint = "forwardSelectionOutline";
    internal const string SampleName = "selectionDepth";
    private const uint SelectionLayer = 2;

    /// <summary>Draw only selected IDs to a same-camera Forward view. Attach it to each scene frame.
    /// PassId is the author ID used by Add. Supply the main render extent for one-to-one depth comparisons.</summary>
    public static RenderViews SelectionView(string passId, ForwardCamera camera, int width, int height,
        IReadOnlyCollection<uint> selectedObjectIds)
    {
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(selectedObjectIds);
        if (selectedObjectIds.Contains(0u) || selectedObjectIds.Distinct().Count() != selectedObjectIds.Count)
            throw new RenderContractException("FORWARD_OUTLINE_SELECTION");
        var view = new RenderView2D(passId, camera, RenderViewExtent.Fixed(width, height),
            RetainDepth: true, Layers: SelectionLayer);
        return new([view], instanceLayers: selectedObjectIds.Select(id => new RenderViewInstanceLayers(id, SelectionLayer)),
            postInputs: [new(passId, SampleName, view.Id, RenderViewPlane.Depth)]);
    }

    public static RenderColor Add(ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker, string id,
        RenderColor input, ForwardOutlineSettings? settings = null, CancellationToken cancellationToken = default)
    {
        ForwardLensEffects.RequireHdr(colors, cooker, input);
        settings ??= new();
        var visible = settings.VisibleColor ?? Vector3.One;
        var hidden = settings.HiddenColor ?? new(.18f, .035f, .025f);
        static bool Valid(Vector3 color) => float.IsFinite(color.X) && float.IsFinite(color.Y) && float.IsFinite(color.Z)
            && color.X >= 0 && color.Y >= 0 && color.Z >= 0;
        if (!float.IsFinite(settings.Thickness) || settings.Thickness is <= 0 or > 16 ||
            !float.IsFinite(settings.Strength) || settings.Strength is < 0 or > 16 ||
            !float.IsFinite(settings.PulsePeriod) || settings.PulsePeriod < 0 || !Valid(visible) || !Valid(hidden))
            throw new RenderContractException("FORWARD_OUTLINE_SETTINGS");

        var shader = new RenderShaderBuilder();
        var g = shader.Graph;
        var uv = g.Input<ShaderFloat2>("uv");
        var selected = shader.Texture(SampleName, RenderViews.SamplerLayout(RenderViewPlane.Depth));
        var fullDepth = shader.Depth("sceneDepth", colors.SceneDepth);
        var extent = RenderViewShader.TexelSize(g);
        var lod = g.Constant(0f);
        var clear = g.Constant(1f);
        var epsilon = g.Constant(.0001f);
        ShaderExpr<ShaderFloat> MaskDepth(ShaderExpr<ShaderFloat2> at) => g.Component(g.Sample(selected, at, lod), 0);
        var outside = g.Not(g.Less(MaskDepth(uv), clear));
        var anyVisible = g.Constant(false);
        var anyHidden = g.Constant(false);
        foreach (var offset in new Vector2[] { new(-1, -1), new(0, -1), new(1, -1), new(-1, 0),
            new(1, 0), new(-1, 1), new(0, 1), new(1, 1) })
        {
            var at = g.Add(uv, g.Multiply(extent, g.Constant(offset * settings.Thickness)));
            var mask = MaskDepth(at);
            var hasObject = g.Less(mask, clear);
            var occluded = g.Less(g.Add(g.SampleDepth(fullDepth, at), epsilon), mask);
            anyVisible = g.Or(anyVisible, g.And(hasObject, g.Not(occluded)));
            anyHidden = g.Or(anyHidden, g.And(hasObject, occluded));
        }
        var edge = g.Select(anyVisible, g.Constant(visible),
            g.Select(anyHidden, g.Constant(hidden), g.Constant(Vector3.Zero)));
        var gain = g.Constant(settings.Strength);
        if (settings.PulsePeriod > 0)
        {
            var time = shader.Uniform("pulseTime", 0f).Expression;
            var angle = g.Scale(time, g.Constant(MathF.Tau / settings.PulsePeriod));
            gain = g.Scale(gain, g.Add(g.Constant(.65f), g.Scale(g.Cos(angle), g.Constant(.35f))));
        }
        var color = g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var result = ForwardLensEffects.ReplaceRgb(g, color,
            g.Add(g.Rgb(color), g.Scale(edge, g.Select(outside, gain, g.Constant(0f)))));
        return ForwardLensEffects.Add(colors, cooker, id, input, shader.Build(EntryPoint, result), cancellationToken);
    }
}

public sealed partial class RenderAuthoringComposer
{
    /// <summary>Append selectable outlines. Attach the matching SelectionView to each scene frame.</summary>
    public RenderColor SelectionOutline(string id, RenderColor input, ForwardOutlineSettings? settings = null)
        => ForwardSelectionOutline.Add(Resources, cooker, id, input, settings, cancellation);
}
