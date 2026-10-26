using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>IRに明示された入力予算を製品にも適用する。旧IRは1MiBのまま。</summary>
internal static class ShaderProductLimits
{
    internal const int MaximumIrBytes = 2 * 1024 * 1024;
    internal static int For(params ShaderProgram[] programs) => checked((int)programs.Max(p =>
        p.Capacity == ShaderCapacity.DeviceBudget ? p.InputBudgetBytes : 1048576L));
    internal static void Check(long bytes, params ShaderProgram[] programs)
    { if (bytes <= 0 || bytes > For(programs)) throw new RenderContractException("SHADER_PRODUCT_BUDGET"); }
    internal static byte[] Read(string path, int maximum)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length <= 0 || stream.Length > maximum) throw new RenderContractException("SHADER_PRODUCT_BUDGET");
        var bytes = new byte[checked((int)stream.Length)]; stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new RenderContractException("SHADER_PRODUCT_LENGTH");
        return bytes;
    }
}
