using System.Diagnostics;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

// Synchronous (GPU1) shared presentation split into submit and completion. BeginDrawSharedGpuFrame records and
// submits one frame exactly as the synchronous path does, but returns before its owner Fence. The work that needs
// the completed frame (History, compute reuse, motion, geometry receipts, mesh copy commit) stays pending until
// EndDrawSharedGpuFrame or the next owner call: Own() first waits for the Fence and runs it. A caller therefore
// observes the same committed renderer state as after the synchronous call; only its own CPU work in between
// (for example the next Simulation step and scene declaration) overlaps the GPU. Frames that the synchronous
// path cannot defer (Deferred, legacy, frames-in-flight, metadata) are drawn synchronously.
public sealed unsafe partial class ForwardRenderer
{
    private sealed class PendingSharedFrame
    {
        internal SharedGpuPublication Publication;
        internal SharedGpuFrame? SynchronousFrame;
        internal Action? Completion;
        internal RenderMotionFrame? Motion;
        internal bool Completed;
        internal long SubmitSerial;
    }
    private PendingSharedFrame? _pendingSharedFrame;
    // At most one split frame is pending. EndDrawSharedGpuFrame returns its record here for the next frame.
    private PendingSharedFrame? _spareSharedFrame;
    private PendingSharedFrame NewPendingSharedFrame(SharedGpuPublication publication = default)
    {
        var frame = _spareSharedFrame ?? new();
        _spareSharedFrame = null;
        frame.Publication = publication;
        frame.SynchronousFrame = null;
        frame.Completion = null;
        frame.Motion = null;
        frame.Completed = false;
        frame.SubmitSerial = 0;
        return frame;
    }
    private bool _splitSharedRequested, _splitSharedRecording;
    private long _splitSharedSubmissions, _splitSharedFallbacks;

    private bool SplitSharedEligible
        => _splitSharedRequested && _pipelineSettings is not null && !_legacySharedCopy && !IsDeferred
            && !DevelopmentNonfiniteMarkers && !_legacyFrameMetadata && !_legacyCpuPreparation && _recordingGpuFrame is null && !HasPendingGpuFrames;

    internal sealed record PreparedSharedMotion(RenderMotionFrame Current, RenderMotionFrame? Previous, RenderMotionTable Table);

    // Used synchronously while recording. Never overwrite the accepted selection
    // if validation, upload or submission rejects its successor.
    private readonly PreparedSharedViewFrame _viewWorkA = new(), _viewWorkB = new();
    internal sealed class PreparedSharedViewFrame
    {
        internal RenderSceneFrame.RenderInput Snapshot = null!;
        internal Dictionary<string, MaterialProgramBinding>? ViewBindings;
        internal RenderViewInputs? ColorView;
        internal Dictionary<string, PreparedColorUniforms> Uniforms = null!;
        internal float[] Displacement = [];
        internal PreparedOffscreenView[] Views = [];
        internal double PreparationMilliseconds;
        internal int CommandIndex;
        internal bool UploadUniform;
        internal long PreparationEndQpc;
        internal PreparedSharedMotion? Motion;
        internal string[] MaterialHashes = [];
        internal PreparedMaterialValues?[]? MaterialValues;
        internal ForwardRasterRequest[]? RasterRequests;
        internal PipelineSceneConfiguration? PriorConfiguration;
        internal GpuProfileFramePreparation? Profile;
        internal SharedPreparationDependencies? Dependencies;
        internal SharedMaterialPreparation? Materials;
        internal bool ReuseMainSelection;
        internal List<(int Index, ForwardInstance Row)>? MovedMainRows;
        internal ForwardCamera? TaaSelectionCamera;
    }

    private Func<ForwardMesh, ForwardClipBounds?>? _incomingBounds;
    private Dictionary<ForwardMesh, ForwardClipBounds>? _changedBounds;

