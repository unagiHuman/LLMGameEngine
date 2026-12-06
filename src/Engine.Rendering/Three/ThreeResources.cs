using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    public enum SourceKind { Data, NumericTarget, View, Main, ColorPass }

    public sealed record ThreeTextureSource(string Id, SourceKind Kind, Texture Texture, RenderViewPlane Plane);

    public sealed partial class WebGLRenderer
    {
        private readonly Dictionary<Texture, ThreeTextureSource> sources = new();
        private readonly Dictionary<DataTexture, (TextureLayout Layout, int Version)> dataLayouts = new();
        private RenderViewMaterialInput[] materialViewInputs = [];
        private RenderViewPostInput[] postViewInputs = [];
        private RenderViews? views;
        private RenderView2D[] offscreenViews = [];

        public IReadOnlyList<ThreeTextureSource> CaptureTextures()
        {
            CapturePrograms();
            return sources.Values.ToArray();
        }

        public ThreeTextureSource TextureSource(Texture texture)
        {
            CapturePrograms();
            return sources.TryGetValue(texture, out var source) ? source
                : throw new RenderContractException("THREE_SAMPLER_PRODUCER", "The texture has no producer in the recorded frame.");
        }

        private void FreezeResources()
        {
            for (int i = 0; i < declaration.Length; i++)
            {
                var draw = declaration[i];
                if (draw.LoadsTarget || draw.Target is not { } target) continue;
                var kind = i == mainDraw ? SourceKind.Main : i > mainDraw ? SourceKind.ColorPass
                    : draw.Scene is null ? SourceKind.NumericTarget : SourceKind.View;
                if (kind == SourceKind.ColorPass && (target.type == HalfFloatType || target.texture.generateMipmaps))
                    throw ThreeContract.Unsupported(draw.Label + " Color pass target",
                        "A fullscreen pass after the main camera uses a window-sized UnsignedByteType or FloatType target without mipmaps.");
                sources.Add(target.texture, new(draw.Id, kind, target.texture, RenderViewPlane.Color));
                if (target.depthTexture is { } depth)
                    sources.Add(depth, new(draw.Id, kind, depth, RenderViewPlane.Depth));
            }
            var readers = new List<RenderViewMaterialInput>();
            foreach (var recipe in recipeOrder)
                foreach (var (name, texture) in recipe.Material.Samplers)
                {
                    var source = RequireSource(texture, name);
                    if (source.Kind == SourceKind.View)
                        readers.Add(new(recipe.Id, name, source.Id, source.Plane) { Filter = texture.SamplingFilter });
                    else if (source.Kind is not (SourceKind.Data or SourceKind.NumericTarget))
                        throw new RenderContractException("THREE_SAMPLER_ORDER", $"{recipe.Id}/{name} reads {source.Id}, which is drawn after mesh materials.");
                }
            materialViewInputs = readers.ToArray();

            var postReaders = new List<RenderViewPostInput>();
            bool hasRaster = false;
            for (int i = 0; i < declaration.Length; i++)
            {
                var draw = declaration[i];
                hasRaster |= draw.Scene is not null;
                if (draw.Material is not { } material) continue;
                if (!material.UsesFullscreenVertex() || material.transparent)
                    throw ThreeContract.Unsupported(draw.Label + " FullScreenQuad.material",
                        "Use the fullscreen built-in vertex shader and an opaque fragmentShader.");
                bool numerical = draw.Target is { } target && sources[target.texture].Kind == SourceKind.NumericTarget;
                if (numerical && hasRaster)
                    throw ThreeContract.Unsupported(draw.Label + " numeric target order", "Draw fixed-size fullscreen targets before scene cameras.");
                foreach (var (name, texture) in material.Samplers)
                {
                    var source = RequireSource(texture, name);
                    if (source.Kind != SourceKind.Data && groupEnds[Array.FindIndex(declaration, pass => pass.Id == source.Id)] > i)
                        throw new RenderContractException("THREE_SAMPLER_ORDER", $"{draw.Id}/{name} reads {source.Id} before it is produced.");
                    if (numerical && source.Kind is not (SourceKind.Data or SourceKind.NumericTarget))
                        throw ThreeContract.Unsupported($"{draw.Id}/{name} numerical target sample",
                            "Render numerical targets before the scene and read only DataTexture or an earlier numerical target.");
                    if (source.Kind == SourceKind.View)
                        postReaders.Add(new(draw.Target is null ? "post" : draw.Id, name, source.Id, source.Plane) { Filter = texture.SamplingFilter });
                }
            }
            postViewInputs = postReaders.ToArray();
        }

        private ThreeTextureSource RequireSource(Texture texture, string name)
        {
            if (sources.TryGetValue(texture, out var source)) return source;
            if (texture is not DataTexture data)
                throw new RenderContractException("THREE_SAMPLER_PRODUCER", $"Sampler '{name}' requires a target produced in the recorded frame.");
            data.CheckSampler("DataTexture");
            source = new(Name("threeData", (uint)dataLayouts.Count), SourceKind.Data, data, RenderViewPlane.Color);
            dataLayouts.Add(data, (data.Layout, 0));
            sources.Add(data, source);
            return source;
        }

        private ShaderSampled2D MaterialSampler(ShaderGraphBuilder graph, string name, ShaderMaterial material)
        {
            var source = sources[material.Samplers[name]];
            var sampler = source.Kind switch
            {
                SourceKind.Data => graph.StorageBuffer(name, source.Texture.SamplingMip),
                SourceKind.NumericTarget => graph.StorageBuffer(name, source.Texture.SamplingMip,
                    ((RenderTargetTexture)source.Texture).Target.type == HalfFloatType),
                _ => graph.Texture2D(name, source.Plane == RenderViewPlane.Depth ? ShaderSemantic.None : ShaderSemantic.LinearColor)
            };
            sampler.ThreeTarget = source.Kind != SourceKind.Data;
            return sampler;
        }

        private void CheckResourceLayouts()
        {
            foreach (var recipe in recipeOrder) recipe.Material.CheckLayout();
            foreach (var draw in declaration) draw.Material?.CheckLayout();
            foreach (var (data, layout) in dataLayouts)
                if (data.Layout != layout.Layout)
                    throw new RenderContractException("THREE_DATA_LAYOUT_CHANGED", "DataTexture sampler changed after Cook.");
        }

        public void UpdateTextures(Action<string, float[]> setData)
        {
            foreach (var (data, cached) in dataLayouts)
            {
                if (data.Version == cached.Version) continue;
                setData(sources[data].Id, data.CopyPixels());
                dataLayouts[data] = (cached.Layout, data.Version);
            }
        }

        public void UpdatePostValues(Action<string?, string, ThreeUniformValue> setValue)
        {
            foreach (var draw in declaration)
                if (draw.Material is { } material)
                    foreach (var (name, value) in material.ReadValues())
                        setValue(draw.Target is null ? null : draw.Id, name, value);
        }

        public RenderViews? SceneViews()
        {
            int count = 0;
            bool dirty = layersChanged;
            for (int i = 0; i < mainDraw; i++)
            {
                var draw = commands[i];
                if (draw.LoadsTarget || draw.Camera is null || draw.Target is not { } target) continue;
                var cameraValue = DrawCamera(i);
                var format = target.type switch
                {
                    HalfFloatType => RenderViewColorFormat.Rgba16Float,
                    UnsignedByteType => RenderViewColorFormat.Rgba8Unorm,
                    _ => RenderViewColorFormat.Rgba32Float
                };
                var extent = RenderViewExtent.Fixed(target.width, target.height);
                if (count >= offscreenViews.Length) Array.Resize(ref offscreenViews, count + 1);
                var previous = offscreenViews[count];
                uint layers = useInstanceLayers ? drawLayers[i] : uint.MaxValue;
                if (previous is null || previous.Camera != cameraValue || previous.Extent != extent || previous.Layers != layers)
                {
                    offscreenViews[count] = new(draw.Id, cameraValue, extent, format,
                        RetainDepth: target.depthTexture is not null, Layers: layers,
                        ExcludeReaders: true);
                    dirty = true;
                }
                count++;
            }
            if (dirty)
                views = count > 0 || useInstanceLayers
                    ? RenderViews.ForThree(offscreenViews, materialViewInputs, instanceLayers, postViewInputs,
                        useInstanceLayers ? drawLayers[mainDraw] : null)
                    : null;
            layersChanged = false;
            return views;
        }
    }
}
