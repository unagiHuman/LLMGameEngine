using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    public enum SourceKind { Data, NumericTarget, View, Main, ColorPass, Cube, RasterAttachment }

    public sealed record ThreeTextureSource(string Id, SourceKind Kind, Texture Texture, RenderViewPlane Plane);
    public sealed record ThreeColorRecipe(string Id, ShaderMaterial Material, TextureType Type);

    public sealed partial class WebGLRenderer
    {
        private readonly Dictionary<Texture, ThreeTextureSource> sources = new();
        private readonly Dictionary<DataTexture, (TextureLayout Layout, bool FlipRows, double Anisotropy, int Version)> dataLayouts = new();
        private readonly List<LayeredData> layeredSources = new();
        private readonly Dictionary<ImageTexture, ThreeImageLayout> imageLayouts = new();
        private readonly Dictionary<CanvasTexture, (int Width, int Height, int Version)> canvasLayouts = new();
        private RenderViewMaterialInput[] materialViewInputs = [];
        private RenderViewPostInput[] postViewInputs = [];
        private RenderViewMaterialInput[]? contractMaterialInputs;
        private RenderViewPostInput[]? contractPostInputs;
        private RenderCubeMaterialInput[]? contractCubeInputs;
        private RenderViews? views, lastPresentationViews;
        private DrawPlan? lastPresentationPlan;
        private DrawPlan? viewPlan;
        private RenderView2D[] offscreenViews = [];
        private readonly Dictionary<WebGLRenderTarget, (string Id, TargetLayout Layout)> cookedTargets = new();
        private readonly HashSet<ShaderMaterial> cookedQuads = [];
        private readonly Dictionary<WebGLRenderTarget, PostTargetExtent> postTargets = new();
        private readonly HashSet<WebGLRenderTarget> depthOnlyViews = [];
        private readonly Dictionary<string, WebGLRenderTarget> deferredColorViews = new(StringComparer.Ordinal);
        private readonly HashSet<WebGLRenderTarget> promotedColorViews = [];
        private readonly HashSet<string> pendingViewColors = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> targetColorReasons = new(StringComparer.Ordinal);
        private string? targetColorDiagnostic;
        internal readonly record struct ViewColorAttachment(string Id, int Width, int Height, RenderViewColorFormat Format, bool RetainDepth, RenderMsaaSamples Msaa);
        internal Func<IReadOnlyList<ViewColorAttachment>, Action?>? StageColorAttachments { get; set; }
        private ThreeColorRecipe[] optionalColors = [];
        private bool retainInactiveViews;
        internal PostTargetExtent? ColorTargetExtent(WebGLRenderTarget? target)
            => target is not null && postTargets.TryGetValue(target, out var extent) ? extent : null;

        private void RegisterCookResources()
        {
            cookedTargets.Clear();
            cookedQuads.Clear();
            foreach (var draw in declaration)
            {
                if (draw.Material is { } material)
                {
                    CheckCookMaterial(material);
                    cookedQuads.Add(material);
                }
                if (draw.Target is not { } target) continue;
                if (createdResources is { } registration && !registration.Targets.Contains(target))
                    throw new RenderContractException("THREE_TARGET_NOT_COOKED", "Create WebGLRenderTarget inside ThreeScene.Create().");
                cookedTargets.TryAdd(target, (draw.Id, draw.Layout!.Value));
            }
            FindPerCallQuads();
            DetectPingPongs();
            if (createdResources is not { } resources) return;
            int index = 0;
            foreach (var target in resources.Targets)
                if (target != composer?.Target &&
                    cookedTargets.TryAdd(target, (Name("threeTarget", (uint)index++), TargetLayout.Capture(target))))
                    usesOffscreenCameras = retainInactiveViews = true;
            var formats = resources.Targets.Where(target => !target.DepthOnly && target.format != RedFormat).Select(target => target.type).Distinct().Where(type => type != HalfFloatType).ToArray();
            var variants = new List<ThreeColorRecipe>();
            foreach (var material in resources.Materials)
            {
                if (!material.UsedAsQuad || cookedQuads.Contains(material) || IsComposerMaterial(material) ||
                    returnSteps?.Any(step => step.Copy != null && step.Original.Material == material) == true) continue;
                foreach (var format in formats) variants.Add(new(Name("threeColor", (uint)variants.Count), material, format));
            }
            optionalColors = variants.ToArray();
        }

        public IReadOnlyList<ThreeColorRecipe> CaptureOptionalColors()
        {
            CapturePrograms();
            return Array.AsReadOnly(optionalColors);
        }

        public IReadOnlyList<ThreeTextureSource> CaptureTextures()
        {
            CapturePrograms();
            return sources.Values.ToArray();
        }

        /// <summary>The producer that <paramref name="reader"/> samples: the latest earlier write of the texture's target in the frame.</summary>
        public ThreeTextureSource TextureSource(Texture texture, ThreeDraw reader)
        {
            var first = TextureSource(texture);
            int index = Array.FindIndex(declaration, draw => draw.Id == reader.Id);
            return index < 0 ? first : LatestWrite(declaration, index, texture, first);
        }

        private static ThreeTextureSource LatestWrite(IReadOnlyList<ThreeDraw> draws, int reader, Texture texture, ThreeTextureSource first)
        {
            if (first.Kind == SourceKind.NumericTarget && texture is RenderTargetTexture numeric)
            {
                for (int j = Math.Min(reader, draws.Count) - 1; j >= 0; j--)
                    if (draws[j].Target == numeric.Target && !draws[j].LoadsTarget)
                        return first with { Id = AttachmentId(draws[j].Id, numeric.Location) };
                return first;
            }
            if (first.Plane != RenderViewPlane.Color || first.Kind is not (SourceKind.Main or SourceKind.ColorPass) ||
                texture is not RenderTargetTexture color) return first;
            for (int j = Math.Min(reader, draws.Count) - 1; j >= 0; j--)
            {
                var draw = draws[j];
                if (draw.Target != color.Target || draw.LoadsTarget) continue;
                return draw.Scene is not null || draw.Id == first.Id ? first : first with { Id = draw.Id, Kind = SourceKind.ColorPass };
            }
            return first;
        }

        public ThreeTextureSource TextureSource(Texture texture)
        {
            CapturePrograms();
            if (LayeredOf(texture) is { } layered) texture = layered.Backing;
            return sources.TryGetValue(texture, out var source) ? source
                : throw new RenderContractException("THREE_SAMPLER_PRODUCER", "The texture has no producer in the recorded frame.");
        }

        internal static string AttachmentId(string id, int location) => location == 0 ? id : $"{id}Out{location}";

        internal Texture PassTexture(ThreeDraw draw, string name)
        {
            var material = draw.Material!;
            return VersionedQuad(draw, name) ?? (iterations.Count > 0 && pingPongQuads.Contains(material) ? QuadSampler(draw, material, name)
                : perCallQuads.Contains(material) ? DrawSampler(draw, material, name) : material.Samplers[name]);
        }

        private void FreezeResources()
        {
            CheckMultipleOutputs();
            postTargets.Clear();
            var written = new HashSet<WebGLRenderTarget>();
            for (int i = 0; i < declaration.Length; i++)
            {
                var draw = declaration[i];
                if (draw.LoadsTarget || draw.Target is not { } target) continue;
                // A later fullscreen write of the same target (a → b → a) is resolved per reader by LatestWrite.
                if (!written.Add(target))
                {
                    if (i < mainDraw && draw.Material is not null)
                        foreach (var plane in target.textures)
                            sources[plane] = sources[plane] with { Id = AttachmentId(draw.Id, plane.Location) };
                    continue;
                }
                var kind = i == mainDraw ? SourceKind.Main : i > mainDraw ? SourceKind.ColorPass
                    : draw.Scene is null ? SourceKind.NumericTarget : SourceKind.View;
                // A view with a custom sampler is copied into a numerical field. Its
                // depth plane still uses the original view and its own sampler.
                bool sampledView = kind == SourceKind.View && !target.DepthOnly && target.texture.NeedsResolvedImage;
                if (kind == SourceKind.ColorPass && (target.type == HalfFloatType || target.texture.generateMipmaps ||
                    (draw.Layout!.Value.Width, draw.Layout.Value.Height) != viewport))
                    postTargets.Add(target, PostTargetExtent.Capture(draw.Layout!.Value, viewport));
                if (!target.DepthOnly)
                    foreach (var color in target.textures)
                        sources.Add(color, new(kind == SourceKind.View && !sampledView ? draw.Id : AttachmentId(draw.Id, color.Location),
                            color.Location != 0 && kind == SourceKind.Main ? SourceKind.RasterAttachment :
                            sampledView ? SourceKind.NumericTarget : kind, color, RenderViewPlane.Color));
                if (target.depthTexture is { } depth)
                    sources.Add(depth, new(draw.Id, kind, depth, RenderViewPlane.Depth));
            }
            ClassifyPreviousReads();
            // A mesh can be constructed with the initial input and bound to the result
            // after an odd number of swaps. Only accept a rebind within the proven pair.
            if (iterations.Count > 0)
                foreach (var recipe in recipeOrder)
                    recipe.Material.RefreshCookSamplers((before, after) => iterations.Any(chain =>
                        chain.Includes(TextureTarget(before)) && chain.Includes(TextureTarget(after))));
            var readers = new List<RenderViewMaterialInput>();
            var cubeReaders = new List<RenderCubeMaterialInput>();
            int fieldBindings = 0;
            foreach (var recipe in recipeOrder)
                foreach (var (name, texture) in recipe.Material.Samplers)
                {
                    var source = RequireSource(VersionedInput(recipe.Material, name, texture), name);
                    if (source.Kind == SourceKind.View)
                        readers.Add(new(recipe.Id, name, source.Id, source.Plane)
                        {
                            ColorIndex = (texture as RenderTargetTexture)?.Location ?? 0, Filter = texture.SamplingFilter, UseFallback = !declaration.Any(draw => draw.Id == source.Id),
                            Previous = declaration.Any(draw => draw.Id == source.Id) ? null : PreviousView(texture)
                        });
                    else if (source.Kind == SourceKind.Cube) cubeReaders.Add(new(recipe.Id, name));
                    else if (source.Kind is not (SourceKind.Data or SourceKind.NumericTarget))
                        throw new RenderContractException("THREE_SAMPLER_ORDER", $"{recipe.Id}/{name} reads {source.Id}, which is drawn after mesh materials.");
                    else fieldBindings++;
                }
            if (fieldBindings > 32 && forwardRecipeOrder.Any(recipe => recipe.Standard!.UsesMaterialAdditions))
                foreach (var recipe in forwardRecipeOrder)
                    if (recipe.Standard!.Imported is null && recipe.Standard.Material.map is { } map &&
                        sources[map].Kind is SourceKind.Data or SourceKind.NumericTarget)
                        recipe.Standard.EnableExpandedMapProgram();
            materialViewInputs = readers.ToArray();
            cubeMaterialInputs = cubeReaders.ToArray();

            var postReaders = new List<RenderViewPostInput>();
            AddMipViewReaders(declaration, mainDraw, postReaders);
            for (int i = 0; i < declaration.Length; i++)
            {
                var draw = declaration[i];
                if (draw.Material is not { } material) continue;
                if (!material.UsesFullscreenVertex() || material.UsesTranslucentProgram)
                    throw ThreeContract.Unsupported(draw.Label + " FullScreenQuad.material",
                        "Use the fullscreen built-in vertex shader and an opaque fragmentShader.");
                bool numerical = draw.Target is { } target && sources[target.texture].Kind == SourceKind.NumericTarget;
                foreach (var name in material.SamplerNames)
                {
                    var texture = PassTexture(draw, name);
                    var source = LatestWrite(declaration, i, texture, RequireSource(texture, name));
                    if (source.Kind == SourceKind.Cube)
                        throw new RenderContractException("THREE_CUBE_QUAD", "Use samplerCube on a scene mesh ShaderMaterial.");
                    if (draw.Target is not null && TextureTarget(QuadSampler(draw, material, name)) == draw.Target)
                        throw new RenderContractException("THREE_TARGET_FEEDBACK", $"{draw.Id}/{name}: do not read any attachment of the destination. Swap two different targets before the next draw.");
                    int producer = texture is RenderTargetTexture { Location: > 0 } attachment
                        ? Array.FindIndex(declaration, pass => pass.Target == attachment.Target)
                        : Array.FindIndex(declaration, pass => pass.Id == source.Id);
                    // A numerical draw reads the previous frame of a target written later in the frame (ThreePingPong).
                    if (source.Kind != SourceKind.Data && producer >= 0 && groupEnds[producer] > i && !(numerical && previousReads.ContainsKey((draw.Id, name))))
                        throw new RenderContractException("THREE_SAMPLER_ORDER", numerical && source.Kind == SourceKind.NumericTarget
                            ? $"{draw.Id}/{name} reads {source.Id}, the target this draw writes (a feedback loop)."
                            : $"{draw.Id}/{name} reads {source.Id} before it is produced.")
                        { Hint = numerical && source.Kind == SourceKind.NumericTarget
                            ? "Write to another WebGLRenderTarget and read this one, or swap two targets each frame ([prev, dst] = [dst, prev])."
                            : "Draw the target before reading it in the same frame." };
                    if (numerical && source.Kind is not (SourceKind.Data or SourceKind.NumericTarget or SourceKind.View))
                        throw ThreeContract.Unsupported($"{draw.Id}/{name} numerical target sample",
                            "Read a DataTexture, a numerical target or an earlier offscreen scene view.");
                    if (source.Kind == SourceKind.View)
                        postReaders.Add(new(draw.Target is null ? "post" : draw.Id, name, source.Id, source.Plane)
                        {
                            ColorIndex = (texture as RenderTargetTexture)?.Location ?? 0, Filter = texture.SamplingFilter, UseFallback = producer < 0,
                            Previous = producer < 0 ? PreviousView(texture) : null
                        });
                }
            }
            postViewInputs = postReaders.ToArray();
            foreach (var material in optionalColors.Select(variant => variant.Material).Distinct())
            {
                if (!material.UsesFullscreenVertex() || material.UsesTranslucentProgram)
                    throw ThreeContract.Unsupported("FullScreenQuad.material", "Use the fullscreen built-in vertex shader and an opaque fragmentShader.");
                foreach (var (name, texture) in material.Samplers)
                    if (RequireSource(texture, name).Kind == SourceKind.Cube)
                        throw new RenderContractException("THREE_CUBE_QUAD", "Use samplerCube on a scene mesh ShaderMaterial.");
            }
            if (createdResources is { } resources)
            {
                foreach (var data in resources.Textures) _ = RequireSource(data, "DataTexture");
                foreach (var image in resources.Images) _ = RequireSource(image, "TextureLoader");
            }
            if (ScreenBackground is { } background) _ = RequireSource(background, "Scene.background");
        }

        internal bool NeedsViewCopy(ThreeDraw draw, RenderTargetTexture plane)
        {
            if (draw.AttachmentGroup is null) return true;
            return recipeOrder.Any(recipe => recipe.Material.Samplers.Any(pair =>
                    VersionedInput(recipe.Material, pair.Key, pair.Value) == plane)) ||
                declaration.Any(reader => reader.Material is { } material &&
                    material.SamplerNames.Any(name => PassTexture(reader, name) == plane));
        }

        private void AddMipViewReaders(ThreeDraw[] draws, int main, List<RenderViewPostInput> readers)
        {
            if (composer is { EffectCount: > 0 }) AddEffectViewReaders(draws, readers);
            for (int i = 0; i < main; i++)
            {
                var draw = draws[i];
                if (draw.Scene is null || draw.LoadsTarget || draw.Target is not { DepthOnly: false, texture.NeedsResolvedImage: true }) continue;
                foreach (var plane in draw.Target.textures)
                    if (NeedsViewCopy(draw, plane))
                        readers.Add(new(AttachmentId(draw.Id, plane.Location), "resolvedColor", draw.Id)
                            { ColorIndex = plane.Location, Filter = TextureFilter.Nearest });
            }
        }

        private void FreezeTargetColorUsage()
        {
            depthOnlyViews.Clear();
            deferredColorViews.Clear();
            promotedColorViews.Clear();
            pendingViewColors.Clear();
            targetColorReasons.Clear();
            targetColorDiagnostic = null;
            var candidates = declaration.Take(mainDraw)
                .Where(draw => !draw.LoadsTarget && draw.OrthographicCamera is not null && draw.Layout?.Depth is not null)
                .ToArray();
            if (candidates.Length == 0) return;

            // The cooked slots cover mesh materials (including the cube scene), registered
            // optional quads and the final screen quad. Main/presentation readback and cube
            // output use separate attachments. Any feedback read also needs a sampler slot.
            var direct = new Dictionary<WebGLRenderTarget, string>();
            string? switchable = null;
            foreach (var (_, name, texture, _) in samplerSlots)
            {
                if (texture is not RenderTargetTexture color || sources[texture].Kind != SourceKind.View) continue;
                direct.TryAdd(color.Target, name);
                // RequireCompatibleView accepts all cooked view targets with a matching
                // live sampler layout. The slot's original Texture can itself be edited,
                // so neither its current filters nor its target format prove exclusion.
                switchable ??= name;
            }

            foreach (var draw in candidates)
            {
                var target = draw.Target!;
                string reason;
                if (target.texture.NeedsResolvedImage && !target.DepthOnly)
                    reason = target.texture.generateMipmaps ? "kept (mip generation)" : "kept (view sampler)";
                else if (target.DepthOnly)
                    reason = "omitted (explicit depthOnly)";
                else if (direct.TryGetValue(target, out string? reader))
                    reason = $"kept (color sampler '{reader}')";
                else if (createdResources is null)
                    reason = "kept (no closed ThreeScene.Create() resource set)";
                else if (switchable is not null)
                {
                    depthOnlyViews.Add(target);
                    deferredColorViews.Add(draw.Id, target);
                    reason = $"omitted until a color sampler switches to this target (for example '{switchable}')";
                }
                else
                {
                    depthOnlyViews.Add(target);
                    reason = "omitted (Cook found no possible color reader)";
                }
                targetColorReasons.Add(draw.Id, reason);
            }
            UpdateTargetColorDiagnostic();
        }

        private void UpdateTargetColorDiagnostic()
            => targetColorDiagnostic = string.Join('\n', targetColorReasons.Select(pair =>
                $"THREE_TARGET_COLOR {pair.Key}: color and object IDs {pair.Value}."));

        private ThreeTextureSource RequireSource(Texture texture, string name)
        {
            if (texture is RenderTargetTexture { Target.DepthOnly: true })
                throw new RenderContractException("THREE_TARGET_DEPTH_ONLY", $"Sampler '{name}' needs depthTexture for a depth-only target.");
            if (LayeredOf(texture) is { } layered)
            {
                // sampler3D / sampler2DArray read the converted rows of the backing DataTexture.
                layered.Refresh();
                if (!layeredSources.Contains(layered)) layeredSources.Add(layered);
                texture = layered.Backing;
            }
            if (sources.TryGetValue(texture, out var source)) return source;
            if (texture is DepthTexture composerDepth && composer?.Target?.depthTexture == composerDepth)
            {
                // The EffectComposer target depth is the RenderPass scene depth.
                sources.Add(composerDepth, source = new("three-composer-depth", SourceKind.Main, composerDepth, RenderViewPlane.Depth));
                return source;
            }
            if (texture is CubeRenderTargetTexture cube)
            {
                CheckCubeTexture(cube, name);
                sources.Add(cube, source = new(CubeId, SourceKind.Cube, cube, RenderViewPlane.Color));
                return source;
            }
            var target = texture is RenderTargetTexture color ? color.Target : (texture as DepthTexture)?.Owner;
            if (target is not null && cookedTargets.TryGetValue(target, out var cooked))
            {
                target.texture.CheckSampler("WebGLRenderTarget");
                if (target.textures.Count > 1)
                    throw new RenderContractException("THREE_TARGET_MRT_OUTPUT",
                        $"Sampler '{name}' needs a recorded MRT producer. Render all attachments before sampling textures[i].");
                if (target.format == RedFormat || target.texture.NeedsResolvedImage)
                    throw new RenderContractException("THREE_TARGET_NUMERIC_NOT_COOKED",
                        "Record the producer during Cook. Use RedFormat on a numerical fullscreen draw before the main camera.");
                if (texture is DepthTexture depth)
                {
                    if (depth != cooked.Layout.Depth || depth.Layout != cooked.Layout.DepthSampler)
                        throw new RenderContractException("THREE_TARGET_LAYOUT_CHANGED", "Use the cooked depth attachment and its original sampler.");
                    depth.CheckSceneSampler($"Sampler '{name}'", offscreen: true);
                }
                source = new(cooked.Id, SourceKind.View, texture, texture is DepthTexture ? RenderViewPlane.Depth : RenderViewPlane.Color);
                sources.Add(texture, source);
                return source;
            }
            if (texture is ImageTexture image)
            {
                if (createdResources is null || !createdResources.Images.Contains(image))
                    throw new RenderContractException("THREE_TEXTURE_NOT_COOKED", $"TextureLoader '{image.url}': the image belongs to another scene factory.");
                source = new(Name("threeImage", (uint)imageLayouts.Count), SourceKind.Data, image, RenderViewPlane.Color);
                imageLayouts.Add(image, image.ImageLayout());
                if (image is CanvasTexture canvas)
                {
                    if (canvas.image.Columns == 0 || canvas.image.Rows == 0)
                        throw CanvasError("SIZE", "CanvasTexture requires a canvas with positive width and height.");
                    canvasLayouts.Add(canvas, (canvas.image.Columns, canvas.image.Rows, canvas.version));
                }
                sources.Add(image, source);
                return source;
            }
            if (texture is not DataTexture data)
                throw new RenderContractException("THREE_SAMPLER_PRODUCER", $"Sampler '{name}' requires a target produced in the recorded frame.");
            if (createdResources is { } resources && !resources.Textures.Contains(data))
                throw new RenderContractException("THREE_DATA_NOT_COOKED", "Create DataTexture inside ThreeScene.Create().");
            _ = ThreeImageSampler.For(data);
            source = new(Name("threeData", (uint)dataLayouts.Count), SourceKind.Data, data, RenderViewPlane.Color);
            dataLayouts.Add(data, (data.Layout, data.flipY, data.anisotropy, 0));
            sources.Add(data, source);
            return source;
        }

        private ShaderSampled2D MaterialSampler(ShaderGraphBuilder graph, string name, ShaderMaterial material, bool auxiliaryMap = false)
        {
            if (LayeredOf(material.Samplers[name]) is { } layered)
            {
                // Raw texel loads; ShaderGlslCompiler.BindVolume adds the filtering of the declared layout.
                _ = sources[layered.Backing];
                return graph.StorageBuffer(name, layered.Backing.SamplingMip);
            }
            var source = sources[VersionedInput(material, name, material.Samplers[name])];
            if (!graph.ThreeAuthoredGlsl && !auxiliaryMap && source.Texture is DataTexture data) data.CheckSampler("DataTexture");
            var sampler = source.Kind switch
            {
                SourceKind.Data when graph.ThreeAuthoredGlsl || auxiliaryMap => graph.ThreeUploadedImage(name, source.Texture),
                SourceKind.Data => graph.StorageBuffer(name, source.Texture.SamplingMip, source.Texture is DataTexture { IsHalf: true }),
                SourceKind.NumericTarget => graph.ThreeTargetImage(name, (RenderTargetTexture)source.Texture),
                _ => graph.Texture2D(name, source.Plane == RenderViewPlane.Depth ? ShaderSemantic.None : ShaderSemantic.LinearColor)
            };
            sampler.ThreeTarget = source.Kind != SourceKind.Data;
            sampler.CompareLessOrEqual = source.Texture is DepthTexture { compareFunction: LessEqualCompare };
            sampler.ThreeLinearDepthCompare = source.Texture is DepthTexture { UsesLinearComparison: true };
            if (source.Texture is ImageTexture image) image.BindSampler(sampler);
            return sampler;
        }

        private void CheckResourceLayouts()
        {
            foreach (var recipe in recipeOrder) recipe.Material.CheckLayout();
            foreach (var draw in declaration)
            {
                draw.Material?.CheckLayout();
                if (draw.Target is { textures.Count: > 1 } target) CheckAttachments(target);
            }
            foreach (var (data, layout) in dataLayouts)
                if (data.Layout != layout.Layout || data.flipY != layout.FlipRows || data.anisotropy != layout.Anisotropy)
                    throw new RenderContractException("THREE_DATA_LAYOUT_CHANGED", "DataTexture sampler changed after Cook.");
            foreach (var (canvas, layout) in canvasLayouts)
                if (canvas.image.Columns != layout.Width || canvas.image.Rows != layout.Height)
                    throw CanvasError("LAYOUT_CHANGED", "CanvasTexture dimensions are fixed after Cook. Change its pixels and set needsUpdate.");
            foreach (var (image, layout) in imageLayouts)
                if (image.ImageLayout() != layout)
                    throw new RenderContractException("THREE_TEXTURE_LAYOUT_CHANGED", $"TextureLoader '{image.url}': sampler or UV transform changed after Cook.");
        }

        public void UpdateTextures(Action<string, float[]> setData)
        {
            if (frameRejected) return;
            foreach (var layered in layeredSources) layered.Refresh();
            foreach (var (data, cached) in dataLayouts)
            {
                if (data.Version == cached.Version) continue;
                setData(sources[data].Id, data.UploadPixels());
                dataLayouts[data] = (cached.Layout, cached.FlipRows, cached.Anisotropy, data.Version);
            }
            foreach (var (canvas, cached) in canvasLayouts)
            {
                if (canvas.version == cached.Version) continue;
                setData(sources[canvas].Id, canvas.CookPixels().Pixels);
                canvasLayouts[canvas] = (cached.Width, cached.Height, canvas.version);
            }
        }

        public void UpdatePostValues(Action<string?, string, ThreeUniformValue> setValue)
        {
            if (frameRejected) return;
            SubmitComposerValues(setValue);
            for (int i = 0; i < declaration.Length; i++)
            {
                var draw = declaration[i];
                if (!draw.Hold && draw.Material is { } material)
                {
                    bool compute = i < mainDraw || ColorTargetExtent(draw.Target) is not null;
                    string? pass = draw.Target is null ? null : draw.Id;
                    if (SubmitQuadCall(draw.CookIndex, pass, compute, setValue)) continue;
                    if ((iterations.Count != 0 || returnSteps is not null) && commands[i].QuadValues is { } snapshot)
                    {
                        foreach (var (name, value) in snapshot) setValue(pass, name, value.ForPost(compute));
                    }
                    else material.SubmitPostValues(pass, compute, setValue);
                }
            }
        }

        public RenderViews? SceneViews() => BuildViews(null);

        private RenderViews? BuildViews(ThreePresentation.Slot? slot)
        {
            // A rejected frame keeps the last accepted views. Before the first accepted Update, those are
            // the views of the Cook frame (Setup), which still describe the presented scene's samplers.
            if (frameRejected && slot is null && views is not null) return views;
            int count = 0;
            var previousViews = slot is not null ? ReferenceEquals(slot.Plan, activePlan) ? slot.Views : null :
                ReferenceEquals(viewPlan, activePlan) ? views : activePlan.ViewCache;
            RenderViews? result;
            uint? mainLayers = useInstanceLayers ? drawLayers[mainDraw] : null;
            var cube = SceneCube();
            bool dirty = previousViews is null || previousViews.CubeCapture != cube || previousViews.MainLayers != mainLayers || previousViews.RetainInactiveViews != retainInactiveViews ||
                (layersChanged || slot is not null) && !SameLayers(previousViews.InstanceLayers, instanceLayers);
            // Membership and sampler routes are owned by the active draw plan. A new
            // camera pose can keep the contract, even though the draw needs a fresh view.
            // The cube capture is part of the contract by value (dirty compares it) and its
            // sampler readers by the plan's array, like the 2D view readers.
            bool contractChanged = dirty || !ReferenceEquals(slot?.Plan ?? viewPlan, activePlan) ||
                !ReferenceEquals(contractCubeInputs, cubeMaterialInputs) ||
                !ReferenceEquals(contractMaterialInputs, materialViewInputs) ||
                !ReferenceEquals(contractPostInputs, postViewInputs);
            for (int i = 0; i < mainDraw; i++)
            {
                var draw = commands[i];
                if (draw.LoadsTarget || draw.SceneCamera is null || draw.Target is not { } target) continue;
                string id = declaration[i].Id;
                var cameraValue = DrawCamera(i);
                var format = ViewFormat(target);
                var layout = draw.Layout!.Value;
                var extent = RenderViewExtent.Fixed(layout.Width, layout.Height);
                if (count >= offscreenViews.Length) Array.Resize(ref offscreenViews, count + 1);
                var previous = previousViews is not null && count < previousViews.Views.Count ? previousViews.Views[count] : null;
                uint layers = draw.Hold ? 0 : useInstanceLayers ? drawLayers[i] : uint.MaxValue;
                bool depthOnly = target.DepthOnly || draw.OrthographicCamera is not null &&
                    depthOnlyViews.Contains(target) && !promotedColorViews.Contains(target);
                if (previous is null || previous.Clear != draw.Clear || previous.Id != id || previous.Camera != cameraValue || previous.Extent != extent ||
                    previous.Layers != layers || previous.DepthOnly != depthOnly || previous.Hold != draw.Hold ||
                    previous.Msaa != (RenderMsaaSamples)target.samples)
                {
                    offscreenViews[count] = new(id, cameraValue, extent, format,
                        RetainDepth: layout.Depth is not null, Layers: layers,
                        ExcludeReaders: true) { DepthOnly = depthOnly, Hold = draw.Hold, Msaa = (RenderMsaaSamples)target.samples,
                        AttachmentGroup = draw.AttachmentGroup, Resume = draw.Resume, ColorCount = target.textures.Count, Clear = draw.Clear };
                    contractChanged |= previous is null || previous.Id != id || previous.Extent != extent ||
                        previous.Layers != layers || previous.DepthOnly != depthOnly || previous.ColorFormat != format ||
                        previous.RetainDepth != (layout.Depth is not null) || previous.Msaa != (RenderMsaaSamples)target.samples ||
                        (previous.Camera.ThreeCamera is null) != (cameraValue.ThreeCamera is null) ||
                        previous.Camera.JitterPixels != cameraValue.JitterPixels;
                    dirty = true;
                }
                else offscreenViews[count] = previous;
                count++;
            }
            List<RenderOutputView>? overlays = null;
            for (int i = mainDraw + 1; i < commands.Count; i++)
                if (commands[i].Overlay)
                    (overlays ??= []).Add(new(declaration[i].Id, DrawCamera(i), commands[i].ScreenRect ?? new(0, 0, viewport.innerWidth, viewport.innerHeight),
                        Layers: useInstanceLayers ? drawLayers[i] : uint.MaxValue) { Overlay = commands[i].ScreenRect is null });
            AddSplitViews(ref overlays, useInstanceLayers);
            if (dirty && slot is null && !contractChanged && overlays is null &&
                previousViews?.WithThreeCameras(offscreenViews.AsSpan(0, count)) is { } moved)
                result = moved;
            else if (dirty || (previousViews?.Views.Count ?? 0) != count)
                result = cube is not null || count > 0 || useInstanceLayers || materialViewInputs.Length > 0 || postViewInputs.Length > 0 || retainInactiveViews || activePlan.Color is not null || overlays is not null
                    ? RenderViews.ForThree(offscreenViews.AsSpan(0, count).ToArray(), materialViewInputs, instanceLayers, postViewInputs,
                        mainLayers, retainInactiveViews, activePlan.Color, cube, cubeMaterialInputs,
                        !contractChanged && previousViews?.Views.Count == count ? previousViews.ContractIdentity : null, overlays)
                    : null;
            else result = previousViews;
            if (overlays is not null && result is not null && !result.OutputViews.SequenceEqual(overlays))
                result = result.WithOutputViews(overlays);
            if (slot is not null)
            {
                if (result is not null && !ReferenceEquals(result, previousViews) &&
                    ReferenceEquals(lastPresentationPlan, activePlan) && lastPresentationViews is { } last &&
                    overlays is null && cube is null && last.CubeCapture is null &&
                    last.MainLayers == result.MainLayers && last.RetainInactiveViews == result.RetainInactiveViews &&
                    last.InstanceLayers.SequenceEqual(result.InstanceLayers) &&
                    last.MaterialInputs.SequenceEqual(result.MaterialInputs) && last.PostInputs.SequenceEqual(result.PostInputs) &&
                    ReferenceEquals(last.ColorSchedule, result.ColorSchedule))
                    result = last.WithThreeCameras(offscreenViews.AsSpan(0, count)) ?? result;
                lastPresentationPlan = activePlan;
                return lastPresentationViews = result;
            }
            views = result;
            viewPlan = activePlan;
            contractMaterialInputs = materialViewInputs;
            contractPostInputs = postViewInputs;
            contractCubeInputs = cubeMaterialInputs;
            activePlan.ViewCache = activePlan.LayerCache is not null ? views : null;
            layersChanged = false;
            return views;
        }

        private static bool SameLayers(IReadOnlyList<RenderViewInstanceLayers> previous, RenderViewInstanceLayers[] current)
        {
            if (previous.Count != current.Length) return false;
            for (int i = 0; i < current.Length; i++) if (previous[i] != current[i]) return false;
            return true;
        }

        private static RenderViewColorFormat ViewFormat(WebGLRenderTarget target) => target.type switch
        {
            HalfFloatType => RenderViewColorFormat.Rgba16Float,
            UnsignedByteType => RenderViewColorFormat.Rgba8Unorm,
            _ => RenderViewColorFormat.Rgba32Float
        };

        private static WebGLRenderTarget? TextureTarget(Texture texture)
            => texture is RenderTargetTexture color ? color.Target : (texture as DepthTexture)?.Owner;

        private static PreviousRenderView? PreviousView(Texture texture)
            => TextureTarget(texture) is { } target
                ? new(RenderViewExtent.Fixed(target.width, target.height), ViewFormat(target)) : null;
    }
}
