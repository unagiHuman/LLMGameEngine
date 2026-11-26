using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public static partial class GpuBillboardParticleAuthoring
{
    // A key is (depth, source slot, generation, active). The source slot gives every key a unique order.
    internal static void BuildBitonicSort(RenderAuthoringComposer composer, string id, RenderStorageBuffer keys,
        RenderStorageBuffer ranks, RenderStorageBuffer slots)
    {
        var extent = keys.Extent;
        int capacity = checked(extent.Width * extent.Height);
        var sorted = keys;
        for (int span = 2; span <= capacity; span *= 2)
        for (int stride = span / 2; stride > 0; stride /= 2)
        {
            string stage = $"{id}-sort-{span}-{stride}";
            var output = composer.Resources.StorageBuffer(stage, extent);
            var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
            var graph = shader.Graph;
            var index = Element(graph, graph.Input<ShaderFloat2>("uv"), extent);
            var input = shader.Buffer("inputKeys", sorted, TextureFilter.Nearest);
            var parameters = shader.Uniform("sortSpanStride", new Vector2(span, stride)).Expression;
            Native(graph, "spriteSortPartner", ShaderValueType.Float,
                [P("index", ShaderValueType.Float), P("pair", ShaderValueType.Float2)], "index+(frac(index/(2.0*pair.y))<0.5?pair.y:-pair.y)");
            var partnerIndex = graph.Call<ShaderFloat>("spriteSortPartner", Source, ShaderValue.From(index), ShaderValue.From(parameters));
            var own = ReadSortKey(graph, input, index, extent);
            var peer = ReadSortKey(graph, input, partnerIndex, extent);
            var before = SortBefore(graph, own, peer);
            Native(graph, "spriteSortSelect", ShaderValueType.Float4,
                [P("own", ShaderValueType.Float4), P("peer", ShaderValueType.Float4), P("index", ShaderValueType.Float),
                 P("pair", ShaderValueType.Float2), P("before", ShaderValueType.Bool)],
                "(((frac(index/(2.0*pair.x))<0.5)==(frac(index/(2.0*pair.y))<0.5))==before)?own:peer");
            var result = graph.Call<ShaderFloat4>("spriteSortSelect", Source, ShaderValue.From(own), ShaderValue.From(peer),
                ShaderValue.From(index), ShaderValue.From(parameters), ShaderValue.From(before));
            composer.Compute(stage, output, shader.Build("spriteSortCompare", result));
            sorted = output;
        }

        var orderShader = new RenderShaderBuilder(RenderShaderKind.Compute);
        var orderGraph = orderShader.Graph;
        var uv = orderGraph.Input<ShaderFloat2>("uv");
        var sortedKey = orderGraph.Sample(orderShader.Buffer("sortedKeys", sorted, TextureFilter.Nearest), uv, orderGraph.Constant(0f));
        Native(orderGraph, "spriteSortOrder", ShaderValueType.Float4, [P("key", ShaderValueType.Float4)], "float4(key.yzw,1.0)");
        composer.Compute(id + "-order", slots, orderShader.Build("spriteSortOrderOutput",
            orderGraph.Call<ShaderFloat4>("spriteSortOrder", Source, ShaderValue.From(sortedKey))));

        var rankShader = new RenderShaderBuilder(RenderShaderKind.Compute);
        var rankGraph = rankShader.Graph;
        uv = rankGraph.Input<ShaderFloat2>("uv");
        var original = rankGraph.Sample(rankShader.Buffer("originalKeys", keys, TextureFilter.Nearest), uv, rankGraph.Constant(0f));
        var sortedKeys = rankShader.Buffer("sortedKeys", sorted, TextureFilter.Nearest);
        var rank = rankGraph.Constant(0f);
        Native(rankGraph, "spriteSortRankStep", ShaderValueType.Float,
            [P("rank", ShaderValueType.Float), P("step", ShaderValueType.Float), P("before", ShaderValueType.Bool)], "before?rank+step:rank");
        for (int step = capacity / 2; step > 0; step /= 2)
        {
            var probe = ReadSortKey(rankGraph, sortedKeys, rankGraph.Add(rank, rankGraph.Constant((float)(step - 1))), extent);
            rank = rankGraph.Call<ShaderFloat>("spriteSortRankStep", Source, ShaderValue.From(rank),
                ShaderValue.From(rankGraph.Constant((float)step)), ShaderValue.From(SortBefore(rankGraph, probe, original)));
        }
        Native(rankGraph, "spriteSortRank", ShaderValueType.Float4,
            [P("rank", ShaderValueType.Float), P("key", ShaderValueType.Float4)], "float4(rank,key.yzw)");
        composer.Compute(id + "-rank", ranks, rankShader.Build("spriteSortRankOutput",
            rankGraph.Call<ShaderFloat4>("spriteSortRank", Source, ShaderValue.From(rank), ShaderValue.From(original))));
    }

    private static ShaderExpr<ShaderFloat4> ReadSortKey(ShaderGraphBuilder graph, ShaderSampled2D source,
        ShaderExpr<ShaderFloat> index, RenderBufferExtent extent)
    {
        Native(graph, "spriteSortTexel", ShaderValueType.Float2, [P("index", ShaderValueType.Float), P("width", ShaderValueType.Float)],
            "float2(index-width*floor(index/width),floor(index/width))");
        return graph.LoadBufferTexel(source, graph.Call<ShaderFloat2>("spriteSortTexel", Source,
            ShaderValue.From(index), ShaderValue.From(graph.Constant((float)extent.Width))));
    }

    private static ShaderExpr<ShaderBool> SortBefore(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat4> a, ShaderExpr<ShaderFloat4> b)
    {
        Native(graph, "spriteSortBefore", ShaderValueType.Bool, [P("a", ShaderValueType.Float4), P("b", ShaderValueType.Float4)],
            "a.w>b.w||(a.w==b.w&&(a.w>0.0?(a.x>b.x||(a.x==b.x&&a.y<b.y)):a.y<b.y))");
        return graph.Call<ShaderBool>("spriteSortBefore", Source, ShaderValue.From(a), ShaderValue.From(b));
    }
}
