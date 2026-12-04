using System.Buffers.Binary;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Explicit iteration products are for local trials and are not releasable.</summary>
public enum ShaderCookProfile
{
    Standard,
    Iteration,
    /// <summary>Local Windows skeleton products with the same compiler optimization as Standard.</summary>
    ProductParityIteration
}

internal static class ShaderIterationMarker
{
    internal const string Text = "engine.shader-iteration";
    private static readonly byte[] Marker = Encoding.UTF8.GetBytes(Text + "\0");
    internal static byte[] Mark(byte[] bytes)
    {
        if (bytes.Length < 20 || bytes.Length % 4 != 0 || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != 0x07230203)
            throw new RenderContractException("SHADER_ITERATION_SPIRV");
        int offset = 20;
        while (offset < bytes.Length)
        {
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset));
            int count = (int)(word >> 16), op = (int)(word & 0xffff);
            if (count == 0 || checked(offset + count * 4) > bytes.Length) throw new RenderContractException("SHADER_ITERATION_SPIRV");
            // Debug instructions precede annotations, types, constants and functions.
            if (op is 71 or 72 or 73 or 74 or 75 || op is >= 19 and <= 39 || op == 54) break;
            offset += count * 4;
        }
        int words = 1 + (Marker.Length + 3) / 4;
        byte[] result = new byte[checked(bytes.Length + words * 4)];
        bytes.AsSpan(0, offset).CopyTo(result);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(offset), ((uint)words << 16) | 330u);
        Marker.CopyTo(result.AsSpan(offset + 4));
        bytes.AsSpan(offset).CopyTo(result.AsSpan(offset + words * 4));
        return result;
    }

    internal static bool Contains(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 20 || bytes.Length % 4 != 0 || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != 0x07230203) return false;
        for (int i = 20; i < bytes.Length;)
        {
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(bytes[i..]);
            int size = checked((int)(word >> 16) * 4);
            if (size == 0 || size > bytes.Length - i) throw new RenderContractException("SHADER_ITERATION_SPIRV");
            if ((word & 0xffff) == 330 && size >= Marker.Length + 4 && bytes.Slice(i + 4, Marker.Length).SequenceEqual(Marker)) return true;
            i += size;
        }
        return false;
    }
}