    private ForwardClipBounds? IncomingMeshBounds(ForwardMesh mesh)
    {
        if (_meshes.TryGetValue(mesh.Id, out var target) && ReferenceEquals(target.OwnedSource, mesh))
            return target.ClipBounds;
        _changedBounds ??= new(ReferenceEqualityComparer.Instance);
        if (!_changedBounds.TryGetValue(mesh, out var bounds))
        {
            bounds = ForwardClipBounds.Capture(mesh.Vertices);
            _changedBounds.Add(mesh, bounds);
        }
        return bounds;
    }
    // Like _nextSharedCull, these rows are consumed synchronously at recording.
    // Keep the accepted receipt intact even when the next preparation fails.
    private readonly List<(int Index, ForwardInstance Row)> _movesA = [], _movesB = [];
    private PreparedRenderWorld? _nextSharedCull;
    private const int SharedViewCullCapacity = 4096;

    // Reason recorded for the profile and stats when the next frame's preparation could not move before the fence.
    private string? _sharedPreparationSkip;
    private string? _lastSharedPreparationSkip;
    private long _sharedEarlyRecordings;
    private long _sharedEarlyOutputPacks;
    private readonly GpuFrameSlot?[] _sharedPreparationCommands = new GpuFrameSlot?[2];
    private int _lastSharedCommand = -1;

    private string? SharedPreparationSkip(RenderSceneFrame? scene)
    {
        if (_pendingSharedFrame is not { Completed: false } && !(_preparingLocalFrame && HasPendingGpuFrames)) return "no-pending-frame";
        if (_legacyOwnedMeshCopies) return "legacy-owned-mesh-copies";
        if (_gpuFrames.Count != 0 && !_preparingLocalFrame) return "gpu-frames-in-flight";
        if (_pipelinePaths?.ColorPipeline is null) return "no-color-pipeline";
        if (!_preparingLocalFrame && UsesForwardTaa && !PreservesTaaAppearance) return "forward-taa";
        var views = scene?.PrivateViews;
        if (views?.OutputViews.Count > 0) return "output-views";
        if (views?.Views.Count > RenderViews.DefaultViewCount) return "view-count";
        // A declared cube that already holds its completed capture (Update false, CaptureIfMissing satisfied) is only
        // sampled this frame; the capture pass and its resources run after the fence as before. A frame that captures
        // the cube keeps the original order.
        if (views?.CubeCapture is { } cube && WillCaptureCube(cube)) return "cube-capture";
        return null;
    }

    private static bool HasNamedSamples(RenderViews views)
    {
        for (int i = 0; i < views.MaterialInputs.Count; i++)
            if (views.MaterialInputs[i].SampleName is null) return false;
        return true;
    }

    private static bool SameViewReaders(RenderViews views, ForwardMaterial[] previous, ForwardMaterial[] current)
    {
        if (ReferenceEquals(previous, current)) return true;
        for (int i = 0; i < views.MaterialInputs.Count; i++)
        {
            string id = views.MaterialInputs[i].MaterialId;
            // SameViewMaterials has already established the ID at every index.
            for (int j = 0; j < current.Length; j++)
                if (current[j].Id == id && !ReferenceEquals(previous[j], current[j])) return false;
        }
        return true;
    }

