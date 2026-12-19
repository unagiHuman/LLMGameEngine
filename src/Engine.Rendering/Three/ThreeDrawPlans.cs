using System.Diagnostics;
using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    public sealed partial class WebGLRenderer
    {
        private sealed record DrawPlan(ThreeDraw[] Draws, int Main, int[] Ends, Dictionary<Scene, uint> Layers,
            SamplerState[] Samplers, RenderViewMaterialInput[] Materials, RenderViewPostInput[] Post, RenderColorSchedule? Color, long Bytes)
        {
            internal LayerBindings? LayerCache;
            internal RenderViews? ViewCache;
            internal bool[]? ComposerPasses;
            internal (int innerWidth, int innerHeight) ComposerViewport;
        }

        private readonly record struct SamplerState(Texture Texture, TextureLayout Layout, TargetLayout? Target)
        {
            internal static SamplerState Capture(Texture texture) => new(texture, texture.Layout,
                TextureTarget(texture) is { } target ? TargetLayout.Capture(target) : null);
        }

        private readonly record struct ViewColorPromotion(string Id, WebGLRenderTarget Target, PreviousRenderView? Previous);

        private readonly LinkedList<DrawPlan> drawPlans = new();
        private DrawPlan activePlan = null!;
        private ThreeDraw[] cookDraws = [];
        private int cookMain;
        private string[] intermediatePasses = [];
        /// <summary>A cooked sampler binding. <c>Draw</c> is the Cook draw of a per-call quad (see QuadCall), or -1 for the material's binding.</summary>
        private readonly record struct SamplerSlot(ShaderMaterial Material, string Name, Texture Texture, int Draw);
        private SamplerSlot[] samplerSlots = [];

        private Texture SlotValue(in SamplerSlot slot)
            => slot.Draw < 0 ? slot.Material.SamplerValue(slot.Name) : quadCalls![slot.Draw]!.Sampler(slot.Name);
        private List<ThreeDraw> previousCommands = [];
        private bool frameRejected;
        private string? frameRejectionReason;
        private long drawPlanBytes;
        /// <summary>
        /// The contract message (code first) that rejected this frame's draws, or null when the frame was accepted.
        /// A rejected frame keeps showing the last accepted frame; hosts report it (GAME_RENDER_REJECTED).
        /// </summary>
        public string? frameRejection => frameRejected ? frameRejectionReason : null;
        /// <summary>Frames rejected since the renderer was created. Each kept the last accepted frame on screen.</summary>
        public long rejectedFrames { get; private set; }
        public long threeReplans { get; private set; }
        public long threePlanCacheHits { get; private set; }
        public double threeLastReplanMilliseconds { get; private set; }

        private void InitializeDrawPlan()
        {
            cookDraws = declaration;
            cookMain = mainDraw;
            // CapturePrograms executes the initial callback on the CPU. A one-time
            // view → numerical bake still needs its first submission to the GPU.
            initialViewPasses = cookDraws.Take(cookMain).SkipWhile(draw => draw.Scene is null)
                .Any(draw => draw.Material is not null);
            intermediatePasses = cookDraws.Skip(cookMain + 1).SkipLast(1).Select(draw => draw.Id)
                .Concat(optionalColors.Select(variant => variant.Id)).ToArray();
            var materials = recipeOrder.Select(recipe => recipe.Material).Concat(cookedQuads)
                .Concat(optionalColors.Select(variant => variant.Material)).Distinct();
            InitializeQuadCalls();
            var perCall = quadCalls is { } calls
                ? calls.Select((call, index) => (call, index)).Where(entry => entry.call is not null).ToArray()
                : [];
            samplerSlots = materials.Where(material => !perCall.Any(entry => entry.call!.Material == material))
                .SelectMany(material => material.Samplers.Select(pair => new SamplerSlot(material, pair.Key, pair.Value, -1)))
                .Concat(perCall.SelectMany(entry => entry.call!.Material.SamplerNames.Select(name =>
                    new SamplerSlot(entry.call.Material, name, QuadSampler(cookDraws[entry.index], entry.call.Material, name), entry.index))))
                .ToArray();
            FreezeTargetColorUsage();
            var color = composer is not null ? ComposerSchedule() : optionalColors.Length == 0 ? null
                : new RenderColorSchedule(optionalColors.Select(variant => variant.Id).ToArray(), []);
            activePlan = MakeDrawPlan(declaration, mainDraw, groupEnds, sceneLayers,
                samplerSlots.Select(slot => SamplerState.Capture(CanonTexture(slot.Texture))).ToArray(), materialViewInputs, postViewInputs, color);
            drawPlans.AddFirst(activePlan);
            drawPlanBytes = activePlan.Bytes;
            CheckFrameValues();
            acceptedForward = PrepareForwardFrame();
            cubePrefilter = acceptedForward.Environment.Lighting?.ViewCaptureId == CubeId || acceptedForward.Environment.MaterialCube;
            for (int i = 0; i < forwardRecipeOrder.Count; i++)
                forwardRecipeOrder[i].InitialForwardValues = acceptedForward.Materials[i].Uniforms;
            if (usesOffscreenCameras)
                foreach (var draw in declaration)
                    if (draw.Scene is not null && !draw.LoadsTarget) _ = PerViewCamera(draw);
        }

        private DrawPlan MakeDrawPlan(ThreeDraw[] draws, int main, int[] ends, Dictionary<Scene, uint> layers,
            SamplerState[] samplers, RenderViewMaterialInput[] materials, RenderViewPostInput[] post, RenderColorSchedule? color)
            => new(draws, main, ends, layers, samplers, materials, post, color,
                512L + 1280L * draws.Length + 48L * layers.Count + 96L * samplers.Length + 112L * (materials.Length + post.Length) +
                (color is null ? 0L : 48L * (color.BypassedPasses.Length + color.OmittedComputes.Length) +
                    80L * color.TargetExtents.Length + 80L * color.HeldPasses.Length + 128L * color.Samples.Length) +
                (composerSelection?.Length ?? 0))
            { ComposerPasses = composerSelection, ComposerViewport = viewport };

        // An interrupted scene expands into several internal views only after recording.
        private ThreeDraw CookCall(int index) => returnSteps is null ? cookDraws[index] : returnSteps[index].Original;

        private int MatchCookDraw(WebGLRenderTarget? target, Scene? scene, Object3D? camera, ShaderMaterial? material,
            bool load, bool overlay, TargetLayout? layout)
        {
            // Greedy subsequence matching gives repeated draws their earliest unused slot.
            // setSize changes the extent, checked separately by the target-specific rules.
            int start = commands.Count == 0 ? 0 : commands[^1].CookIndex + 1;
            bool Same(ThreeDraw expected) =>
                CanonTarget(target) == CanonTarget(expected.Target) && scene == expected.Scene &&
                camera == expected.SceneCamera && material == expected.Material &&
                load == expected.LoadsTarget && overlay == expected.Overlay &&
                (layout == expected.Layout || layout is { } actual && expected.Layout is { } cooked &&
                    actual.Sampler == cooked.Sampler && actual.Depth == cooked.Depth && actual.DepthSampler == cooked.DepthSampler);

            int count = returnSteps?.Length ?? cookDraws.Length;
            for (int i = start; i < count; i++)
                if (Same(CookCall(i))) return i;

            string destination = target is null ? "screen" :
                (cookedTargets.TryGetValue(target, out var known) ? known.Id : "new target") + $" ({target.width}×{target.height})";
            string call = scene is null ? $"FullScreenQuad '{material!.name}'" :
                $"render({ObjectLabel(scene)} #{scene.id}, {ObjectLabel(camera!)} #{camera!.id})";
            string detail = $"Draw {commands.Count + 1}: {call} → {destination}";
            int used = 0;
            for (int i = 0; i < start; i++)
                if (Same(CookCall(i)))
                {
                    while (used < commands.Count && commands[used].CookIndex < i) used++;
                    if (used == commands.Count || commands[used].CookIndex != i)
                        throw new RenderContractException("THREE_PASS_ORDER",
                            $"{detail} belongs to {CookCall(i).Id}, before {commands[^1].Id}. Keep the Cook order.");
                }
            throw new RenderContractException("THREE_PASS_NOT_COOKED",
                $"{detail} has no remaining Cook declaration. cook 時のフレーム（時刻 0、初期の視点）で、その描画を一度呼んでおく。要らないフレームでは呼ばずに飛ばせばよい");
        }

        private bool initialViewPasses;

        private void KeepSkippedTargets()
        {
            if (commands.Count == cookDraws.Length) return;
            // Keep the attachment in the owned view set, including when it has no reader
            // this frame. No callback, draw or uniform update runs for the missing producer.
            int next = 0;
            for (int i = 0; i < cookDraws.Length; i++)
            {
                if (next < commands.Count && commands[next].CookIndex == i) { next++; continue; }
                var draw = cookDraws[i];
                if (draw.Target is not { } target || draw.LoadsTarget || i == cookMain) continue;
                var layout = TargetLayout.Capture(target);
                // WebGL2 discards the contents of a resized target. A held (undrawn) attachment
                // would show texels of the old extent, so a resized target must be drawn first.
                if ((target.texture.generateMipmaps || i < cookMain && draw.Material is not null) && !(initialViewPasses && i < cookMain))
                    foreach (var previous in previousCommands)
                        if (previous.CookIndex == i && previous.Layout is { } prior &&
                            (layout.Width, layout.Height) != (prior.Width, prior.Height))
                            throw new RenderContractException("THREE_TARGET_RESIZE_HISTORY",
                                $"{draw.Id}: cannot hold {prior.Width}x{prior.Height} at {layout.Width}x{layout.Height}. Draw the resized target first.");
                if (!initialViewPasses && next < previousCommands.Count &&
                    previousCommands[next] is { Hold: true } held && held.CookIndex == i && held.Layout == layout)
                {
                    commands.Insert(next++, held);
                    continue;
                }
                commands.Insert(next++, initialViewPasses && i < cookMain
                    ? draw with { Layout = layout }
                    : draw with { Layout = layout, Hold = true, Hidden = null, Members = null, Materials = null });
            }
        }

        private bool Matches(DrawPlan plan)
        {
            if (commands.Count != plan.Draws.Length) return false;
            if (composer is not null && (viewport != plan.ComposerViewport ||
                !composerSelection!.AsSpan().SequenceEqual(plan.ComposerPasses))) return false;
            for (int i = 0; i < commands.Count; i++)
            {
                var draw = commands[i];
                var expected = plan.Draws[i];
                if (draw.CookIndex != expected.CookIndex || draw.Hold != expected.Hold || draw.Layout != expected.Layout)
                    return false;
            }
            for (int i = 0; i < samplerSlots.Length; i++)
                if (SamplerState.Capture(CanonTexture(SlotValue(samplerSlots[i]))) != plan.Samplers[i]) return false;
            return true;
        }

        private bool TryAcceptDrawPlan(RenderSceneBuilder builder, double milliseconds)
        {
            frameRejected = false;
            // The previous commands are the last accepted camera, clear, target extent and visibility snapshot.
            (commands, previousCommands) = (previousCommands, commands);
            commands.Clear();
            var previousCube = acceptedCube;
            if (animation is null) commands.AddRange(previousCommands);
            try
            {
                Advance(milliseconds);
                KeepSkippedTargets();
                AcceptCube();
                SyncForwardSamplers();
                foreach (var (material, recipe) in billboardRecipes)
                    if (!material.Disposed) SyncBillboardMaterial(material, recipe);
                CheckDisplaySettings();
                if (ReadScreenBackground(commands) != ScreenBackground)
                    throw new RenderContractException("THREE_BACKGROUND_CHANGED", "Set Scene.background's Texture in Create() and Cook the scene.");
                CheckResourceLayouts();
                var acceptSwap = CheckPingPongs();
                if (Matches(activePlan))
                {
                    CheckFrameValues();
                    CheckSceneChanges();
                    acceptedForward = PrepareForwardFrame();
                    acceptSwap?.Invoke();
                    return true;
                }

                long began = Stopwatch.GetTimestamp();
                var hit = drawPlans.First;
                while (hit is not null && !Matches(hit.Value)) hit = hit.Next;
                var next = hit?.Value ?? PrepareDrawPlan();
                var promotions = PrepareViewColorPromotions(next);
                var prior = activePlan;
                var priorNodes = nodes;
                var priorOrders = renderOrders;
                bool priorRetention = retainInactiveViews;
                bool newRoots = !prior.Layers.Keys.SequenceEqual(next.Layers.Keys);
                if (newRoots) nodes = [];
                ApplyDrawPlan(next);
                ForwardFrame candidateForward;
                Action? discardStagedColor = null;
                try
                {
                    CheckFrameValues();
                    CheckSceneChanges(force: newRoots);
                    candidateForward = PrepareForwardFrame();
                    discardStagedColor = StageViewColorPromotions(next, promotions);
                    if (newRoots)
                    {
                        RefreshWorld(force: true);
                        CaptureRenderOrder();
                        ReplaceDrawTopology(builder);
                        topologyEdits++;
                    }
                }
                catch
                {
                    nextSwapInstances = null;
                    nextSwapBatches = null;
                    discardStagedColor?.Invoke();
                    ApplyDrawPlan(prior);
                    retainInactiveViews = priorRetention;
                    nodes = priorNodes;
                    transforms = null;
                    renderOrders = priorOrders;
                    throw;
                }

                if (hit is not null)
                {
                    drawPlans.Remove(hit);
                    drawPlans.AddFirst(hit);
                    threePlanCacheHits++;
                }
                else
                {
                    drawPlans.AddFirst(next);
                    drawPlanBytes += next.Bytes;
                    while (drawPlanBytes > budget.InputBytes && drawPlans.Last != drawPlans.First)
                    {
                        drawPlanBytes -= drawPlans.Last!.Value.Bytes;
                        drawPlans.RemoveLast();
                    }
                    threeReplans++;
                    threeLastReplanMilliseconds = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
                }
                RefreshLayers(membershipChanged: newRoots, switchedPlan: true);
                acceptedForward = candidateForward;
                AcceptViewColorPromotions(next, promotions);
                acceptSwap?.Invoke();
                return true;
            }
            catch (RenderContractException error)
            {
                (commands, previousCommands) = (previousCommands, commands);
                acceptedCube = previousCube;
                composerSelection = activePlan.ComposerPasses;
                lastDiagnostic = error.Message;
                frameRejectionReason = error.Message;
                rejectedFrames++;
                frameRejected = true;
                if (error.Code is "THREE_PASS_NOT_COOKED" or "THREE_PASS_ORDER") throw;
                return false;
            }
        }

        // Keep the edit callback and its captured outputs off the unchanged-plan path.
        private void ReplaceDrawTopology(RenderSceneBuilder builder)
        {
            Dictionary<BufferGeometry, GeometryRegistration>? geometry = null;
            Dictionary<Mesh, InstanceRegistration>? objects = null;
            Dictionary<Mesh, Batch>? groups = null;
            ApplyEdit(builder, candidate => ApplyTopology(candidate, commands[mainDraw].View,
                out geometry, out objects, out groups));
            (geometries, instances, batches) = (geometry!, objects!, groups!);
            CommitSwapInstances();
        }

        private Action? StageViewColorPromotions(DrawPlan plan, ViewColorPromotion[] promotions)
        {
            if (StageColorAttachments is null || (promotions.Length == 0 && pendingViewColors.Count == 0)) return null;
            var requests = new List<ViewColorAttachment>();
            foreach (var draw in plan.Draws.AsSpan(0, plan.Main))
            {
                if (draw.LoadsTarget || draw.Scene is null || draw.Target is not { } target || draw.Layout is not { } layout) continue;
                if (pendingViewColors.Contains(draw.Id) || promotions.Any(promotion => promotion.Target == target))
                    requests.Add(new(draw.Id, layout.Width, layout.Height, ViewFormat(target), layout.Depth is not null, (RenderMsaaSamples)target.samples));
            }
            return requests.Count == 0 ? null : StageColorAttachments(requests);
        }

        private ViewColorPromotion[] PrepareViewColorPromotions(DrawPlan plan)
        {
            if (promotedColorViews.Count == deferredColorViews.Count) return [];
            var promotions = new List<ViewColorPromotion>();
            foreach (var input in plan.Materials)
                if (input.Plane == RenderViewPlane.Color) Add(input.ViewId, input.Previous);
            foreach (var input in plan.Post)
                if (input.Plane == RenderViewPlane.Color) Add(input.ViewId, input.Previous);
            return promotions.ToArray();

            void Add(string id, PreviousRenderView? previous)
            {
                if (!deferredColorViews.TryGetValue(id, out var target) || promotedColorViews.Contains(target) ||
                    promotions.Any(promotion => promotion.Target == target)) return;
                // An inactive target has no entry in the current draw attachment budget.
                // Validate the requested format and extent before accepting the feedback route.
                if (previous is { Extent: var extent, Format: var format })
                {
                    long limit = budget.NativeBytes - budget.ReservedInFlightBytes - budget.ReservedUploadBytes;
                    CheckViewAttachmentBudget(id, extent.Width, extent.Height, format, (RenderMsaaSamples)target.samples, limit);
                }
                promotions.Add(new(id, target, previous));
            }
        }

        private void AcceptViewColorPromotions(DrawPlan plan, ViewColorPromotion[] promotions)
        {
            if (promotions.Length == 0 && pendingViewColors.Count == 0) return;
            foreach (var promotion in promotions)
            {
                promotedColorViews.Add(promotion.Target);
                if (promotion.Previous is null)
                    targetColorReasons[promotion.Id] = "created by a color sampler switch (same-frame producer)";
                else
                {
                    pendingViewColors.Add(promotion.Id);
                    targetColorReasons[promotion.Id] =
                        "requested by a feedback sampler switch (one-pixel default until a color draw completes)";
                }
            }
            foreach (var draw in plan.Draws.AsSpan(0, plan.Main))
                if (draw.Scene is not null && !draw.LoadsTarget && pendingViewColors.Remove(draw.Id))
                    targetColorReasons[draw.Id] = "created by a feedback sampler switch (first color draw)";
            UpdateTargetColorDiagnostic();
        }

        private bool SceneTreeChanged()
        {
            foreach (var scene in sceneLayers.Keys)
                if (!sceneRevisions.TryGetValue(scene, out int revision) || scene.TreeRevision != revision) return true;
            return false;
        }

        private void CheckSceneChanges(bool force = false)
        {
            // Check new geometry/material ownership before the retained scene owner can be edited.
            if (force || SceneTreeChanged() && !AdoptSameTree())
            {
                Collect();
                foreach (var (node, _) in nodes)
                    if (node is Mesh mesh) _ = ResolveRecipe(mesh);
            }
            if (transformSlots is null || transforms is not { DrawChanged: false, Displaced: false })
                foreach (var entry in instances.Values)
                    if (entry.Mesh is Points || !entry.Matches(entry.Mesh, entry.Mesh.geometry)) _ = ResolveRecipe(entry.Mesh);
            foreach (var entry in batches.Values)
            {
                if (!MatchesBatchMaterial(batchRecipes[entry.Mesh], entry.Mesh)) _ = ResolveRecipe(entry.Mesh);
                CheckBatch(entry.Mesh);
            }
            CheckTransparentBatchQueue();
        }

        private DrawPlan PrepareDrawPlan()
        {
            var draws = commands.ToArray();
            foreach (var draw in draws)
            {
                if (draw.Material is { } material && !cookedQuads.Contains(material) && !optionalColors.Any(pass => pass.Material == material))
                    throw new RenderContractException("THREE_MATERIAL_NOT_COOKED", "Create the ShaderMaterial and associate it with a FullScreenQuad inside ThreeScene.Create().");
                if (draw.Target is not { } target) continue;
                if (!cookedTargets.TryGetValue(target, out var cooked))
                    throw new RenderContractException("THREE_TARGET_NOT_COOKED", "Create WebGLRenderTarget inside ThreeScene.Create().");
                if (draw.Layout is not { } layout || layout.Sampler != cooked.Layout.Sampler ||
                    layout.Depth != cooked.Layout.Depth || layout.DepthSampler != cooked.Layout.DepthSampler)
                    throw new RenderContractException("THREE_TARGET_LAYOUT_CHANGED", "The target's sampler and depth attachment must match Cook. setSize may change its extent.");
            }

            var (main, ends, additionalCameras) = DescribeDraws(draws);
            var colorSchedule = composer is null ? PrepareColorSchedule(draws, main) : ComposerSchedule();
            if (draws.Any(draw => draw.Hold && draw.Material is not null))
            {
                var held = new List<HeldColorPass>();
                for (int i = 0; i < draws.Length; i++)
                {
                    var draw = draws[i];
                    if (!draw.Hold || draw.Material is null) continue;
                    // Rewrites (a → b → a) use distinct physical slots. The first skipped
                    // write sees last frame's final slot, later ones see the preceding slot.
                    int prior = i > main ? Array.FindLastIndex(draws, i - 1, i - main, d => d.Target == draw.Target) : -1;
                    int last = i > main && prior < 0 ? Array.FindLastIndex(draws, d => d.Target == draw.Target) : -1;
                    string? source = prior == main ? "extracted" : prior >= 0 ? draws[prior].Id : last > i ? draws[last].Id : null;
                    held.Add(new(draw.Id, draw.ClearColor ?? default, source, last > i));
                    if (draw.Target is { textures.Count: > 1 } mrt && (mrt.type == HalfFloatType || mrt.texture.generateMipmaps))
                        for (int plane = 0; plane < mrt.textures.Count; plane++)
                            held.Add(new(draw.Id + "Half" + plane, draw.ClearColor ?? default));
                }
                colorSchedule = (colorSchedule ?? new RenderColorSchedule([], [])) with { HeldPasses = held.ToArray() };
            }
            if (additionalCameras && !usesOffscreenCameras)
                throw new RenderContractException("THREE_VIEW_NOT_COOKED", "Create the offscreen WebGLRenderTarget inside ThreeScene.Create().");
            var viewTargets = new HashSet<string>(StringComparer.Ordinal);
            long bytes = 0;
            long limit = budget.NativeBytes - budget.ReservedInFlightBytes - budget.ReservedUploadBytes;
            for (int i = 0; i < main; i++)
            {
                var draw = draws[i];
                if (draw.Scene is null || draw.LoadsTarget) continue;
                var target = draw.Target!;
                var layout = draw.Layout!.Value;
                bytes += CheckViewAttachmentBudget(draw.Label, layout.Width, layout.Height, ViewFormat(target), (RenderMsaaSamples)target.samples, limit - bytes);
                if (sources.TryGetValue(target.texture, out var source) && source.Kind != SourceKind.View &&
                    !(source.Kind == SourceKind.NumericTarget && target.texture.NeedsResolvedImage && source.Id == draw.Id))
                    throw new RenderContractException("THREE_TARGET_LAYOUT_CHANGED", "A cooked color or numerical target cannot become a scene view.");
                viewTargets.Add(draw.Id);
                _ = PerViewCamera(draw);
            }
            if (usesOffscreenCameras) _ = PerViewCamera(draws[main]);

            var samplers = new SamplerState[samplerSlots.Length];
            for (int i = 0; i < samplers.Length; i++)
            {
                var (_, name, original, _) = samplerSlots[i];
                var texture = SlotValue(samplerSlots[i]);
                samplers[i] = SamplerState.Capture(CanonTexture(texture));
                var source = sources[original];
                if (source.Kind == SourceKind.View)
                    _ = RequireCompatibleView(original, texture, name);
                else if (CanonTexture(texture) != CanonTexture(original) && (source.Kind is not (SourceKind.Main or SourceKind.ColorPass) ||
                    source.Plane != RenderViewPlane.Color || texture is not RenderTargetTexture || texture.Layout != original.Layout))
                    throw IncompatibleSampler(name);
            }
            var materialInputs = new List<RenderViewMaterialInput>();
            foreach (var recipe in recipeOrder)
                foreach (var (name, original) in recipe.Material.Samplers)
                    if (sources[original].Kind == SourceKind.View)
                    {
                        var texture = VersionedInput(recipe.Material, name, recipe.Material.SamplerValue(name));
                        var source = RequireCompatibleView(original, texture, name);
                        bool fallback = !viewTargets.Contains(source.Id);
                        materialInputs.Add(new(recipe.Id, name, source.Id, source.Plane)
                        { ColorIndex = (texture as RenderTargetTexture)?.Location ?? 0, Filter = original.SamplingFilter, UseFallback = fallback, Previous = fallback ? PreviousView(texture) : null });
                    }
            var postInputs = new List<RenderViewPostInput>();
            AddMipViewReaders(draws, main, postInputs);
            foreach (var draw in draws)
                if (draw.Material is { } material)
                    foreach (var name in material.SamplerNames)
                        if (CookSampler(CookCall(draw.CookIndex), material, name) is var original && sources[original].Kind == SourceKind.View)
                        {
                            var texture = VersionedQuad(draw, name) ?? DrawSampler(draw, material, name);
                            var source = RequireCompatibleView(original, texture, name);
                            bool fallback = !viewTargets.Contains(source.Id);
                            postInputs.Add(new(draw.Target is null ? "post" : draw.Id, name, source.Id, source.Plane)
                            { ColorIndex = (texture as RenderTargetTexture)?.Location ?? 0, Filter = original.SamplingFilter, UseFallback = fallback, Previous = fallback ? PreviousView(texture) : null });
                        }

            colorSchedule = WithTargetExtents(draws, main, colorSchedule);
            var plan = MakeDrawPlan(draws, main, ends, SceneLayers(draws), samplers, materialInputs.ToArray(), postInputs.ToArray(), colorSchedule);
            budget.ValidateInput(plan.Bytes);
            return plan;
        }

        // Called only on a draw-plan cache miss. The main raster and its resolves
        // follow the window. A resized numerical MRT also replaces every level-zero output.
        private RenderColorSchedule? WithTargetExtents(ThreeDraw[] draws, int main, RenderColorSchedule? color)
        {
            List<RenderTargetExtent>? sizes = null;
            for (int i = 0; i < draws.Length; ++i)
            {
                var draw = draws[i];
                bool numerical = i < main && draw.Material is not null;
                if (i == main || draw.LoadsTarget || draw.Target is not { DepthOnly: false } target ||
                    !(target.texture.generateMipmaps || numerical || i < main && draw.Scene is not null && target.texture.NeedsResolvedImage))
                    continue;
                var layout = draw.Layout!.Value;
                var original = cookedTargets[target].Layout;
                var expected = i > main ? postTargets[target].Resolve(viewport) : (original.Width, original.Height);
                if ((layout.Width, layout.Height) == expected) continue;
                // setSize on a numerical fullscreen target replaces its storage, like WebGL2 recreating the texture.
                // The pass writes every texel before readers sample it. A previous-frame copy (ping-pong
                // History) or an alternating chain would still need the old extent, so those keep their size.
                if (numerical && !target.texture.generateMipmaps && KeepsPreviousFrame(draw, target))
                    throw new RenderContractException("THREE_TARGET_RESIZE_HISTORY",
                        $"{draw.Label}: resizing a numerical target whose earlier contents are read again (ping-pong pair or alternating chain) " +
                        $"is not supported; it keeps its Cook size {original.Width}x{original.Height}. WebGL2 would restart the resized pair from zero. " +
                        "Give the pair a size that does not follow the window.");
                // A numerical MRT stores level zero through a "Full" copy only when it converts (HalfFloat or mips; see ThreePostModule).
                bool converted = target.textures.Count > 1 && (!numerical || target.type == HalfFloatType || target.texture.generateMipmaps);
                for (int plane = 0; plane < target.textures.Count; ++plane)
                {
                    (sizes ??= []).Add(new("user-buffer-" + AttachmentId(draw.Id, plane), layout.Width, layout.Height));
                    if (converted)
                        sizes.Add(new("user-buffer-" + draw.Id + "Full" + plane, layout.Width, layout.Height));
                }
            }
            return sizes is null ? color : (color ?? new RenderColorSchedule([], [])) with { TargetExtents = sizes.ToArray() };
        }

        private bool KeepsPreviousFrame(ThreeDraw draw, WebGLRenderTarget target)
        {
            if (pingPongCanon.ContainsKey(target) || pingPongs.Any(pair => pair.Written == target || pair.Partner == target) ||
                iterations.Any(iteration => iteration.Includes(target)))
                return true;
            var writers = PreviousFrameWriters;
            for (int plane = 0; plane < target.textures.Count; ++plane)
                if (writers.Contains(AttachmentId(draw.Id, plane))) return true;
            return false;
        }

        private static long CheckViewAttachmentBudget(string label, int width, int height, RenderViewColorFormat format, RenderMsaaSamples msaa, long remaining)
        {
            int pixelBytes = RenderViews.AttachmentPixelBytes(format, msaa);
            long pixels = (long)width * height;
            if (pixels > remaining / pixelBytes)
                throw new RenderContractException("RENDER_VIEW_ATTACHMENT_BUDGET",
                    $"{label} exceeds the remaining device budget ({remaining} bytes).");
            if (width > 16384 || height > 16384)
                throw new RenderContractException("RENDER_VIEW_DIMENSION", $"{label} exceeds the Three view extent limit.");
            return pixels * pixelBytes;
        }

        private ThreeTextureSource RequireCompatibleView(Texture original, Texture texture, string name)
        {
            var expected = sources[original];
            var target = TextureTarget(texture);
            var plane = texture is DepthTexture ? RenderViewPlane.Depth : RenderViewPlane.Color;
            if (expected.Kind != SourceKind.View || plane != expected.Plane || texture.Layout != original.Layout ||
                target is null || !cookedTargets.TryGetValue(target, out var cooked) ||
                (target.DepthOnly && plane == RenderViewPlane.Color) ||
                target.texture.Layout != cooked.Layout.Sampler || target.depthTexture != cooked.Layout.Depth ||
                (plane == RenderViewPlane.Depth && (texture != cooked.Layout.Depth || texture.Layout != cooked.Layout.DepthSampler ||
                    texture is DepthTexture depth && original is DepthTexture prior &&
                    (depth.compareFunction != prior.compareFunction || depth.type != prior.type))) ||
                (sources.TryGetValue(texture, out var known) && known.Kind != SourceKind.View))
                throw IncompatibleSampler(name);
            return new(cooked.Id, SourceKind.View, texture, plane);
        }

        private static RenderContractException IncompatibleSampler(string name) => new("THREE_SAMPLER_CHANGED",
            $"ShaderMaterial.uniforms['{name}'] requires a cooked texture with a compatible sampler and producer.");

        private RenderColorSchedule? PrepareColorSchedule(ThreeDraw[] draws, int main)
        {
            if (draws[main].Target != cookDraws[cookMain].Target)
                throw new RenderContractException("THREE_MAIN_TARGET_CHANGED", "Keep the cooked main color attachment and resize it with the window.");
            if (draws[^1].Material != cookDraws[^1].Material)
                throw new RenderContractException("THREE_COLOR_PLAN_CHANGED", "Keep the cooked final screen shader. Toggle intermediate fullscreen passes before it.");
            int expected = 0;
            for (int i = 0; i < main; i++)
            {
                var draw = draws[i];
                if (draw.Material is null) continue;
                while (expected < cookMain && cookDraws[expected].Material is null) expected++;
                if (expected == cookMain || draw.Material != cookDraws[expected].Material || CanonTarget(draw.Target) != CanonTarget(cookDraws[expected].Target))
                    throw new RenderContractException("THREE_COLOR_PLAN_CHANGED", "Numerical fullscreen passes keep their cooked shader, target and order.");
                // setSize may change the extent (WithTargetExtents); the sampler and depth layout were checked in PrepareDrawPlan.
                expected++;
            }
            while (expected < cookMain && cookDraws[expected].Material is null) expected++;
            if (expected < cookMain) throw new RenderContractException("THREE_COLOR_PLAN_CHANGED", "A cooked numerical fullscreen pass is missing.");

            if (postTargets.Count != 0 || draws[main].Target?.texture.generateMipmaps == true)
            {
                // Storage-buffer layout is part of the cooked sampler ABI.
                // Resizing its declared extent does not change the shader or its producer.
                if (draws.Length - main != cookDraws.Length - cookMain)
                    throw new RenderContractException("THREE_COLOR_TARGET_CHAIN", "Keep the cooked fullscreen pass chain when using reduced, HalfFloat or mipmapped targets.");
                for (int i = main + 1; i < draws.Length; i++)
                {
                    var draw = draws[i];
                    var cooked = cookDraws[cookMain + i - main];
                    if (draw.Material != cooked.Material || draw.Target != cooked.Target)
                        throw new RenderContractException("THREE_COLOR_TARGET_CHAIN", "Keep the cooked shaders, targets and non-view sampler bindings in the fullscreen pass chain.");
                    if (draw.Material is not { } shader) continue;
                    // Compare each call's samplers with the binding Cook made for that call (WebGL reads them at the draw).
                    foreach (var name in shader.SamplerNames)
                        if (CookSampler(cooked, shader, name) is var bound && sources[bound].Kind != SourceKind.View && DrawSampler(draw, shader, name) != bound)
                            throw new RenderContractException("THREE_COLOR_TARGET_CHAIN",
                                $"Draw {i + 1} ({cooked.Id}) uniform '{name}': keep the cooked shaders, targets and non-view sampler bindings in the fullscreen pass chain.");
                }
                return optionalColors.Length == 0 ? null : new(optionalColors.Select(variant => variant.Id).ToArray(), []);
            }

            var produced = new Dictionary<WebGLRenderTarget, string?>();
            if (draws[main].Target is { } mainTarget) produced.Add(mainTarget, null);
            var routes = new List<RenderColorSampleRoute>();
            var active = new HashSet<string>(StringComparer.Ordinal);
            for (int i = main + 1; i < draws.Length; i++)
            {
                var draw = draws[i];
                if (draw.Material is not { } material) continue;
                string pass = "post";
                if (draw.Target is { } target)
                {
                    pass = draw.Id;
                    active.Add(pass);
                }
                int cookedReader = pass == "post" ? cookDraws.Length - 1 : Array.FindIndex(cookDraws, item => item.Id == pass);
                foreach (var name in material.SamplerNames)
                {
                    var original = cookedReader < 0 ? material.Samplers[name] : CookSampler(cookDraws[cookedReader], material, name);
                    var source = sources[original];
                    if (source.Kind is not (SourceKind.Main or SourceKind.ColorPass) || source.Plane != RenderViewPlane.Color) continue;
                    if (DrawSampler(draw, material, name) is not RenderTargetTexture texture ||
                        !produced.TryGetValue(texture.Target, out string? producer))
                        throw new RenderContractException("THREE_SAMPLER_ORDER", $"Draw the color target for sampler '{name}' before reading it.");
                    if (texture.Layout != original.Layout) throw IncompatibleSampler(name);
                    // Compare with the producer the cooked pass samples, which is the latest earlier write of its target.
                    var cookedSource = cookedReader < 0 ? source : LatestWrite(cookDraws, cookedReader, original, source);
                    if (producer != (cookedSource.Kind == SourceKind.Main ? null : cookedSource.Id)) routes.Add(new(pass, name, producer));
                }
                if (draw.Target is { } producedTarget) produced[producedTarget] = pass;
            }

            string[] bypass = intermediatePasses.Where(pass => !active.Contains(pass)).ToArray();
            return bypass.Length == 0 && routes.Count == 0 ? null : new(bypass, routes.ToArray());
        }

        private void ApplyDrawPlan(DrawPlan plan)
        {
            activePlan = plan;
            retainInactiveViews |= plan.Materials.Any(input => input.Previous is not null) || plan.Post.Any(input => input.Previous is not null);
            declaration = plan.Draws;
            mainDraw = plan.Main;
            groupEnds = plan.Ends;
            sceneLayers = plan.Layers;
            materialViewInputs = plan.Materials;
            postViewInputs = plan.Post;
        }
    }
}
