using Engine.Rendering;
using Engine.Three.Addons;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    // Only the new composite guarantees that an omitted input is never sampled.
    // Older Cook products have the same pass IDs but read every intermediate.
    private sealed class SsrStages(string composite, string history, HistoryReceipt receipt)
    {
        internal readonly string Composite = composite;
        internal readonly string Trace = composite + "-trace";
        private readonly string filter = composite + "-filter", blur = composite + "-blur";
        private readonly string bounce = composite + "-bounce", store = "history-store-" + history;
        internal SSRPass.Work Work;

        internal void Prepare(float[] mode)
        {
            Work = SSRPass.Work.From(mode[0], mode[1], mode[2], mode[3]);
            receipt.SkipStore = !Work.Bounce;
        }

        internal bool Omit(string id) =>
            !Work.Trace && id == Trace || !Work.Blur && (id == filter || id == blur) ||
            !Work.Bounce && (id == bounce || id == store);
    }

    private readonly List<SsrStages> _ssrStages = [];

    private void RegisterSsrStages(ColorPassDefinition pass)
    {
        if (pass.Shader?.Program.EntryPoint is not (SSRPass.CompositeProgram or ScreenEffectState.SsrBlend) ||
            !pass.Id.StartsWith("user-three-composer-", StringComparison.Ordinal) ||
            pass.Uniforms.GetValueOrDefault("modeInfo") is not { Length: 4 }) return;
        string history = pass.Id[5..] + "-bounce";
        if (_colorHistories.TryGetValue(history, out var definition) &&
            pass.Samples.GetValueOrDefault("bounceMap")?.Resource == definition.Source)
            _ssrStages.Add(new(pass.Id, history, _historyReceipts[history]));
    }

    private bool OmitSsrStage(string id)
    {
        foreach (var stages in _ssrStages)
            if (stages.Omit(id)) return true;
        return false;
    }

    // Only hold a private normal attachment when every reader is inactive.
    // Hold initializes the image layout on first use and preserves it thereafter.
    private bool HoldSsrNormals(RenderViews views, string viewId)
    {
        if (_ssrStages.Count == 0) return false;
        bool found = false;
        for (int i = 0; i < views.PostInputs.Count; i++)
        {
            var input = views.PostInputs[i];
            if (input.ViewId != viewId) continue;
            if (input.SampleName != "normals") return false;
            bool omitted = false;
            foreach (var stages in _ssrStages)
                if (!stages.Work.Normals && (IsUserPassId(stages.Trace, input.PassId) ||
                    IsUserPassId(stages.Composite, input.PassId))) omitted = true;
            if (!omitted) return false;
            found = true;
        }
        if (!found) return false;
        for (int i = 0; i < views.MaterialInputs.Count; i++)
            if (views.MaterialInputs[i].ViewId == viewId) return false;
        return true;
    }
}
