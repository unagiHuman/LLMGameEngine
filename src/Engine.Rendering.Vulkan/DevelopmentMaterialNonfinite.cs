#if SHADER_DEVELOPMENT_WORKER
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>A material identified by the bad pixel in the completed Forward extract.</summary>
public sealed record DevelopmentMaterialFault(string? ProgramId, MaterialShaderPackage Package, ShaderStage Stage,
    int X, int Y, int? NodeId, string? Operation, string? Function, string? CalledFunction, ShaderSourceSpan? Source);

public sealed unsafe partial class ForwardRenderer
{
    private bool _developmentMaterialFaultObserved;
    private bool _developmentReuseSubmittedCamera;
    private Action? _pendingDevelopmentMaterialDiagnostic;

    /// <summary>Dev session callback. Runs only when the material extract reports a bad pixel.</summary>
    public Action<ForwardRenderer, ForwardFrameInput, DevelopmentMaterialFault>? DevelopmentMaterialNonfinite { get; set; }

    private void ReportDevelopmentMaterialFault(ForwardFrameInput input, CompiledRenderGraph graph, uint pixel,
        uint[] sample, Action<ForwardRenderer, ForwardFrameInput, DevelopmentMaterialFault> diagnose)
    {
        var fault = FindDevelopmentMaterialFault(input, graph, pixel, sample);
        if (fault is null) return;
        _developmentMaterialFaultObserved = true;
        diagnose(this, input, fault);
    }

    private DevelopmentMaterialFault? FindDevelopmentMaterialFault(ForwardFrameInput input, CompiledRenderGraph graph,
        uint pixel, ReadOnlySpan<uint> sample)
    {
        if (pixel >= (ulong)_ids.Width * _ids.Height) return null;
        int x = (int)(pixel % _ids.Width), y = (int)(pixel / _ids.Width);
        var programs = _materialProgramLibrary?.Programs.ToArray() ?? [];
        var values = MemoryMarshal.Cast<uint, float>(sample);
        float signature = -values[1], payload = -values[2];
        if (float.IsNaN(values[0]) && signature is >= 1 and <= 2 * ShaderGlslTranslucentChecks.VertexTag &&
            payload is >= 1 and <= ShaderGlslTranslucentChecks.VertexTag && signature == (int)signature && payload == (int)payload)
        {
            bool vertex = signature > ShaderGlslTranslucentChecks.VertexTag;
            uint tag = (uint)signature - 1 - (vertex ? (uint)ShaderGlslTranslucentChecks.VertexTag : 0);
            var matching = programs.Where(pair =>
            {
                var shader = vertex ? pair.Value.Vertex : pair.Value.Fragment;
                return (vertex ? shader.HasGlslVertex && pair.Value.Fragment.HasGlslTranslucentMaterial
                    : shader.HasGlslTranslucentMaterial || shader.DevelopmentCheckedFunction is not null) &&
                    ShaderGlslTranslucentChecks.Signature(shader) == tag;
            }).ToArray();
            if (matching.Length == 1)
                return Fault(matching[0].Key, matching[0].Value, vertex ? ShaderStage.Vertex : ShaderStage.Fragment, (uint)payload - 1, x, y);
            if (matching.Length == 0 && !vertex && _defaultMaterialPackage is { } fallback &&
                (fallback.Fragment.HasGlslTranslucentMaterial || fallback.Fragment.DevelopmentCheckedFunction is not null) &&
                ShaderGlslTranslucentChecks.Signature(fallback.Fragment) == tag)
                return Fault(null, fallback, ShaderStage.Fragment, (uint)payload - 1, x, y);
            return null;
        }

        var barrier = graph.Barriers.LastOrDefault(barrier => barrier.ResourceId == "objectId");
        if (barrier is null) return null;
        uint id = ReadDevelopmentMaterialObjectId(x, y, Layout(barrier.NewLayout));
        var instance = input.Scene.Instances.FirstOrDefault(instance => instance.ObjectId == id);
        if (id == 0 || instance is null) return null;
        var bound = DeclaredMaterialBinding(input.Scene.Materials[instance.MaterialIndex]);
        var package = bound is null ? _defaultMaterialPackage : _materialProgramLibrary?.FindPackage(bound.ProgramId);
        if (package is null) return null;
        if (sample[0] == ShaderGlslVertexChecks.Marker)
        {
            var (low, high) = ShaderGlslVertexChecks.Signature(package.Vertex);
            uint mask = ShaderGlslVertexChecks.PayloadMask;
            uint nan = ShaderGlslVertexChecks.NaN;
            if (sample[1] != (nan | low) || sample[2] != (nan | high) || (sample[3] & ~mask) != nan) return null;
            uint site = sample[3] & mask;
            if (site == ShaderGlslVertexChecks.DisplacementSite) throw VertexDisplacementError(package.Vertex);
            return Fault(bound?.ProgramId, package, ShaderStage.Vertex, site, x, y);
        }
        return Fault(bound?.ProgramId, package, ShaderStage.Fragment, 0, x, y);
    }

