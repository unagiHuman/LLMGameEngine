using System.Text;
using Silk.NET.Vulkan;

namespace Engine.Rendering.WebGL2;

/// <summary>Names in a GPU debugger (VK_EXT_debug_utils): a section lasts until the next one or the end of the frame, a point is one draw.
/// Render thread only.</summary>
unsafe sealed class GpuLabels
{
    private readonly delegate* unmanaged<CommandBuffer, DebugUtilsLabelEXT*, void> begin, insert; private readonly delegate* unmanaged<CommandBuffer, void> end;
    private readonly bool pieces; private bool open;
    private GpuLabels(nint begin, nint end, nint insert, bool pieces)
    {
        this.begin = (delegate* unmanaged<CommandBuffer, DebugUtilsLabelEXT*, void>)begin; this.end = (delegate* unmanaged<CommandBuffer, void>)end;
        this.insert = (delegate* unmanaged<CommandBuffer, DebugUtilsLabelEXT*, void>)insert; this.pieces = pieces;
    }
    /// <summary>Null where the instance does not have the extension.</summary>
    public static GpuLabels For(Gpu g)
    {
        nint At(string name) => (nint)(void*)g.vk.GetInstanceProcAddr(g.Instance, name);
        nint begin = At("vkCmdBeginDebugUtilsLabelEXT"), end = At("vkCmdEndDebugUtilsLabelEXT"), insert = At("vkCmdInsertDebugUtilsLabelEXT");
        return begin == 0 || end == 0 || insert == 0 ? null : new(begin, end, insert, g.WholePasses);
    }
    public void Section(CommandBuffer cmd, string label)
    {
        // With WholePasses a frame is several command buffers, and a section must end in the one it began in: points instead.
        if (pieces) { Point(cmd, label); return; }
        if (open) end(cmd);
        Write(begin, cmd, label); open = true;
    }
    public void Point(CommandBuffer cmd, string label) => Write(insert, cmd, label);
    public void EndFrame(CommandBuffer cmd) { if (open) end(cmd); open = false; }
    private static void Write(delegate* unmanaged<CommandBuffer, DebugUtilsLabelEXT*, void> call, CommandBuffer cmd, string label)
    {
        int n = Encoding.UTF8.GetMaxByteCount(label.Length) + 1; byte[] big = n > 512 ? new byte[n] : null;
        Span<byte> text = big ?? stackalloc byte[512]; text[Encoding.UTF8.GetBytes(label, text)] = 0;
        fixed (byte* p = text) { var info = new DebugUtilsLabelEXT { SType = StructureType.DebugUtilsLabelExt, PLabelName = p }; call(cmd, &info); }
    }
}