    internal PreparedSharedViewFrame? PrepareNextSharedViewFrame(RenderSceneFrame scene, string sceneId)
    {
        CheckOwner();
        _nextSharedCull?.ClearSelection();
        _sharedPreparationSkip = SharedPreparationSkip(scene);
        if (_sharedPreparationSkip is not null) return null;
        var plan = _pipelinePaths!.ColorPipeline!;
        var views = scene.PrivateViews;

        var profile = _gpuProfileFramePreparation ? new FramePreparationProfile() : null;
        long started = _gpuProfileEnabled ? Stopwatch.GetTimestamp() : 0;
        ValidateCompositionFrame(plan, scene, sceneId);
        profile?.Mark("composition");
        var snapshot = scene.BorrowForRendering();
        var input = snapshot.Input;
        long? inputBytes = null;
        if (input.Scene.Instances.Length > SharedViewCullCapacity)
        {
            // A retained snapshot can move the extra CPU selection ahead of the fence
            // when the author explicitly budgets both the declaration and this scratch.
            // The GPU buffer, commands and single submitted frame keep their existing owners.
            if (!input.Scene.HasRetainedInstances || input.Scene.DeviceBudget is not { } budget)
            { _sharedPreparationSkip = "instance-capacity"; return null; }

            int viewCount = views?.Views.Count ?? 0;
            long scratchBytes = (long)input.Scene.Instances.Length * IntPtr.Size * (2 + 2 * viewCount);
            inputBytes = input.Scene.RetainedVersion is not null && !_fullFrameValidation
                ? RenderSceneBudget.OwnedInputBytes(input.Scene) : RenderSceneBudget.InputBytes(input.Scene);
            if (inputBytes > budget.InputBytes - scratchBytes)
            { _sharedPreparationSkip = "retained-instance-scratch-budget"; return null; }
        }
        if (input.Scene.Instances.Length == 0 && views is null && !_usesMotion)
        {
            _sharedPreparationSkip = "empty-scene";
            return null;
        }

        snapshot.Require(input);
        profile?.Mark("borrow-and-require");
        if (_gpuSkins.Count != 0 || Array.Exists(input.Scene.Meshes, mesh => mesh.UsesGpuDeformation))
        {
            _sharedPreparationSkip = "gpu-deformation";
            return null;
        }
        var dependencies = _fullFrameValidation ? null : PipelineConfigurationDependencies(input);
        var prior = dependencies is not null && !HasGeneratedGeometry &&
            _acceptedSharedPreparation is { } accepted && dependencies.Matches(accepted.Dependencies) ? accepted : null;
        var previous = prior?.Snapshot.Input.Scene;
        var configuration = ReusablePipelineConfiguration(input, snapshot.BorrowsSnapshot);
        var retainedDelta = previous is null ? null : ConsecutiveRetainedDelta(previous, input.Scene);
        bool sameRows = previous is not null && (ReferenceEquals(previous.Instances, input.Scene.Instances) ||
            retainedDelta is null && SameOwnedRows(previous, input.Scene));
        bool sameMembership = sameRows || previous?.RetainedVersion is { } oldVersion &&
            input.Scene.RetainedVersion is { } newVersion && ReferenceEquals(oldVersion.Layout, newVersion.Layout);
        bool sameViewLayout = sameMembership && SameViewLayout(previous!.Views, views) && SameViewMaterials(previous, input.Scene, raster: false);
        bool reuseViewValidation = sameViewLayout && views is { CubeCapture: null } &&
            HasNamedSamples(views);
        if (configuration is null && !reuseViewValidation) ValidateRenderViews(input.Scene);
        profile?.Mark("view-validation");
        bool reuseViewBindings = configuration is null && reuseViewValidation &&
            SameViewReaders(views!, previous!.Materials, input.Scene.Materials);
        var bindings = configuration is not null ? PreparePipelineViewContract(input.Scene, configuration) :
            reuseViewBindings ? prior!.ViewBindings : RenderViewProgramBindings(input.Scene);
        profile?.Mark("view-bindings");
        _renderViewProgramBindings = bindings;
        var materialPreparation = dependencies is null ? null : BeginSharedMaterials(prior?.Materials, bindings);
        _preparingSharedMaterials = materialPreparation;
        try
        {
            var (view, uniforms) = ValidatePipelineFrameValues(input, _fullFrameValidation ? null : inputBytes,
                snapshot.BorrowsSnapshot, configuration);
            profile?.Mark("frame-values");
            var displacement = ForwardDisplacementBounds(input.Scene, resolveIncoming: true);
            profile?.Mark("displacement");

            // The retiring draw still owns its inspection data and Vulkan state. This scratch
            // contains only author-frame data and is consumed after that draw is presented.
            var work = ReferenceEquals(_acceptedSharedPreparation, _viewWorkA) ? _viewWorkB : _viewWorkA;
            var incomingBounds = _incomingBounds ??= IncomingMeshBounds;

            bool sameDisplacement = prior is not null && displacement.AsSpan().SequenceEqual(prior.Displacement);
            bool sameBounds = sameRows && sameDisplacement;
            var taaSelection = StableTaaSelectionCamera(input.Scene.Camera);
            bool prepareMain = !UsesForwardTaa || taaSelection is not null;
            var cullInput = taaSelection is null ? input.Scene : input.Scene with { Camera = taaSelection };
            var previousCull = prior?.TaaSelectionCamera is { } oldCamera ? previous! with { Camera = oldCamera } : previous;
            bool sameMainLayers = previous is not null && SameViewLayers(previous.Views, views);
            bool reuseMainSelection = prepareMain && sameBounds && sameMainLayers &&
                PreparedRenderWorld.ReusesSelection(previousCull!, cullInput, displacement, true, incomingBounds);
            var movedMainRows = prepareMain && !sameRows && sameDisplacement && sameMainLayers
                ? _prepared.PrepareMovedRows(previousCull!, cullInput,
                    ReferenceEquals(_acceptedSharedPreparation?.MovedMainRows, _movesA) ? _movesB : _movesA, displacement, incomingBounds) : null;
            reuseMainSelection |= movedMainRows is not null;
            if (prepareMain && !reuseMainSelection)
                (_nextSharedCull ??= new(SharedViewCullCapacity)).Extract(cullInput, displacement, true, incomingBounds);
            profile?.Mark("main-selection");
            PreparedOffscreenView[] offscreen = [];
            if (views is { Views.Count: > 0 })
            {
                offscreen = work.Views.Length == views.Views.Count ? work.Views : new PreparedOffscreenView[views.Views.Count];
                for (int i = 0; i < offscreen.Length; i++)
                {
                    PreparedOffscreenView? old = sameDisplacement && sameViewLayout ? prior!.Views[i] : null;
                    offscreen[i] = scene.IsPresentation && views.Views[i] is { Reflection: null, Hold: false } &&
                        views.Views[i].Camera.LightViewProjection == input.Scene.Camera.LightViewProjection &&
                        views.Views[i].Camera.ViewMaterialValues == views.Views[i].MaterialValues &&
                        views.Views[i].Camera.ViewShadowPcfRadius == views.Views[i].ShadowPcfRadius &&
                        views.Views[i].Camera.DirectionToLight == input.Scene.Camera.DirectionToLight &&
                        views.Views[i].Camera.LightColor == input.Scene.Camera.LightColor &&
                        views.Views[i].Camera.LightIntensity == input.Scene.Camera.LightIntensity &&
                        views.Views[i].Camera.Ambient == input.Scene.Camera.Ambient
                        ? PrepareThreeView(input, views, i, displacement, incomingBounds, old, sameRows)
                        : PrepareOffscreenView(input, views, views.Views[i], displacement, incomingBounds, old, prior?.Snapshot.Input, sameRows);
                }
            }
            profile?.Mark("offscreen-selection");
            bool reuseMaterials = TryGetEnsuredPipelineMaterials(input.Scene, configuration, out _);
            var hashes = reuseMaterials ? _ensuredPipelineMaterials!.Hashes : new string[input.Scene.Materials.Length];
            if (!reuseMaterials)
                for (int i = 0; i < hashes.Length; i++) hashes[i] = MaterialNativeHash(input.Scene.Materials[i]);
            profile?.Mark("material-hashes");
            PreparedMaterialValues?[]? materialValues = null;
            if (!reuseMaterials)
            {
                materialValues = new PreparedMaterialValues?[hashes.Length];
                for (int index = 0; index < hashes.Length; index++)
                {
                    var material = input.Scene.Materials[index];
                    if (_materials.TryGetValue(material.Id, out var target) && target.Hash == hashes[index])
                        materialValues[index] = PrepareMaterialValues(target, material);
                }
            }
            profile?.Mark("material-values");
            bool reuseRaster = sameRows && sameViewLayout && SameViewMaterials(previous!, input.Scene, raster: true) &&
                SameTangentInputs(previous!, input.Scene) &&
                (previous!.Lighting is { Count: > 0 }) == (input.Scene.Lighting is { Count: > 0 });
            var raster = CanReusePipelineConfiguration(input.Scene) ? null :
                reuseRaster ? prior!.RasterRequests : PrepareSharedRasterRequests(input.Scene);
            profile?.Mark("raster-requests");
            PreparedSharedMotion? motion = null;
            if (_usesMotion && !UsesForwardTaa && !HasGeneratedGeometry && _gpuSkins.Count == 0 &&
                input.Scene.Meshes.All(mesh => _meshes.TryGetValue(mesh.Id, out var target) && ReferenceEquals(target.OwnedSource, mesh)))
            {
                var previousMotion = _pendingSharedFrame?.Motion ?? TemporalMotionPrevious;
                var current = PrepareMotionFrame(input)!;
                var table = RenderMotionTable.Create(current, previousMotion, (int)_renderWidth, (int)_renderHeight,
                    allowPrevious: true, includePreviousViewRay: _usesPreviousViewRay);
                motion = new(current, previousMotion, table);
            }
            profile?.Mark("motion");
            int commandIndex = -1;
            bool upload = false;
            if (_preparingLocalFrame)
            {
                // The slot records the full graph and its ordered uploads.
            }
            else if (UsesForwardTaa)
                _sharedPreparationSkip = "forward-taa-recording";
            else if (input.Overlay is { Quads.Count: > 0 })
                _sharedPreparationSkip = "image-overlay-recording";
            else if (ActiveDeviceBudget is not null || input.Scene.DeviceBudget is not null)
                _sharedPreparationSkip = "explicit-device-budget-recording";
            else
            {
                commandIndex = RecordSharedPreparationCommands(input, out upload);
                if (commandIndex >= 0 && _threeDirectMode is null) RecordSharedOutputPack(_sharedPreparationCommands[commandIndex]!, input);
            }
            profile?.Mark("early-commands");
            long ended = started == 0 ? 0 : Stopwatch.GetTimestamp();
            double milliseconds = started == 0 ? 0 : GpuProfileOutput.Milliseconds(started, ended);
            work.Snapshot = snapshot;
            work.ViewBindings = bindings;
            work.ColorView = view;
            work.Uniforms = uniforms;
            work.Displacement = displacement;
            work.Views = offscreen;
            work.PreparationMilliseconds = milliseconds;
            work.CommandIndex = commandIndex;
            work.UploadUniform = upload;
            work.Motion = motion;
            work.MaterialHashes = hashes;
            work.MaterialValues = materialValues;
            work.RasterRequests = raster;
            work.PriorConfiguration = configuration;
            work.PreparationEndQpc = _gpuProfileTimeline ? ended : 0;
            work.Dependencies = dependencies;
            work.Materials = materialPreparation;
            work.ReuseMainSelection = reuseMainSelection;
            work.MovedMainRows = movedMainRows;
            work.TaaSelectionCamera = taaSelection;
            work.Profile = profile is null ? null : profile.Complete(input.Scene, _profilePreviousPreparationScene) with
            {
                ReusedMainSelection = reuseMainSelection,
                ReusedOffscreenSelections = offscreen.Count(selection => selection.Reused),
                ReusedRasterRequests = reuseRaster,
                ReusedViewValidation = reuseViewValidation,
                ReusedViewBindings = reuseViewBindings,
                ReusedMaterialResolutions = materialPreparation?.ResolvedReuses ?? 0,
                ReusedMaterialHashes = materialPreparation?.HashReuses ?? 0
            };
            return work;
        }
        catch
        {
            _nextSharedCull?.ClearSelection();
            throw;
        }
        finally { _changedBounds?.Clear(); materialPreparation?.ReleasePrevious(); _preparingSharedMaterials = null; _renderViewProgramBindings = null; }
    }

