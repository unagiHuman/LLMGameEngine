using System.Globalization;
using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>Records one main scene render and submits retained values through the Windows game skeleton.</summary>
    public sealed partial class WebGLRenderer
    {
        private readonly Dictionary<ShaderMaterial, ThreeMaterialRecipe> recipes = new();
        private readonly List<ThreeMaterialRecipe> recipeOrder = [];
        private IReadOnlyList<ThreeMaterialRecipe>? shaderRecipes;
        private Dictionary<BufferGeometry, GeometryRegistration> geometries = new();
        private Dictionary<Mesh, InstanceRegistration> instances = new();
        private List<(Object3D Object, int Parent)> nodes = [];
        private readonly List<(InstanceRegistration Entry, N.Matrix4x4 World, float Order)> poseUpdates = [];
        private readonly List<RenderSceneBuilder.WorldEdit> worldEdits = [];
        private TransformTable? transforms;
        private Action<double>? animation;
        private bool frozen;
        private bool initialized;
        private bool selectingInitialView;
        private bool firstUpdateOfReplacement;
        private bool afterInitialCube;
        private (int innerWidth, int innerHeight) viewport = (1280, 720);

        public void SetViewport(int width, int height)
        {
            viewport = (width, height);
            sceneWindow.SetExtent(width, height);
        }

        /// <summary>J10: the host's output in pixels (the drawing buffer it draws now), for a scene created with
        /// CreateScene(..., hostWindow). The window's CSS size comes from <see cref="UpdateHostWindow"/>.</summary>
        public void SetDrawingBuffer(int width, int height)
        {
            if (!hostFollowsDrawingBuffer)
                throw new RenderContractException("THREE_HOST_WINDOW", "Create the scene with CreateScene(..., hostWindow) to give it the window's CSS size.");
            viewport = (width, height);
        }

        /// <summary>J10: true for a scene created with the host window (setSize and setPixelRatio decide the drawing buffer).</summary>
        public bool FollowsHostWindow => hostFollowsDrawingBuffer;

        /// <summary>J10: the host window's CSS size and devicePixelRatio before a frame. When they changed, the window's resize
        /// listeners run now (the scene calls setSize, composer.setSize, camera.updateProjectionMatrix there), so the host can
        /// size its output to the returned <see cref="DrawingBufferRequest"/> before it draws the frame.</summary>
        public (int Width, int Height) UpdateHostWindow(double cssWidth, double cssHeight, double devicePixelRatio)
        {
            if (!hostFollowsDrawingBuffer)
                throw new RenderContractException("THREE_HOST_WINDOW", "Create the scene with CreateScene(..., hostWindow) to give it the window's CSS size.");
            if (!double.IsFinite(cssWidth) || !double.IsFinite(cssHeight) || !double.IsFinite(devicePixelRatio) || devicePixelRatio <= 0)
                throw new RenderContractException("THREE_HOST_WINDOW", $"window {cssWidth}x{cssHeight} at devicePixelRatio {devicePixelRatio}.");
            if ((sceneWindow.innerWidth, sceneWindow.innerHeight, sceneWindow.devicePixelRatio) != (cssWidth, cssHeight, devicePixelRatio))
            {
                sceneWindow.SetExtent(cssWidth, cssHeight, devicePixelRatio);
                using var declarationBudget = UseSceneBudget();
                var previousWindow = currentWindow;
                currentWindow = sceneWindow;
                try { sceneWindow.DispatchResize(); }
                finally { currentWindow = previousWindow; }
            }
            return DrawingBufferRequest;
        }
        public WebGLCapabilities capabilities { get; } = new();
        private uint nextObjectId = 1;
        private uint nextGeometryId;
        // Removed geometry slots are reused so add/remove churn replaces renderer meshes instead of adding new ids.
        private readonly Queue<string> freeGeometryIds = new();
        private List<string>? retiredGeometryIds;
        private RenderBudgetPolicy budget = CurrentDataBudget ?? RenderBudgetPolicy.Compatibility;
        private DataBudgetScope UseSceneBudget() =>
            UseDataBudget(ReferenceEquals(budget, RenderBudgetPolicy.Compatibility) ? CurrentDataBudget : budget);
        private Dictionary<Mesh, float>? renderOrders;
        private bool hasNamedVertexAttributes;

        public int declarationRebuilds { get; private set; }
        public int topologyEdits { get; private set; }
        private string? runtimeDiagnostic;
        public string? lastDiagnostic
        {
            get => runtimeDiagnostic is not null && targetColorDiagnostic is not null
                ? runtimeDiagnostic + "\n" + targetColorDiagnostic
                : runtimeDiagnostic ?? targetColorDiagnostic;
            private set => runtimeDiagnostic = value;
        }

        private sealed record GeometryRegistration(string Id, int Revision, int Position, int Normal, int Uv,
            (BufferAttribute Attribute, int Version)[] Attributes)
        {
            internal static GeometryRegistration From(string id, BufferGeometry g)
                => new(id, g.Revision, g.PositionVersion, g.NormalVersion, g.UvVersion, g.VertexAttributeCount == 0 ? [] :
                    g.VertexAttributes.Select(pair => (pair.Value, pair.Value.Version)).ToArray());

            internal bool Changed(BufferGeometry g)
                => Revision != g.Revision || Position != g.PositionVersion || Normal != g.NormalVersion || Uv != g.UvVersion ||
                    Attributes.Any(attribute => attribute.Version != attribute.Attribute.Version);
        }

        private sealed record InstanceRegistration(string Id, uint ObjectId, Mesh Mesh, BufferGeometry Geometry, Material Material)
        {
            internal N.Matrix4x4 World { get; set; }
            internal string? GeometryId { get; init; }
            internal float Order { get; set; }
            internal bool FrustumCulled { get; set; }
            internal bool CastShadow { get; set; }
            internal bool ReceiveShadow { get; set; }
            /// <summary>Draws the mesh with a material it had at an earlier render of the frame.</summary>
            internal bool Swap { get; init; }
            internal bool Matches(Mesh mesh, BufferGeometry geometry) => ReferenceEquals(Geometry, geometry) && ReferenceEquals(Material, mesh.material);
        }

        public void setAnimationLoop(Action<double>? callback) => animation = callback;
        public void setAnimationLoop(Action callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            animation = _ => callback();
        }

        public void render(Scene scene, PerspectiveCamera camera)
        {
            ArgumentNullException.ThrowIfNull(scene);
            ArgumentNullException.ThrowIfNull(camera);
            RecordReflectors(scene, camera);
            AddDraw(scene, camera, null);
        }

        public void render(Scene scene, OrthographicCamera camera)
        {
            ArgumentNullException.ThrowIfNull(scene);
            ArgumentNullException.ThrowIfNull(camera);
            if (activeTarget is not null && ScreenPlane(scene) is { } plane)
            {
                // The plane's vertex shader ignores the camera and the mesh matrices, so the draw
                // writes every texel of the target from the plane's uv: the same draw as a FullScreenQuad.
                plane.CheckAlive();
                AddDraw(null, null, plane);
                SnapshotQuadSamplers(plane);
                return;
            }
            bool overlay = activeTarget is null && depthClearRequested && !autoClear;
            if (activeTarget?.depthTexture is null && !overlay)
                throw new RenderContractException("THREE_ORTHOGRAPHIC_TARGET",
                    "Render an OrthographicCamera to a WebGLRenderTarget with a DepthTexture before the main camera, or draw it over the screen after autoClear = false and clearDepth().");
            AddDraw(scene, null, null, camera);
        }

        private void Advance(double milliseconds)
        {
            using var declarationBudget = UseSceneBudget();
            if (animation is not null)
            {
                commands.Clear();
                requestedCube = null;
                activeTarget = null;
                clearRequested = depthClearRequested = false;
                colorClears = null;
                composerSelection = null;
                double? oldTime = Clock.FrameMilliseconds;
                Clock.FrameMilliseconds = milliseconds;
                var previousWindow = currentWindow;
                bool previousCallback = inAnimationCallback;
                currentWindow = sceneWindow;
                inAnimationCallback = true;
                MaterialAssignments.End();
                try
                {
                    if (!hostFollowsDrawingBuffer && lastViewport != viewport) // J10: else UpdateHostWindow sends resize
                    {
                        sceneWindow.DispatchResize();
                        lastViewport = viewport;
                    }
                    using (RenderCpuPreparationDiagnostics.Measure(RenderCpuPreparationPhase.ThreeAnimationCallback))
                    {
                        if (System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
                            ThreeAnimationObserver.Invoke(animation, milliseconds);
                        else animation(milliseconds);
                    }
                    ResolveMaterialSwaps();
                    ResolveTreeMoves();
                }
                finally
                {
                    currentWindow = previousWindow;
                    inAnimationCallback = previousCallback;
                    Clock.FrameMilliseconds = oldTime;
                    MaterialAssignments.End();
                }
            }
            if (clearRequested)
                throw ThreeContract.Unsupported("WebGLRenderer.clear() without a following draw");
            CheckComposerDraws();
            if (!frozen || returnSteps != null && animation != null) ResolveTargetReturns();
        }

        /// <summary>Record the initial main pass at time zero and enumerate its shader recipes on the CPU.</summary>
        public IReadOnlyList<ThreeMaterialRecipe> CapturePrograms()
        {
            if (!frozen)
            {
                // A product repeats shader declarations after the factory scope has closed.
                using var declarationBudget = UseSceneBudget();
                recipes.Clear();
                recipeOrder.Clear();
                forwardRecipes.Clear();
                forwardUv1Recipes.Clear();
                instancedForwardRecipes.Clear();
                instancedUv1Recipes.Clear();
                forwardRecipeOrder.Clear();
                batchRecipes.Clear();
                swapBatchRecipes.Clear();
                hasShaderBatches = false;
                hasGroupedTransparency = false;
                sources.Clear();
                dataLayouts.Clear();
                layeredSources.Clear();
                imageLayouts.Clear();
                canvasLayouts.Clear();
                if (createdResources is { } created)
                    foreach (var material in created.Materials)
                    {
                        material.RefreshCookDefinesAndDefaults(empty => { if (!created.Textures.Contains(empty)) created.Textures.Add(empty); });
                        material.RefreshCookSamplers();
                    }
                Advance(0);
                Display = DisplaySettings();
                declaration = commands.ToArray();
                BindRecordedSamplers();
                ScreenBackground = ReadScreenBackground(declaration);
                (mainDraw, groupEnds, usesOffscreenCameras) = DescribeDraws(declaration);
                offCenterCameras = declaration.Any(draw => draw.Camera is not null && OffCenter(draw.Projection));
                RegisterCookResources();
                FreezeCube();
                FreezeSceneLayers();
                Collect();
                softSpotShadows = shadowMap.type == PCFSoftShadowMap &&
                    declaration[mainDraw].Scene?.ForwardNodes().Lights.Any(light => light is SpotLight) == true;
                // WebGL's default framebuffer blends the already converted fragments.
                // Keep render targets and composer inputs in their original linear space.
                if (CompensateScreen && (nodes.Any(pair => pair.Object is Mesh { material: BillboardMaterial { blending: AdditiveBlending, map: not null } }) ||
                    createdResources?.BillboardMaterials.Any(m => !m.Disposed && m.blending == AdditiveBlending && m.map is not null) == true))
                {
                    if (ScreenBackground is not null || declaration.Any(d => d.Scene?.background is HDRTexture))
                        throw new RenderContractException("THREE_ADDITIVE_BACKGROUND",
                            "Mapped additive billboards on screen require a clear color or sky geometry. Use a render target for a texture background.");
                    Display = Display with { BlendOnScreen = true };
                }
                SelectDirectOutput();
                foreach (var (node, _) in nodes)
                {
                    if (node is Mesh registered)
                    {
                        registered.geometry.CheckAlive();
                        registered.material.CheckAlive();
                        CheckCookMaterial(registered.material);
                    }
                    if (node is Points { material: ShaderMaterial pointShader })
                    {
                        CapturePointShader(pointShader);
                        continue;
                    }
                    if (node is Points { material: PointsMaterial } or Sprite { material: SpriteMaterial })
                    {
                        CaptureBillboardMaterial((BillboardMaterial)((Mesh)node).material);
                        continue;
                    }
                    if (node is Points or Sprite || node is Mesh { material: BillboardMaterial })
                        throw new RenderContractException("THREE_BILLBOARD_MATERIAL", "Use PointsMaterial or ShaderMaterial on Points and SpriteMaterial on Sprite.");
                    if (node is Mesh batch && IsBatch(batch))
                    {
                        CaptureBatch(batch);
                        continue;
                    }
                    if (node is Mesh { material: ShaderMaterial shader }) CaptureMaterial(shader);
                    if (node is Mesh { material: MeshColorMaterial standard } mesh)
                        CaptureForwardMaterial(standard, aoUv1: ThreeForwardMaterial.UseSecondaryUv(standard, mesh.geometry));
                }
                CheckTransparentBatchQueue();
                CaptureSwapBatches();
                if (composer is { EffectCount: > 0 }) CaptureEffectMaterials(composer);
                if (createdResources is { } resources)
                {
                    var accounted = recipeOrder.Select(recipe => recipe.Material).Concat(cookedQuads).ToHashSet();
                    foreach (var material in resources.Materials)
                        if (!material.UsedAsQuad && accounted.Add(material)) CaptureMaterial(material);
                    foreach (var material in resources.BillboardMaterials)
                        if (!material.Disposed) CaptureBillboardMaterial(material);
                    foreach (var material in resources.ForwardMaterials)
                        if (!material.Disposed && !instancedForwardRecipes.ContainsKey(material) && !instancedUv1Recipes.ContainsKey(material))
                            CaptureForwardMaterial(material);
                }
                FreezeResources();
                FreezeComposer();
                ShareMaterialPrograms();
                InitializeDrawPlan();
                shaderRecipes = ShaderRecipes();
                frozen = true;
            }
            return shaderRecipes!;
        }

        private void CaptureMaterial(ShaderMaterial material)
        {
            if (recipes.ContainsKey(material)) return;
            var recipe = new ThreeMaterialRecipe(Name("threeMaterial", (uint)recipeOrder.Count), material)
            {
                PerViewCamera = usesOffscreenCameras, OffCenterCamera = offCenterCameras,
                ScreenOutput = CompensateScreen ? Display : null,
                Sample = (name, graph) => MaterialSampler(graph, name, material)
            };
            recipes.Add(material, recipe);
            recipeOrder.Add(recipe);
        }

        private void CheckCookMaterial(Material material)
        {
            if (createdResources is not { } resources) return;
            bool registered = material switch
            {
                ShaderMaterial shader => resources.Materials.Contains(shader),
                MeshColorMaterial standard => resources.ForwardMaterials.Contains(standard),
                BillboardMaterial billboard => resources.BillboardMaterials.Contains(billboard),
                _ => false
            };
            if (!registered) throw new RenderContractException("THREE_MATERIAL_NOT_COOKED", material is ShaderMaterial
                ? "Create ShaderMaterial inside ThreeScene.Create()." : "Create the material inside ThreeScene.Create().");
        }

        private void ShareMaterialPrograms()
        {
            bool volume = forwardRecipeOrder.Any(r => r.Standard?.Material is MeshPhysicalMaterial { transmission: > 0, thickness: > 0 });
            // Material IDs keep independent values and textures. For stock shaders,
            // fog and shadow/side selection are uniforms, instance flags or Cook variants.
            var forwardPrograms = new Dictionary<ThreeForwardMaterial.ProgramShape, ThreeMaterialRecipe>();
            var programs = new Dictionary<(string Vertex, string Fragment, string Uniforms, bool Transparent, bool StraightBlend, float? Displacement, bool ToneMapped, bool InvertFacing, string Samplers, bool BillboardCoverage),
                ThreeMaterialRecipe>();
            var instancedPrograms = new Dictionary<(ShaderMaterial Material, bool InstanceColor, string InstanceAttributes), ThreeMaterialRecipe>();
            foreach (var recipe in recipeOrder)
            {
                var material = recipe.Material;
                if (recipe.Standard is { } standard)
                {
                    standard.VolumeBackground = volume;
                    if (standard.Imported is not null) continue;
                    var map = material.Samplers.TryGetValue("map", out var texture) ? sources[texture] : null;
                    var shape = standard.Shape(map);
                    if (forwardPrograms.TryGetValue(shape, out var shared)) recipe.SharedProgram = shared;
                    else forwardPrograms.Add(shape, recipe);
                    continue;
                }
                if (recipe.Instanced is { } instanced && !recipe.PointQuad)
                {
                    // InstancedMeshes that draw one ShaderMaterial with the same instance inputs cook the same GLSL.
                    // Each keeps its own material ID, object matrix and values; only the Cook program is shared,
                    // so splitting a list into many InstancedMeshes does not multiply distinct Cook entries.
                    var instancedKey = (material, instanced.HasInstanceColor, string.Join(';', recipe.InstanceAttributes
                        .OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + ":" + pair.Value)));
                    if (instancedPrograms.TryGetValue(instancedKey, out var first)) recipe.SharedProgram = first;
                    else instancedPrograms.Add(instancedKey, recipe);
                    continue;
                }
                if (recipe.PointQuad || recipe.Instanced is not null || recipe.InstanceAttributes.Count != 0) continue;
                if (SamplerProgramSignature(recipe) is not { } samplers) continue;
                var key = (material.CookVertexSource, material.fragmentShader, material.UniformSignature(), material.UsesTranslucentProgram,
                    material.CaptureBlend() is not null, material.displacementBound, material.toneMapped, material.InvertFrontFacing, samplers,
                    recipe.BillboardAlphaTest && material.alphaToCoverage);
                if (programs.TryGetValue(key, out var existing)) recipe.SharedProgram = existing;
                else programs.Add(key, recipe);
            }
        }

        /// <summary>
        /// The Cook-visible declaration of each sampler: what MaterialSampler binds into the program
        /// (resource kind, numeric layout, image sampler and storage, target and compare flags).
        /// The texture itself is bound per material ID, so materials whose samplers declare the same
        /// resources share one Cook program. Cube and layered samplers keep their own program.
        /// </summary>
        private static string? SamplerProgramSignature(ThreeMaterialRecipe recipe)
        {
            var samplers = recipe.Material.Samplers;
            if (samplers.Count == 0) return "";
            if (recipe.Sample is not { } sample) return null;
            var parts = new List<string>(samplers.Count);
            foreach (var (name, texture) in samplers.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (texture is CubeRenderTargetTexture || LayeredOf(texture) is not null) return null;
                var sampler = sample(name, ThreeGlslMath.Graph());
                var binding = sampler.Binding;
                parts.Add(string.Join('|', name, binding.Kind, binding.Type, binding.Semantic, binding.NumericTexture, binding.ThreeSampler,
                    sampler.ThreeTarget, sampler.CompareLessOrEqual, sampler.ThreeImage, sampler.NativePostImage, sampler.ThreeLinearDepthCompare));
            }
            return string.Join(';', parts);
        }

        /// <summary>Register the first retained scene on a new skeleton scene owner.</summary>
        public ForwardCamera Setup(RenderSceneBuilder builder, RenderBudgetPolicy? renderBudget = null)
        {
            ArgumentNullException.ThrowIfNull(builder);
            CapturePrograms();
            var render = commands[mainDraw];
            var newBudget = renderBudget ?? RenderBudgetPolicy.Compatibility;
            budget = newBudget;
            acceptedForward.Lighting?.ValidateBudget(budget);
            Collect();
            RefreshWorld(force: true);
            CaptureRenderOrder();
            hasNamedVertexAttributes = recipeOrder.Any(recipe => recipe.UsesVertexAttributes || recipe.InstanceAttributes.Count != 0);

            var oldGeometry = geometries;
            var oldInstances = instances;
            var oldBatches = batches;
            var oldDeformations = deformations;
            var oldSwapInstances = swapInstances;
            var oldSwapBatches = swapBatches;
            geometries = new();
            instances = new();
            batches = new();
            deformations = new();
            // Per-render material copies (Scene.overrideMaterial, swaps between renders) belong to the
            // replaced owner as well. Keeping them registered only there left the new builder without
            // those instances while their old object IDs stayed in the view layers (RENDER_VIEW_INSTANCE).
            swapInstances = new();
            swapBatches = new();
            // A repeated Setup declares a new scene owner. Its geometry takes the ids of the
            // replaced owner in their original order, so the renderer replaces (or keeps
            // byte-identical) meshes instead of adding a new id for every geometry each time.
            var oldFreeGeometryIds = freeGeometryIds.ToArray();
            foreach (var id in oldGeometry.Values.Select(entry => entry.Id).Concat(oldDeformations.Values.Select(entry => entry.Id))
                .Distinct(StringComparer.Ordinal).OrderBy(GeometryOrdinal).ThenBy(id => id, StringComparer.Ordinal))
                freeGeometryIds.Enqueue(id);
            try
            {
                ApplyEdit(builder, candidate =>
                {
                    foreach (var recipe in recipeOrder)
                        candidate.AddMaterial(recipe.Standard is { } standard
                            ? standard.Forward(recipe.Id, standard.Raster(), recipe.InitialForwardValues)
                            : recipe.Material.Forward(recipe.Id, attributeOffsets: recipe.InstanceAttributes.Count != 0 || recipe.UsesVertexAttributes));
                    ApplyTopology(candidate, render.View, out geometries, out instances, out batches);
                });
                deformations = nextDeformations!;
                CommitSwapInstances();
            }
            catch
            {
                nextSwapInstances = null;
                nextSwapBatches = null;
                geometries = oldGeometry;
                instances = oldInstances;
                batches = oldBatches;
                deformations = oldDeformations;
                swapInstances = oldSwapInstances;
                swapBatches = oldSwapBatches;
                freeGeometryIds.Clear();
                foreach (var id in oldFreeGeometryIds) freeGeometryIds.Enqueue(id);
                throw;
            }
            RefreshLayers();
            submittedValues = new ThreeForwardMaterial.Values?[forwardRecipeOrder.Count];
            submittedMaterials = acceptedForward.Materials.ToArray();
            // The first owner registers the Cook view, a replacement the previous view.
            // Both precede the requested camera's first instance selection.
            selectingInitialView = !initialized;
            firstUpdateOfReplacement = initialized;
            afterInitialCube = false;
            if (initialized) RecordRebuild("the skeleton created another scene owner");
            initialized = true;
#if SHADER_DEVELOPMENT_WORKER
            builder.DevelopmentScene = this;
#endif
            return DrawCamera(mainDraw);
        }

        /// <summary>Advance the animation and edit the owned scene. A host supplies its named uniform setter.</summary>
        public ForwardCamera Update(RenderSceneBuilder builder, double milliseconds, Action<string, string, ThreeUniformValue> setUniform)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(setUniform);
            if (!initialized) throw new InvalidOperationException("THREE_RENDERER_SETUP: Call WebGLRenderer.Setup before Update.");
#if SHADER_DEVELOPMENT_WORKER
            // The scene builder is adopted or discarded together with the rules owner.
            builder.SceneGui = sceneWindow.Gui;
#endif

            using (RenderCpuPreparationDiagnostics.Measure(RenderCpuPreparationPhase.ThreeDrawPlan))
                if (!TryAcceptDrawPlan(builder, milliseconds))
                {
                    var previous = DrawCamera(mainDraw);
                    return composer?.SamplingPass is null ? previous : SampleCamera(previous, acceptedSamples);
                }
            initialViewPasses = false;
            var render = commands[mainDraw];
            bool treeChanged = SceneTreeChanged() && !AdoptSameTree();
            if (treeChanged) Collect();
            RefreshWorld(force: treeChanged);
            var view = render.View;
            if (!treeChanged && TrySubmitTransforms(builder, render))
                return SubmitFrameValues(builder, setUniform, render);

            CaptureRenderOrder();
            bool topologyChanged = treeChanged;
            poseUpdates.Clear();
            bool swapBatchChanged = false;
            // ApplyTopology rebuilds all poses from the new tree. A mesh removed
            // after capture no longer has a rank in the current render order.
            if (!treeChanged)
            {
                foreach (var entry in instances.Values)
                {
                    var mesh = entry.Mesh;
                    if (!entry.Matches(mesh, DrawGeometry(mesh)) || DeformedDraw(mesh) != deformations.ContainsKey(mesh)) { topologyChanged = true; continue; }
                    var world = DrawWorld(mesh);
                    float order = Order(mesh, view);
                    if (entry.World != world || entry.Order != order || entry.FrustumCulled != mesh.frustumCulled ||
                        entry.CastShadow != CastShadow(entry) || entry.ReceiveShadow != ReceiveShadow(entry))
                        poseUpdates.Add((entry, world, order));
                }
                if (swapInstances.Count != 0 || swapBatches.Count != 0 || commands.Any(static draw => draw.Materials is not null))
                {
                    if (SwapInstancesChanged()) topologyChanged = true;
                    else
                    {
                        foreach (var pair in swapBatches)
                            if (SwapBatchChanged(pair, view)) { swapBatchChanged = true; break; }
                        foreach (var entry in swapInstances.Values)
                        {
                            var world = DrawWorld(entry.Mesh);
                            float order = Order(entry.Mesh, view, entry.Material);
                            if (entry.World != world || entry.Order != order || entry.FrustumCulled != entry.Mesh.frustumCulled ||
                                entry.CastShadow != CastShadow(entry) || entry.ReceiveShadow != ReceiveShadow(entry))
                                poseUpdates.Add((entry, world, order));
                        }
                    }
                }
            }
            bool geometryChanged = false;
            foreach (var (geometry, registration) in geometries)
                if (registration.Changed(geometry)) { geometryChanged = true; break; }
            bool deformationChanged = CollectDeformations(out bool rebuildDeformation);
            bool batchChanged = false;
            foreach (var entry in batches.Values)
            {
                if (!treeChanged && !batchChanged)
                    batchChanged = BatchChanged(entry, BatchCastShadow(entry.Mesh), BatchReceiveShadow(entry.Mesh), BatchOrder(entry.Mesh, view));
                topologyChanged |= entry.Geometry != entry.Mesh.geometry || !MatchesBatchMaterial(batchRecipes[entry.Mesh], entry.Mesh);
            }
            bool sceneChanged = topologyChanged || geometryChanged || batchChanged || swapBatchChanged || deformationChanged;
            if (sceneChanged || (poseUpdates.Count != 0 && !TrySubmitPoseWorlds(builder)))
                ApplySceneChanges(builder, view, topologyChanged, geometryChanged, batchChanged, swapBatchChanged, deformationChanged, rebuildDeformation);
            CacheTransformSlots(render);
            return SubmitFrameValues(builder, setUniform, render);
        }

        // The general draw path has already checked registration, order and visibility, including
        // multi-view draws. Use the same atomic transform proof as the single-draw path.
        private N.Matrix4x4[] poseWorlds = [];
        private bool TrySubmitPoseWorlds(RenderSceneBuilder builder)
        {
            worldEdits.Clear();
            if (poseWorlds.Length < poseUpdates.Count) Array.Resize(ref poseWorlds, poseUpdates.Count);
            foreach (var (entry, world, order) in poseUpdates)
            {
                if (order != entry.Order || entry.FrustumCulled != entry.Mesh.frustumCulled ||
                    entry.CastShadow != CastShadow(entry) || entry.ReceiveShadow != ReceiveShadow(entry) ||
                    entry.Material.UsesTranslucentProgram) return false;
                int slot = worldEdits.Count;
                poseWorlds[slot] = world;
                worldEdits.Add(new(entry.Id, entry.ObjectId, slot));
            }
            if (!builder.TrySetWorlds(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(worldEdits), poseWorlds))
                return false;
            foreach (var (entry, world, _) in poseUpdates) entry.World = world;
            return true;
        }

        private void ApplySceneChanges(RenderSceneBuilder builder, N.Matrix4x4 view, bool topologyChanged, bool geometryChanged,
            bool batchChanged, bool swapBatchChanged, bool deformationChanged, bool rebuildDeformation)
        {
            if (topologyChanged)
            {
                Dictionary<BufferGeometry, GeometryRegistration>? nextGeometry = null;
                Dictionary<Mesh, InstanceRegistration>? nextInstances = null;
                Dictionary<Mesh, Batch>? nextBatches = null;
                retiredGeometryIds = [];
                try
                {
                    ApplyEdit(builder, candidate => ApplyTopology(candidate, view, out nextGeometry, out nextInstances, out nextBatches));
                }
                catch
                {
                    nextSwapInstances = null;
                    nextSwapBatches = null;
                    throw;
                }
                (geometries, instances, batches) = (nextGeometry!, nextInstances!, nextBatches!);
                deformations = nextDeformations!;
                CommitSwapInstances();
                foreach (var retired in retiredGeometryIds) freeGeometryIds.Enqueue(retired);
                retiredGeometryIds = null;
                RefreshLayers();
                topologyEdits++;
            }
            else
            {
                Dictionary<BufferGeometry, GeometryRegistration>? nextGeometry = null;
                pendingBatches.Clear();
                Dictionary<(Mesh Mesh, Material Material), Batch>? nextSwap = null;
                bool batchValuesOnly = !geometryChanged && !rebuildDeformation &&
                    !poseUpdates.Any(pose => pose.Entry.CastShadow != CastShadow(pose.Entry)) &&
                    (!batchChanged || batches.Values.All(entry => CanPatchBatch(entry, swap: false))) &&
                    (!swapBatchChanged || swapBatches.Values.All(entry => CanPatchBatch(entry, swap: true)));
                ApplyEdit(builder, candidate =>
                {
                    if (geometryChanged)
                    {
                        nextGeometry = new(geometries);
                        foreach (var (g, registration) in geometries)
                            if (registration.Changed(g))
                            {
                                Mesh? owner = null;
                                foreach (var (node, _) in nodes)
                                    if (node is Mesh mesh && mesh.geometry == g) { ResolveRecipe(mesh).CheckVertexAttributes(g); owner ??= mesh; }
                                candidate.SetGeometry(registration.Id, g.ToForward(registration.Id, budget, owner is null ? null : ObjectLabel(owner)).Mesh);
                                nextGeometry[g] = GeometryRegistration.From(registration.Id, g);
                            }
                    }
                    foreach (var (entry, world, order) in poseUpdates) ApplyPose(candidate, entry, world, order);
                    if (deformationChanged) ApplyDeformations(candidate);
                    if (batchChanged)
                    {
                        foreach (var (mesh, batch) in batches)
                            if (BatchChanged(batch, BatchCastShadow(mesh), BatchReceiveShadow(mesh), BatchOrder(mesh, view)))
                                pendingBatches.Add((mesh, ApplyBatch(candidate, mesh, batch.GeometryId, batchRecipes[mesh], batch, view)));
                    }
                    if (swapBatchChanged)
                    {
                        nextSwap = new(swapBatches);
                        foreach (var pair in swapBatches)
                            if (SwapBatchChanged(pair, view))
                                nextSwap[pair.Key] = ApplyBatch(candidate, pair.Key.Mesh, pair.Value.GeometryId, SwapBatchRecipe(pair.Key.Mesh, pair.Key.Material),
                                    pair.Value, view, pair.Key.Material);
                    }
                }, batchValuesOnly);
                foreach (var (mesh, value) in pendingDeformations) deformations[mesh] = value;
                pendingDeformations.Clear();
                if (nextGeometry is not null) geometries = nextGeometry;
                if (pendingBatches.Count != 0)
                {
                    // Publish only after the candidate has passed the retained validation.
                    bool membershipChanged = false;
                    foreach (var (mesh, batch) in pendingBatches)
                    {
                        membershipChanged |= batch.Worlds.Length != batches[mesh].Worlds.Length;
                        batches[mesh] = batch;
                    }
                    pendingBatches.Clear();
                    // Rows only carry view layers when a frame selects visibility per draw or scene.
                    if (membershipChanged && useInstanceLayers) RefreshLayers();
                }
                if (nextSwap is not null)
                {
                    bool swapRowsChanged = nextSwap.Any(pair => pair.Value.Worlds.Length != swapBatches[pair.Key].Worlds.Length);
                    swapBatches = nextSwap;
                    if (swapRowsChanged && useInstanceLayers) RefreshLayers();
                }
                foreach (var (entry, world, order) in poseUpdates)
                {
                    (entry.World, entry.Order) = (world, order);
                    SetPoseFlags(entry);
                }
            }
        }

        private ForwardCamera SubmitFrameValues(RenderSceneBuilder builder, Action<string, string, ThreeUniformValue> setUniform,
            ThreeDraw render)
        {
            using var diagnostic = RenderCpuPreparationDiagnostics.Measure(RenderCpuPreparationPhase.ThreeFrameValues);
            var view = render.View;
            SubmitForwardRaster(builder);
            SubmitForwardValues(setUniform);
            foreach (var recipe in recipeOrder)
            {
                if (recipe.Standard is not null) continue;
                recipe.Material.SubmitValues(recipe.Id, setUniform);
                if (!recipe.PerViewCamera)
                    recipe.SubmitCamera(view, render.Projection, render.RenderCamera!.Eye, setUniform);
                if (recipe.Instanced is { } mesh)
                    recipe.SubmitObject(mesh.World, setUniform);
            }
            RefreshLayers(membershipChanged: false);
            // A one-shot cube can need a different instance selection from
            // the normal camera. Check only the transition off that first view.
            afterInitialCube = selectingInitialView && acceptedCube is not null;
            selectingInitialView = false;
            firstUpdateOfReplacement = false;
            var camera = DrawCamera(mainDraw);
            return composer?.SamplingPass is null ? camera : AcceptSamples(camera);
        }

        private void RecordRebuild(string reason)
        {
            declarationRebuilds++;
            lastDiagnostic = "THREE_DECLARATION_REBUILT: WebGLRenderer " + reason;
        }

        private void Collect()
        {
            transformSlots = null;
            nodes.Clear();
            var pending = new Stack<(Object3D Object, int Parent)>();
            foreach (var scene in sceneLayers.Keys)
            {
                pending.Push((scene, -1));
                while (pending.TryPop(out var next))
                {
                    if (next.Parent >= 0 && next.Object is Scene nested && sceneLayers.ContainsKey(nested))
                        throw ThreeContract.Unsupported("WebGLRenderer.render with nested Scene roots");
                    int index = nodes.Count;
                    nodes.Add(next);
                    for (int i = next.Object.children.Count - 1; i >= 0; i--)
                        pending.Push((next.Object.children[i], index));
                }
            }
            transforms = null;
        }

        private readonly Stack<(Object3D Object, int Parent)> sameTreeStack = new();

        /// <summary>
        /// A revision changed, but every scene root holds the objects Collect recorded, in the same order and
        /// under the same parents (a subtree moved to another root and back within the frame, as in
        /// shadowScene.add(group); renderer.render(shadowScene, camera); scene.add(group)). Keep the retained
        /// topology: rebind the moved objects to their rows of the transform table and refresh their worlds.
        /// Returns false, changing nothing, when the content differs or a row is bound elsewhere.
        /// </summary>
        private bool AdoptSameTree()
        {
            if (nodes.Count == 0) return false;
            var pending = sameTreeStack;
            pending.Clear();
            int index = 0;
            bool detached = false;
            foreach (var scene in sceneLayers.Keys)
            {
                pending.Push((scene, -1));
                while (pending.TryPop(out var next))
                {
                    if (index == nodes.Count || !ReferenceEquals(nodes[index].Object, next.Object) || nodes[index].Parent != next.Parent ||
                        next.Parent >= 0 && next.Object is Scene nested && sceneLayers.ContainsKey(nested))
                    {
                        pending.Clear();
                        return false;
                    }
                    var node = next.Object;
                    if (transforms is { } table && !node.BoundTo(table, index))
                    {
                        if (!node.TransformsDetached)
                        {
                            pending.Clear();
                            return false;
                        }
                        detached = true;
                    }
                    int parent = index++;
                    for (int i = node.children.Count - 1; i >= 0; i--) pending.Push((node.children[i], parent));
                }
            }
            if (index != nodes.Count) return false;
            if (transforms is { } rows && (detached || rows.Displaced))
            {
                for (int i = 0; i < nodes.Count; i++)
                {
                    var node = nodes[i].Object;
                    if (!node.TransformsDetached) continue;
                    node.BindTransforms(rows, i);
                    // The world was last computed under the other root. Refresh the subtree from its new parent.
                    rows.Mark(i);
                }
                // Every recorded object is bound to its row again, as after RefreshWorld built the table.
                rows.Displaced = false;
            }
            foreach (var scene in sceneLayers.Keys) sceneRevisions[scene] = scene.TreeRevision;
            return true;
        }

        private void RefreshWorld(bool force)
        {
            if (transforms is null || transforms.Displaced)
            {
                transformSlots = null;
                transforms = new(nodes);
                force = true;
            }
            transforms.Refresh(nodes, force);
        }

        private void ApplyTopology(RenderSceneBuilder candidate, N.Matrix4x4 view,
            out Dictionary<BufferGeometry, GeometryRegistration> nextGeometry,
            out Dictionary<Mesh, InstanceRegistration> nextInstances,
            out Dictionary<Mesh, Batch> nextBatches)
        {
            nextGeometry = new();
            nextInstances = new();
            nextBatches = new();
            var deformed = nextDeformations = new();
            foreach (var (node, _) in nodes)
            {
                if (node is not Mesh mesh) continue;
                var recipe = ResolveRecipe(mesh);
                if (mesh.Deforms && !DeformedDraw(mesh))
                    throw ThreeContract.Unsupported($"{mesh.GetType().Name} '{mesh.name}' with morph targets or a skeleton", "Use a Mesh or SkinnedMesh for GPU deformation.");
                if (DeformedDraw(mesh))
                {
                    recipe.CheckVertexAttributes(mesh.geometry);
                    AddDrawInstance(candidate, mesh, recipe, RegisterDeformation(candidate, mesh, deformed), mesh.geometry, view, nextInstances);
                    continue;
                }
                if (mesh is not (Points or Line) && mesh.geometry.getAttribute("color") is not null)
                    throw new RenderContractException("THREE_ATTRIBUTE_NAME",
                        "The 'color' vertex attribute is read only by Points. Use a custom attribute name with ShaderMaterial on a Mesh.");
                var drawGeometry = DrawGeometry(mesh, recipe);
                recipe.CheckVertexAttributes(drawGeometry);
                if (!nextGeometry.TryGetValue(drawGeometry, out var geometry))
                {
                    if (!geometries.TryGetValue(drawGeometry, out var previousGeometry))
                    {
                        string id = freeGeometryIds.Count != 0 ? freeGeometryIds.Dequeue() : Name("threeGeometry", nextGeometryId++);
#if SHADER_DEVELOPMENT_WORKER
                        if (!candidate.TryAddCaptureGeometry(id, drawGeometry))
#endif
                            candidate.AddRetainedMesh(drawGeometry.ToForward(id, budget, ObjectLabel(mesh)));
                        geometry = GeometryRegistration.From(id, drawGeometry);
                    }
                    else
                    {
                        geometry = previousGeometry;
                        if (geometry.Changed(drawGeometry))
                        {
                            candidate.SetGeometry(geometry.Id, drawGeometry.ToForward(geometry.Id, budget, ObjectLabel(mesh)).Mesh);
                            geometry = GeometryRegistration.From(geometry.Id, drawGeometry);
                        }
                    }
                    nextGeometry.Add(drawGeometry, geometry);
                }
                if (IsBatch(mesh))
                {
                    nextBatches.Add(mesh, ApplyBatch(candidate, mesh, geometry.Id, recipe, batches.GetValueOrDefault(mesh), view));
                    continue;
                }
                AddDrawInstance(candidate, mesh, recipe, geometry.Id, drawGeometry, view, nextInstances);
            }
            foreach (var (mesh, prior) in instances)
                if (!nextInstances.ContainsKey(mesh)) candidate.RemoveInstance(prior.Id);
            ApplySwapInstances(candidate, view, nextGeometry);
            foreach (var (mesh, prior) in batches)
                if (!nextBatches.ContainsKey(mesh)) RemoveBatch(candidate, prior);
            foreach (var (geometry, prior) in geometries)
                if (!nextGeometry.ContainsKey(geometry))
                {
                    candidate.RemoveGeometry(prior.Id);
                    retiredGeometryIds?.Add(prior.Id);
                }
            foreach (var (mesh, prior) in deformations)
                if (!deformed.ContainsKey(mesh))
                {
                    candidate.RemoveGeometry(prior.Id);
                    retiredGeometryIds?.Add(prior.Id);
                }
        }

        private Dictionary<Mesh, Deformation>? nextDeformations;
        private bool DeformedDraw(Mesh mesh) => mesh.Deforms && mesh is not Points && !IsBatch(mesh);

        private void AddDrawInstance(RenderSceneBuilder candidate, Mesh mesh, ThreeMaterialRecipe recipe, string geometryId,
            BufferGeometry drawGeometry, N.Matrix4x4 view, Dictionary<Mesh, InstanceRegistration> nextInstances)
        {
            float order = Order(mesh, view);
            if (instances.TryGetValue(mesh, out var previous))
            {
                var entry = previous with { Geometry = drawGeometry, Material = mesh.material, World = DrawWorld(mesh), Order = order };
                if (!ReferenceEquals(previous.Geometry, drawGeometry) || previous.GeometryId != geometryId)
                    candidate.SetInstanceGeometry(entry.Id, geometryId);
                entry = entry with { GeometryId = geometryId };
                if (!ReferenceEquals(previous.Material, mesh.material)) candidate.SetInstanceMaterial(entry.Id, recipe.Id);
                ApplyPose(candidate, previous, entry.World, entry.Order);
                SetPoseFlags(entry);
                nextInstances.Add(mesh, entry);
            }
            else
            {
                uint objectId = nextObjectId++;
                string id = Name("threeMesh", objectId);
                // The shared explicit-stream pipeline requires the standard frame bindings.
                // Three materials are unlit, so selecting those bindings adds no shadow response.
                var entry = new InstanceRegistration(id, objectId, mesh, drawGeometry, mesh.material)
                    { World = DrawWorld(mesh), Order = order, GeometryId = geometryId };
                SetPoseFlags(entry);
                candidate.AddInstance(id, geometryId, recipe.Id, entry.World, objectId, castShadow: entry.CastShadow,
                    renderOrder: order, receiveShadow: entry.ReceiveShadow, frustumCulled: entry.FrustumCulled);
                nextInstances.Add(mesh, entry);
            }
        }

        private readonly List<(Mesh Mesh, Batch Batch)> pendingBatches = [];
        private Dictionary<Mesh, (double Group, double Object)>? orderInputs;
        private Dictionary<Mesh, float>? rankedOrders;

        private static (double Group, double Object) OrderInput(Mesh mesh)
        {
            var parent = mesh.parent;
            while (parent is not null && parent is not Group) parent = parent.parent;
            return (parent?.renderOrder ?? 0, mesh.renderOrder);
        }

        private void CaptureRenderOrder()
        {
            renderOrders = null;
            if (!nodes.Any(static entry => entry.Object is Mesh or Group && entry.Object.renderOrder != 0))
            {
                orderInputs = null;
                rankedOrders = null;
                return;
            }
            if (orderInputs is not null)
            {
                int count = 0;
                foreach (var (node, _) in nodes)
                {
                    if (node is not Mesh mesh) continue;
                    if (!orderInputs.TryGetValue(mesh, out var prior) || prior != OrderInput(mesh)) { count = -1; break; }
                    count++;
                }
                if (count == orderInputs.Count)
                {
                    renderOrders = rankedOrders;
                    return;
                }
            }
            var orders = new Dictionary<Mesh, (double Group, double Object)>();
            foreach (var (node, _) in nodes)
            {
                if (node is not Mesh mesh) continue;
                orders.Add(mesh, OrderInput(mesh));
            }
            var sorted = orders.Values.Append((0d, 0d)).Distinct().Order().ToArray();
            if (sorted.Length == 1)
            {
                orderInputs = orders;
                rankedOrders = null;
                return;
            }
            int baseline = Array.BinarySearch(sorted, (0d, 0d));
            // Rank the author numbers to fit the retained Forward float field without tying nearby doubles.
            renderOrders = new(orders.Count);
            foreach (var (mesh, order) in orders) renderOrders.Add(mesh, Array.BinarySearch(sorted, order) - baseline);
            orderInputs = orders;
            rankedOrders = renderOrders;
        }

        private float Order(Mesh mesh, N.Matrix4x4 view) => Order(mesh, view, mesh.material);

        private float Order(Mesh mesh, N.Matrix4x4 view, Material material)
            => renderOrders is { } orders ? orders[mesh] :
                material.UsesTranslucentProgram ? N.Vector3.Transform(mesh.World.Translation, view).Z : 0;

        private void ApplyPose(RenderSceneBuilder candidate, InstanceRegistration entry, N.Matrix4x4 world, float order)
        {
            if (world != entry.World) candidate.SetTransform(entry.Id, world);
            if (order != entry.Order) candidate.SetThreeRenderOrder(entry.Id, order);
            if (entry.FrustumCulled != entry.Mesh.frustumCulled) candidate.SetThreeFrustumCulling(entry.Id, entry.Mesh.frustumCulled);
            if (entry.CastShadow != CastShadow(entry)) candidate.SetCastShadow(entry.Id, CastShadow(entry));
            if (entry.ReceiveShadow != ReceiveShadow(entry)) candidate.SetThreeReceiveShadow(entry.Id, ReceiveShadow(entry));
        }

        private static void ApplyEdit(RenderSceneBuilder builder, Action<RenderSceneBuilder> edit, bool batchValuesOnly = false)
        {
            var result = builder.TryEdit(builder.Revision, edit, batchValuesOnly);
            if (!result.Applied)
            {
                var d = result.Diagnostics[0];
                throw new RenderContractException(d.Code, d.Message) { Hint = d.Hint };
            }
        }

        private static string Name(string prefix, uint id) => prefix + id.ToString(CultureInfo.InvariantCulture);
        private static long GeometryOrdinal(string id) =>
            id.StartsWith("threeGeometry", StringComparison.Ordinal) &&
            uint.TryParse(id.AsSpan("threeGeometry".Length), NumberStyles.None, CultureInfo.InvariantCulture, out uint value) ? value : long.MaxValue;
    }

    /// <summary>Animation callbacks use presentation time. Outside a callback this clock uses a monotonic timer.</summary>
    public sealed class Clock(bool autoStart = true)
    {
        [ThreadStatic] internal static double? FrameMilliseconds;
        private double previous, elapsed;
        public bool autoStart { get; set; } = autoStart;
        public bool running { get; private set; }
        /// <summary>Seconds accumulated by getDelta/getElapsedTime calls (updated only by those calls, as in Three.js).</summary>
        public double elapsedTime => elapsed;

        private static double Now() => FrameMilliseconds ??
            System.Diagnostics.Stopwatch.GetTimestamp() * (1000.0 / System.Diagnostics.Stopwatch.Frequency);

        public void start()
        {
            previous = Now();
            elapsed = 0;
            running = true;
        }

        public void stop()
        {
            getElapsedTime();
            running = false;
            autoStart = false;
        }

        public double getDelta()
        {
            if (autoStart && !running) { start(); return 0; }
            if (!running) return 0;
            double now = Now(), delta = (now - previous) / 1000;
            previous = now;
            elapsed += delta;
            return delta;
        }

        public double getElapsedTime()
        {
            getDelta();
            return elapsed;
        }
    }
}
