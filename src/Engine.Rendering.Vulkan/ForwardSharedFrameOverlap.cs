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
    private bool _splitSharedRequested, _splitSharedRecording;
    private long _splitSharedSubmissions, _splitSharedFallbacks;

    private bool SplitSharedEligible
        => _splitSharedRequested && _pipelineSettings is not null && !_legacySharedCopy && !IsDeferred
            && !DevelopmentNonfiniteMarkers && !_legacyFrameMetadata && !_legacyCpuPreparation && _recordingGpuFrame is null && !HasPendingGpuFrames;

    internal sealed record PreparedSharedMotion(RenderMotionFrame Current, RenderMotionFrame? Previous, RenderMotionTable Table);

    internal sealed record PreparedSharedViewFrame(RenderSceneFrame.RenderInput Snapshot,
        Dictionary<string, MaterialProgramBinding>? ViewBindings, RenderViewInputs? ColorView,
        Dictionary<string, PreparedColorUniforms> Uniforms, float[] Displacement,
        PreparedOffscreenView[] Views, double PreparationMilliseconds)
    {
        internal int CommandIndex { get; init; } = -1;
        internal bool UploadUniform { get; init; }
        internal long PreparationEndQpc { get; init; }
        internal PreparedSharedMotion? Motion { get; init; }
        internal string[] MaterialHashes { get; init; } = [];
        internal PreparedMaterialValues?[]? MaterialValues { get; init; }
        internal ForwardRasterRequest[]? RasterRequests { get; init; }
        internal PipelineSceneConfiguration? PriorConfiguration { get; init; }
        internal GpuProfileFramePreparation? Profile { get; init; }
        internal SharedPreparationDependencies? Dependencies { get; init; }
        internal SharedMaterialPreparation? Materials { get; init; }
        internal bool ReuseMainSelection { get; init; }
        internal List<(int Index, ForwardInstance Row)>? MovedMainRows { get; init; }
        internal ForwardCamera? TaaSelectionCamera { get; init; }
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
            !views.MaterialInputs.Any(binding => binding.SampleName is null);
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
            Dictionary<ForwardMesh, ForwardClipBounds>? changedBounds = null;
            ForwardClipBounds? IncomingBounds(ForwardMesh mesh)
            {
                if (_meshes.TryGetValue(mesh.Id, out var target) && ReferenceEquals(target.OwnedSource, mesh))
                    return target.ClipBounds;
                changedBounds ??= new(ReferenceEqualityComparer.Instance);
                if (!changedBounds.TryGetValue(mesh, out var bounds))
                {
                    bounds = ForwardClipBounds.Capture(mesh.Vertices);
                    changedBounds.Add(mesh, bounds);
                }
                return bounds;
            }

            bool sameDisplacement = prior is not null && displacement.AsSpan().SequenceEqual(prior.Displacement);
            bool sameBounds = sameRows && sameDisplacement;
            var taaSelection = StableTaaSelectionCamera(input.Scene.Camera);
            bool prepareMain = !UsesForwardTaa || taaSelection is not null;
            var cullInput = taaSelection is null ? input.Scene : input.Scene with { Camera = taaSelection };
            var previousCull = prior?.TaaSelectionCamera is { } oldCamera ? previous! with { Camera = oldCamera } : previous;
            bool sameMainLayers = previous is not null && SameViewLayers(previous.Views, views);
            bool reuseMainSelection = prepareMain && sameBounds && sameMainLayers &&
                PreparedRenderWorld.ReusesSelection(previousCull!, cullInput, displacement, true, IncomingBounds);
            var movedMainRows = prepareMain && !sameRows && sameDisplacement && sameMainLayers
                ? _prepared.PrepareMovedRows(previousCull!, cullInput,
                    ReferenceEquals(_acceptedSharedPreparation?.MovedMainRows, _movesA) ? _movesB : _movesA, displacement, IncomingBounds) : null;
            reuseMainSelection |= movedMainRows is not null;
            if (prepareMain && !reuseMainSelection)
                (_nextSharedCull ??= new(SharedViewCullCapacity)).Extract(cullInput, displacement, true, IncomingBounds);
            profile?.Mark("main-selection");
            PreparedOffscreenView[] offscreen = [];
            if (views is { Views.Count: > 0 })
            {
                offscreen = new PreparedOffscreenView[views.Views.Count];
                for (int i = 0; i < offscreen.Length; i++)
                    offscreen[i] = PrepareOffscreenView(input, views, views.Views[i], displacement, IncomingBounds,
                        sameDisplacement && sameViewLayout ? prior!.Views[i] : null, previous, sameRows);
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
            return new(snapshot, bindings, view, uniforms, displacement, offscreen, milliseconds)
            {
                CommandIndex = commandIndex, UploadUniform = upload, Motion = motion, MaterialHashes = hashes,
                MaterialValues = materialValues, RasterRequests = raster, PriorConfiguration = configuration,
                PreparationEndQpc = _gpuProfileTimeline ? ended : 0,
                Dependencies = dependencies, Materials = materialPreparation, ReuseMainSelection = reuseMainSelection,
                MovedMainRows = movedMainRows,
                TaaSelectionCamera = taaSelection,
                Profile = profile is null ? null : profile.Complete(input.Scene, _profilePreviousPreparationScene) with
                {
                    ReusedMainSelection = reuseMainSelection,
                    ReusedOffscreenSelections = offscreen.Count(selection => selection.Reused),
                    ReusedRasterRequests = reuseRaster,
                    ReusedViewValidation = reuseViewValidation,
                    ReusedViewBindings = reuseViewBindings,
                    ReusedMaterialResolutions = materialPreparation?.ResolvedReuses ?? 0,
                    ReusedMaterialHashes = materialPreparation?.HashReuses ?? 0
                }
            };
        }
        catch
        {
            _nextSharedCull?.ClearSelection();
            throw;
        }
        finally { materialPreparation?.ReleasePrevious(); _preparingSharedMaterials = null; _renderViewProgramBindings = null; }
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
            if (_pendingSharedFrame is null) { _pendingSharedFrame = new() { SynchronousFrame = frame, Completed = true }; _splitSharedFallbacks++; }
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
        if (pending.SynchronousFrame is { } synchronous) return synchronous;
        // Later owner work (for example the first frame's finite check) may have submitted and completed more
        // work after this publication; its own submission serial is what must be complete.
        try { return CommitSharedGpuPublication(pending.Publication, pending.SubmitSerial); }
        catch { PoisonSubmittedSharedPublication(pending.Publication); throw; }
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
            (long)((slot.Upload?.Allocation ?? 0) + (slot.OverlayVertices?.Allocation ?? 0)) +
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