    internal void BeginDrawSharedGpuFrame(RenderSceneFrame scene, string sceneId, long sequence,
        PreparedSharedViewFrame? prepared, string? skip)
    {
        Own();
        if (_pendingSharedFrame is not null)
            throw new RenderContractException("GPU_SHARED_SPLIT_PENDING", "End the submitted frame before drawing the next one.");
        if (skip?.StartsWith("frames-in-flight-", StringComparison.Ordinal) == true) _sharedPreparationSkip = skip;
        else _sharedPreparationSkip ??= skip ?? (prepared is null ? "no-pending-frame" : null);
        _splitSharedRequested = true;
        try
        {
            var frame = prepared is null
                ? DrawSharedGpuFrame(scene, sceneId, sequence)
                : ProfiledDrawSharedGpuFrame(prepared.Snapshot.Input, sequence, prepared.Snapshot, sharedPreparation: prepared);
            AcceptSharedPreparation(_pendingSharedFrame is { Completed: false } ? prepared : null);
            if (_pendingSharedFrame is null) { _pendingSharedFrame = NewPendingSharedFrame(); _pendingSharedFrame.SynchronousFrame = frame; _pendingSharedFrame.Completed = true; _splitSharedFallbacks++; }
            else _splitSharedSubmissions++;
        }
        finally
        {
            _lastSharedPreparationSkip = _sharedPreparationSkip;
            _splitSharedRequested = false;
            _sharedPreparationSkip = null;
        }
    }

