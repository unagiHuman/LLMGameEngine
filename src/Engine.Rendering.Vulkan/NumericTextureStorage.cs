using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

internal static class NumericTextureStorage
{
    internal static NumericTextureLayout Layout(RenderBufferFormat format, TextureMipFilter mipFilter = TextureMipFilter.None)
        => new(format == RenderBufferFormat.Rgba16Float, mipFilter);

    internal static int BytesPerTexel(RenderBufferFormat format)
        => format == RenderBufferFormat.Rgba16Float ? 8 : checked((int)format * sizeof(float));

    internal static long Bytes(int width, int height, RenderBufferFormat format, TextureMipFilter mipFilter)
    {
        long texels = checked((long)width * height);
        if (mipFilter != TextureMipFilter.None)
        {
            while (width > 1 || height > 1)
            {
                width = Math.Max(1, width / 2);
                height = Math.Max(1, height / 2);
                texels = checked(texels + (long)width * height);
            }
        }
        return checked(texels * BytesPerTexel(format));
    }

    internal static byte[] Encode(int width, int height, RenderBufferFormat format, TextureMipFilter mipFilter, ReadOnlySpan<float> values, bool manualMips = false)
    {
        bool half = format == RenderBufferFormat.Rgba16Float;
        int stride = BytesPerTexel(format);
        var bytes = new byte[checked((int)Bytes(width, height, format, mipFilter))];
        if (!half)
            MemoryMarshal.AsBytes(values).CopyTo(bytes);
        else
        {
            var packed = MemoryMarshal.Cast<byte, Half>(bytes.AsSpan());
            for (int i = 0; i < values.Length; i++) packed[i] = (Half)values[i];
        }

        if (manualMips) return bytes;
        int offset = 0;
        while (mipFilter != TextureMipFilter.None && (width > 1 || height > 1))
        {
            int nextWidth = Math.Max(1, width / 2), nextHeight = Math.Max(1, height / 2);
            int nextOffset = checked(offset + width * height * stride);
            for (int y = 0; y < nextHeight; y++)
            for (int x = 0; x < nextWidth; x++)
            {
                double left = (double)x * width / nextWidth, right = (double)(x + 1) * width / nextWidth;
                double top = (double)y * height / nextHeight, bottom = (double)(y + 1) * height / nextHeight;
                double area = (right - left) * (bottom - top);
                double r = 0, g = 0, b = 0, a = 0;
                for (int sy = (int)top; sy < Math.Ceiling(bottom); sy++)
                for (int sx = (int)left; sx < Math.Ceiling(right); sx++)
                {
                    double weight = (Math.Min(right, sx + 1) - Math.Max(left, sx)) *
                        (Math.Min(bottom, sy + 1) - Math.Max(top, sy));
                    var value = Read((sy * width + sx) * stride + offset);
                    r += value.X * weight; g += value.Y * weight; b += value.Z * weight; a += value.W * weight;
                }
                var average = new Vector4((float)(r/area), (float)(g/area), (float)(b/area), (float)(a/area));
                int output = (y * nextWidth + x) * stride + nextOffset;
                if (half)
                {
                    var packed = MemoryMarshal.Cast<byte, Half>(bytes.AsSpan(output, stride));
                    packed[0] = (Half)average.X; packed[1] = (Half)average.Y;
                    packed[2] = (Half)average.Z; packed[3] = (Half)average.W;
                }
                else
                    MemoryMarshal.Write(bytes.AsSpan(output, stride), in average);
            }
            (width, height, offset) = (nextWidth, nextHeight, nextOffset);
        }
        return bytes;

        Vector4 Read(int index)
        {
            var texel = bytes.AsSpan(index, stride);
            if (!half) return MemoryMarshal.Read<Vector4>(texel);
            var packed = MemoryMarshal.Cast<byte, Half>(texel);
            return new((float)packed[0], (float)packed[1], (float)packed[2], (float)packed[3]);
        }
    }
}