    private static DevelopmentMaterialFault? Fault(string? id, MaterialShaderPackage package, ShaderStage stage,
        uint site, int x, int y)
    {
        var program = stage == ShaderStage.Vertex ? package.Vertex : package.Fragment;
        if (program.NumericChecks != ShaderNumericChecks.FinalOutput && program.DevelopmentCheckedFunction is null) return null;
        if (program.DevelopmentCheckedFunction is null || site == 0)
            return new(id, package, stage, x, y, null, null, null, null, null);
        int index = checked((int)site - 1);
        if (index < program.NodeData.Length)
        {
            var node = program.NodeData[index];
            // Some GPU optimizers fold a return-site check into its consumer.
            // A unique call feeding that consumer through value routing is the
            // only function we can inspect without guessing among producers.
            string? call = node.Operation == ShaderOperation.Call ? node.Name
                : program.DevelopmentCheckedFunction == "" ? RoutedFunction(program.NodeData, node) : null;
            return At(node, null, call);
        }
        index -= program.NodeData.Length;
        foreach (var function in program.GraphFunctionData)
        {
            if (index < function.NodeData.Length)
            {
                var node = function.NodeData[index];
                return At(node, function.Name, node.Operation == ShaderOperation.Call ? node.Name : null);
            }
            index -= function.NodeData.Length;
        }
        return null;

        DevelopmentMaterialFault At(ShaderNode node, string? function, string? call) =>
            new(id, package, stage, x, y, checked((int)site - 1), node.Operation.ToString(), function,
                call, node.Source.Line > 0 ? node.Source : null);
    }

    private static string? RoutedFunction(ReadOnlySpan<ShaderNode> nodes, ShaderNode consumer)
    {
        var pending = new Stack<int>(consumer.Arguments);
        var seen = new HashSet<int>();
        string? function = null;
        while (pending.TryPop(out int id))
        {
            if (!seen.Add(id)) continue;
            var node = nodes[id];
            if (node.Operation == ShaderOperation.Call)
            {
                if (function is not null && function != node.Name) return null;
                function = node.Name;
            }
            else if (node.Operation is ShaderOperation.NumericConstruct or ShaderOperation.Components or ShaderOperation.Broadcast)
                foreach (int argument in node.Arguments) pending.Push(argument);
        }
        return function;
    }

    private uint ReadDevelopmentMaterialObjectId(int x, int y, ImageLayout layout)
    {
        Wait();
        var staging = EnsureTensorReadback(sizeof(uint));
        Begin();
        Transition(_ids, layout, ImageLayout.TransferSrcOptimal, PipelineStageFlags.AllCommandsBit,
            PipelineStageFlags.TransferBit, AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit, AccessFlags.TransferReadBit);
        var copy = new BufferImageCopy
        {
            ImageSubresource = new(ImageAspectFlags.ColorBit, 0, 0, 1),
            ImageOffset = new(x, y, 0),
            ImageExtent = new(1, 1, 1)
        };
        _vk.CmdCopyImageToBuffer(_command, _ids.Handle, ImageLayout.TransferSrcOptimal, staging.Handle, 1, in copy);
        Transition(_ids, ImageLayout.TransferSrcOptimal, layout, PipelineStageFlags.TransferBit,
            PipelineStageFlags.AllCommandsBit, AccessFlags.TransferReadBit, AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit);
        var mapped = new BufferMemoryBarrier
        {
            SType = StructureType.BufferMemoryBarrier,
            SrcAccessMask = AccessFlags.TransferWriteBit,
            DstAccessMask = AccessFlags.HostReadBit,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored,
            DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            Buffer = staging.Handle,
            Size = sizeof(uint)
        };
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.TransferBit, PipelineStageFlags.HostBit, 0, 0, null, 1, in mapped, 0, null);
        Submit();
        return BinaryPrimitives.ReadUInt32LittleEndian(ReadPipelineBuffer(staging, sizeof(uint)));
    }

    /// <summary>Capture the same input on a disposable renderer with one diagnostic material substituted.</summary>
    public DevelopmentMaterialFault? CaptureDevelopmentMaterialFault(ForwardShaderPaths paths, ForwardFrameInput input,
        DevelopmentMaterialFault original, MaterialShaderPackage diagnostic)
    {
        Own();
        if (!DevelopmentNonfiniteMarkers) throw new RenderContractException("SHADER_DEV_MATERIAL_DIAGNOSTIC_UNAVAILABLE");
        if (original.ProgramId is { } id && _materialProgramLibrary is { } library)
        {
            var programs = library.Programs.ToDictionary();
            programs[id] = diagnostic;
            paths = paths with { MaterialPrograms = new(programs, library.Defaults, library.DeclaredShadows, library.DeviceBudget, library.IsAuthorComposition) };
        }
        else paths = paths with { MaterialPackage = diagnostic };
        // Use the same presentation extent policy without creating a window or
        // publishing an image. The submitted input already contains any jitter.
        var retry = CreatePipeline(paths, _pipelineSettings!, _pipelinePaths!, gpuPresentation: _gpuPresentation);
        retry._developmentReuseSubmittedCamera = true;
        DevelopmentMaterialFault? result = null;
        try
        {
            if (_skeletonMaterialBinding is { } binding) retry.SetSkeletonMaterialBinding(binding, _skeletonMaterialBlend);
            retry.DevelopmentMaterialNonfinite = (_, _, found) =>
            {
                if (ReferenceEquals(found.Package, diagnostic) && found.Stage == original.Stage) result = found;
            };
            retry.DrawPipeline(input);
            return result;
        }
        finally
        {
            retry.Dispose();
            var resources = retry.Resources();
            if (resources.Live != 0 || resources.AllocationBytes != 0 || resources.Created != resources.Destroyed)
                throw new RenderContractException("SHADER_DEV_MATERIAL_DIAGNOSTIC_TEARDOWN");
        }
    }
}
#endif