    private void AcceptSharedPreparation(PreparedSharedViewFrame? prepared)
    {
        _acceptedSharedPreparation = prepared is { Dependencies: not null } ? prepared : null;
        if (_gpuProfileFramePreparation) _profilePreviousPreparationScene = prepared?.Snapshot.Input.Scene;
    }

    internal SharedGpuFrame EndDrawSharedGpuFrame()
    {
        Own();
        var pending = _pendingSharedFrame ?? throw new RenderContractException("GPU_SHARED_SPLIT_NOT_PENDING");
        _pendingSharedFrame = null;
        var synchronous = pending.SynchronousFrame;
        var publication = pending.Publication;
        long serial = pending.SubmitSerial;
        pending.SynchronousFrame = null;
        pending.Completion = null;
        pending.Motion = null;
        _spareSharedFrame = pending;
        if (synchronous is not null) return synchronous;
        // Later owner work (for example the first frame's finite check) may have submitted and completed more
        // work after this publication; its own submission serial is what must be complete.
        try { return CommitSharedGpuPublication(publication, serial); }
        catch { PoisonSubmittedSharedPublication(publication); throw; }
    }

    // Called by Wait() after the owner Fence was observed (or found already complete).
    private void CompletePendingSharedFrame()
    {
        if (_pendingSharedFrame is not { Completed: false } pending || _splitSharedRecording) return;
        var completion = pending.Completion; pending.Completion = null; pending.Completed = true;
        try { completion?.Invoke(); }
        catch { AbortComputeReuse(); PoisonSubmittedSharedPublication(pending.Publication); throw; }
    }

