using Engine.Rendering;

namespace Engine.Three.Addons;

public sealed partial class EffectComposer
{
    private bool[]? lastSelection, scratch;
    private string[]? passNames;

    internal SSAARenderPass? SamplingPass => registered.Count == 0 ? null :
        registered[0] as SSAARenderPass ?? (registered.Count > 1 && registered[0] is RenderPass
            ? registered[1] as SSAARenderPass : null);

    private void ValidateSamples(SSAARenderPass sampling)
    {
        var fallback = registered[0] as RenderPass ?? (registered.Count > 1 ? registered[1] as RenderPass : null);
        if (fallback is not null && (fallback.scene != sampling.scene || fallback.camera != sampling.camera) ||
            registered.Skip(fallback is null ? 1 : 2).Any(pass => pass is RenderPass or SSAARenderPass) ||
            registered.SkipLast(1).Any(pass => pass is OutputPass))
            throw new RenderContractException("THREE_COMPOSER_ORDER",
                "Start with one SSAARenderPass or TAARenderPass and optionally an adjacent RenderPass for the same scene and camera. Keep OutputPass last.");
    }

    // Both scene passes replace the full color. Only the last enabled one is visible.
    internal Pass ScenePass(bool[] selected)
    {
        if (selected.Length > 1 && selected[1] && registered[1] is RenderPass or SSAARenderPass) return registered[1];
        if (selected[0]) return registered[0];
        throw new RenderContractException("THREE_COMPOSER_ORDER", "Enable RenderPass, SSAARenderPass or TAARenderPass at the start of EffectComposer.");
    }

    internal string SamplePassId(int index) =>
        (passNames ??= Enumerable.Range(0, registered.Count).Select(PassId).ToArray())[index];

    private bool[] BeginSampleSelection()
    {
        if (scratch?.Length != registered.Count) scratch = new bool[registered.Count];
        Array.Clear(scratch);
        return scratch;
    }

    private bool[] EndSampleSelection(bool[] selected)
    {
        // Draw plans retain their immutable selection when a previous plan is reactivated.
        if (lastSelection is not null && selected.AsSpan().SequenceEqual(lastSelection)) return lastSelection;
        scratch = null;
        return lastSelection = selected;
    }
}
