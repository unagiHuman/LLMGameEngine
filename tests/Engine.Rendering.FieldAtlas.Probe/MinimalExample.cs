using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

internal static class FieldAtlasMinimalExample
{
    /// <summary>No GPU work. One declaration is used by a Compute consumer and Material reader.
    /// The caller supplies a producer, registers MaterialField, then StoreHistory explicitly.</summary>
    internal static (RenderFieldLayout Layout, RenderStorageBuffer Current, RenderHistory Previous,
        RenderShaderDefinition Consumer) Declare(ColorPipelineBuilder resources)
    {
        var density = new RenderFieldChannel<ShaderFloat>("density", 0);
        var transport = new RenderFieldChannel<ShaderFloat2>("transport", 2, 3);
        var state = new RenderFieldSlot("state", density);
        var motion = new RenderFieldSlot("motion", transport);
        var domain = new RenderFieldDomain2D(
            new(new(-12, 0), new(-2, 8), new(2, 24), new(12, 32)),
            RenderFieldAxis.Uniform(-4, 8, 25));
        var layout = new RenderFieldLayout(domain, [state, motion]);
        var extent = RenderBufferExtent.LayeredRows(layout.Width, layout.SliceHeight, layout.SlotCount);
        var current = resources.StorageBuffer("example-field", extent);
        var previous = resources.NumericHistory("example-field", extent);
        var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
        var g = shader.Graph;
        var world = RenderFieldCoordinates.WorldFromAtlasUv(g, layout, g.Input<ShaderFloat2>("uv"));
        var field = RenderFieldBinding.BindHistory(shader, layout, previous);
        var at = field.At(world);
        var c = at.Sample(state).Read(density);
        var velocity = at.Sample(motion).Read(transport);
        var result = g.Vector4(c, g.Component(velocity, 0), g.Component(velocity, 1), g.Constant(1f));
        return (layout, current, previous, shader.Build("exampleFieldConsumer", result));
    }
    internal static ShaderExpr<ShaderFloat> ReadMaterial(RenderShaderBuilder material, RenderFieldLayout layout,
        RenderStorageBuffer current, ShaderExpr<ShaderFloat3> worldPosition)
        => RenderFieldBinding.BindCurrent(material, layout, current)
            .SampleWorldXZ(layout.Slot("state"), worldPosition).Read<ShaderFloat>("density");
}