    // Observed by the overlap probe and the skeleton's tests; not part of the public observation records.
    internal (long Submissions, long Fallbacks, bool Pending) InspectSplitShared() => (_splitSharedSubmissions, _splitSharedFallbacks, _pendingSharedFrame is not null);

    private int RecordSharedPreparationCommands(ForwardFrameInput input, out bool upload)
    {
        int index = _lastSharedCommand == 0 ? 1 : 0;
        GpuFrameSlot slot;
        byte[] packed;
        try
        {
            slot = _sharedPreparationCommands[index] ??= CreateSharedPreparationCommands();
            packed = slot.SharedFrameUniformBytes ??= new byte[_uniformBytes.Length];
            PackFrameUniform(input, input.Profile == "Desktop" ? 512u : 128u, packed, _renderWidth, _renderHeight);
            upload = !_frameUniformUploaded || !packed.AsSpan().SequenceEqual(_uploadedFrameUniform);
            if (upload)
                slot.SharedFrameUniform ??= Buffer(ColorFrameBytes,
                    BufferUsageFlags.TransferSrcBit, BufferMemoryRole.GpuStorage, recoverable: true);
        }
        catch (RenderContractException) when (!_poisoned)
        {
            _sharedPreparationSkip = "slot-allocation";
            upload = false;
            return -1;
        }
        BeginFrameCommand(slot.Command);
        BeginGpuInterval(slot.Command, slot);
        if (upload)
        {
            if (!_gpuIntervalOutputFailed && slot.IntervalCommands is { } interval)
                WriteGpuInterval(interval, slot.Command, "gpu1-uniform-upload-start", PipelineStageFlags.BottomOfPipeBit);
            fixed (byte* bytes = packed)
                _vk.CmdUpdateBuffer(slot.Command, slot.SharedFrameUniform!.Handle, 0, ColorFrameBytes, bytes);
        }
        return index;
    }

