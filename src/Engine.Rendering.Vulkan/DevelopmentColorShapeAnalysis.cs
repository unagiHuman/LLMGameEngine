#if SHADER_DEVELOPMENT_WORKER
using System.Runtime.CompilerServices;
using Engine.Rendering;

[assembly: InternalsVisibleTo("Engine.GraphicsShowcase.Live")]

namespace Engine.Rendering.Vulkan;

// This is only an inventory for a private transaction. It does not authorize
// an exchange: the ordinary replacement continues to reject changed declarations.
internal sealed record DevelopmentColorShapeInventory(string PassId,string[] RecreatedBuffers,string[] ResetHistories,
    ulong CandidateStorageBytes,ulong NewHistoryBytes);

internal static class DevelopmentColorShapeAnalysis
{
    internal static DevelopmentColorShapeInventory Inspect(ColorPipelinePlan accepted,ColorPipelinePlan candidate,int width,int height)
    {
        ArgumentNullException.ThrowIfNull(accepted);ArgumentNullException.ThrowIfNull(candidate);
        if(width<1||height<1)throw new RenderContractException("COLOR_SHADER_SHAPE_EXTENT");
        if(accepted.Histories.Count!=candidate.Histories.Count||accepted.Buffers.Count!=candidate.Buffers.Count)
            throw new RenderContractException("COLOR_SHADER_REPLACEMENT_DECLARATION_CHANGED");
        var changed=new List<string>();
        foreach(var pair in accepted.Buffers.Zip(candidate.Buffers))
        {
            if((pair.First with{Extent=pair.Second.Extent})!=pair.Second)
                throw new RenderContractException("COLOR_SHADER_REPLACEMENT_DECLARATION_CHANGED");
            if(pair.First.Extent!=pair.Second.Extent)changed.Add(pair.Second.Resource);
        }
        bool historyChanged=false;
        foreach(var pair in accepted.Histories.Zip(candidate.Histories))
        {
            if((pair.First with{Extent=pair.Second.Extent})!=pair.Second)
                throw new RenderContractException("COLOR_SHADER_REPLACEMENT_DECLARATION_CHANGED");
            historyChanged|=pair.First.Extent!=pair.Second.Extent;
        }
        if(changed.Count==0&&!historyChanged)throw new RenderContractException("COLOR_SHADER_SHAPE_UNCHANGED");
        // Reuse the existing strict canonical comparison after masking only the extent
        // declarations. In particular, shader ABI, ownership, samples, budgets and
        // all non-shape declarations remain subject to the existing checks.
        var normalized=new ColorPipelinePlan(candidate.Passes,candidate.OutputResource,accepted.Histories,accepted.Buffers,
            candidate.StorageBufferBudget,candidate.Images,candidate.ResourceProfile,candidate.GeometryInputs,candidate.MaterialInputs,candidate.BudgetPolicy)
            {Deferred=candidate.Deferred,Composition=candidate.Composition};
        var comparison=ColorShaderReplacement.Compare(accepted,normalized);
        if(!comparison.Compatible)throw new RenderContractException(comparison.Code);
        if(candidate.Images.Count!=0||candidate.PremultipliedLayer is not null||candidate.SortedAlphaLayer is not null
            ||accepted.UsesNumericTextures||candidate.UsesNumericTextures)
            throw new RenderContractException("COLOR_SHADER_SHAPE_RESOURCE_UNSUPPORTED");
        ulong storage=0,history=0;
        foreach(var buffer in candidate.Buffers)
        {
            storage=checked(storage+(ulong)buffer.Bytes(width,height));
        }
        if(storage>(ulong)candidate.StorageBufferBudget)throw new RenderContractException("RENDER_BUFFER_MEMORY_BUDGET");
        foreach(var h in candidate.Histories)
        {
            var e=h.Extent.Resolve(width,height);history=checked(history+(ulong)e.Width*(uint)e.Height*(uint)NumericTextureStorage.BytesPerTexel(h.Format)*2);
        }
        return new(comparison.PassId!,changed.ToArray(),candidate.Histories.Select(h=>h.Id).ToArray(),storage,history);
    }
}
#endif