    private GpuFrameSlot CreateSharedPreparationCommands()
    {
        // A recording slot borrows the GPU1 fence at submit time. Its command
        // buffer is never sent through the GPU2 queue or the shared image ring.
        var slot = new GpuFrameSlot(false, BudgetHostStagingDelta, _uniformBytes.Length);
        var pool = new CommandPoolCreateInfo { SType = StructureType.CommandPoolCreateInfo,
            QueueFamilyIndex = DeviceInfo.QueueFamily, Flags = CommandPoolCreateFlags.ResetCommandBufferBit };
        CandidateCheck(_vk.CreateCommandPool(_device, in pool, null, out slot.Pool), "SharedPreparationPool");
        Created();
        try
        {
            var allocate = new CommandBufferAllocateInfo { SType = StructureType.CommandBufferAllocateInfo,
                CommandPool = slot.Pool, Level = CommandBufferLevel.Primary, CommandBufferCount = 1 };
            CandidateCheck(_vk.AllocateCommandBuffers(_device, in allocate, out slot.Command), "SharedPreparationCommand");
            return slot;
        }
        catch
        {
            _vk.DestroyCommandPool(_device, slot.Pool, null);
            Destroyed();
            throw;
        }
    }

    private void RecordSharedUniformCopy(GpuFrameSlot slot)
    {
        var upload = slot.SharedFrameUniform!;
        var barrier = new BufferMemoryBarrier { SType = StructureType.BufferMemoryBarrier,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            Buffer = upload.Handle, Size = ColorFrameBytes, SrcAccessMask = AccessFlags.TransferWriteBit,
            DstAccessMask = AccessFlags.TransferReadBit };
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.TransferBit, PipelineStageFlags.TransferBit,
            0, 0, null, 1, in barrier, 0, null);
        var copy = new BufferCopy(0, 0, ColorFrameBytes);
        _vk.CmdCopyBuffer(_command, upload.Handle, _uniform.Handle, 1, in copy);
        barrier.Buffer = _uniform.Handle;
        barrier.DstAccessMask = AccessFlags.UniformReadBit;
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.TransferBit,
            PipelineStageFlags.VertexShaderBit | PipelineStageFlags.FragmentShaderBit,
            0, 0, null, 1, in barrier, 0, null);
    }

    /// <summary>Reports the last GPU1 window preparation decision without waiting for the submitted frame.</summary>
    public (long EarlyRecordings, string? EarlyPreparationSkip, long SlotAllocationBytes) InspectSharedFramePreparation()
    {
        CheckOwner();
        return (_sharedEarlyRecordings, _lastSharedPreparationSkip,
            _gpuFrames.Where(slot => slot.Local).Sum(AllocationBytes) + _sharedPreparationCommands.Sum(slot =>
                (long)((slot?.SharedFrameUniform?.Allocation ?? 0) + (slot?.SharedOutputUi?.Allocation ?? 0))));

        static long AllocationBytes(GpuFrameSlot slot) =>
            (long)((slot.Upload?.Allocation ?? 0) + (slot.OverlayVertices?.Allocation ?? 0) + (slot.HudUpload?.Allocation ?? 0)) +
            slot.RetainedUploads.Sum(buffer => (long)buffer.Allocation);
    }

    internal long InspectSharedOutputPacks() { CheckOwner(); return _sharedEarlyOutputPacks; }

    private void DestroySharedPreparationCommands()
    {
        foreach (var slot in _sharedPreparationCommands)
        {
            if (slot is null) continue;
            DestroyGpuInterval(slot.IntervalCommands);
            _vk.DestroyCommandPool(_device, slot.Pool, null);
            Destroyed();
            DestroySharedOutputPack(slot);
            if (slot.SharedFrameUniform is { } uniform) Free(uniform);
        }
        Array.Clear(_sharedPreparationCommands);
    }
}
