namespace Engine.Rendering;

/// <summary>Immutable linear RGBA32F 2D array; mip levels keep the same layer count.</summary>
public sealed class Texture2DArrayAsset
{
    internal ShaderGlslVolumeLayout Layout { get; }
    public int Width => Layout.Levels[0].Width;
    public int Height => Layout.Levels[0].Height;
    public int Layers => Layout.Levels[0].Depth;
    public int MipLevels => Layout.Levels.Length;
    public Texture2DArrayAsset(int width, int height, int layers, IReadOnlyList<float[]> mipLevels, TextureFilter filter = TextureFilter.Linear)
        => Layout = new(width, height, layers, false, mipLevels, filter);
}

/// <summary>Immutable linear RGBA32F 3D texture; width, height and depth shrink at each mip level.</summary>
public sealed class Texture3DAsset
{
    internal ShaderGlslVolumeLayout Layout { get; }
    public int Width => Layout.Levels[0].Width;
    public int Height => Layout.Levels[0].Height;
    public int Depth => Layout.Levels[0].Depth;
    public int MipLevels => Layout.Levels.Length;
    public Texture3DAsset(int width, int height, int depth, IReadOnlyList<float[]> mipLevels, TextureFilter filter = TextureFilter.Linear)
        => Layout = new(width, height, depth, true, mipLevels, filter);
}

internal sealed class ShaderGlslVolumeLayout
{
    internal readonly record struct Level(int Width, int Height, int Depth, int FirstRow);
    internal Level[] Levels { get; }
    internal int Rows { get; }
    internal bool IsVolume { get; }
    internal TextureFilter Filter { get; }
    internal bool RepeatX { get; init; }
    internal bool RepeatY { get; init; }
    internal bool RepeatZ { get; init; }
    private readonly float[][] values;

    internal ShaderGlslVolumeLayout(int width, int height, int depth, bool volume, IReadOnlyList<float[]> mipLevels, TextureFilter filter)
    {
        ArgumentNullException.ThrowIfNull(mipLevels);
        if (width is < 1 or > 512 || height is < 1 or > 512 || depth is < 1 or > 512 || !Enum.IsDefined(filter))
            throw new RenderContractException("GLSL_LAYERED_TEXTURE_SHAPE", "Use positive dimensions up to 512 and a nearest or linear filter.");
        int maximum = System.Numerics.BitOperations.Log2((uint)Math.Max(Math.Max(width, height), volume ? depth : 1)) + 1;
        if (mipLevels.Count < 1 || mipLevels.Count > maximum)
            throw new RenderContractException("GLSL_LAYERED_TEXTURE_MIPS", "Provide consecutive mip levels starting with level zero.");
        Filter = filter;
        IsVolume = volume;
        Levels = new Level[mipLevels.Count];
        values = new float[mipLevels.Count][];
        int row = 0;
        for (int index = 0; index < Levels.Length; index++)
        {
            int levelWidth = Math.Max(1, width >> index), levelHeight = Math.Max(1, height >> index);
            int levelDepth = volume ? Math.Max(1, depth >> index) : depth;
            if (mipLevels[index] is not { } pixels || pixels.LongLength != 4L * levelWidth * levelHeight * levelDepth || pixels.Any(pixel => !float.IsFinite(pixel)))
                throw new RenderContractException("GLSL_LAYERED_TEXTURE_DATA", $"Mip {index} must contain finite RGBA32F texels in x, y, then layer/slice order.");
            Levels[index] = new(levelWidth, levelHeight, levelDepth, row);
            row = checked(row + levelHeight * levelDepth);
        }
        if (16L * width * row > 128L * 1024 * 1024)
            throw new RenderContractException("GLSL_LAYERED_TEXTURE_BYTES", "One packed layered asset can use at most 128 MiB before its render profile budget.");
        for (int index = 0; index < Levels.Length; index++) values[index] = mipLevels[index].ToArray();
        Rows = row;
    }

    internal float[] Pack()
    {
        int stride = Levels[0].Width * 4;
        var result = new float[checked(Rows * stride)];
        for (int index = 0; index < Levels.Length; index++)
        {
            var level = Levels[index];
            int rowSize = level.Width * 4;
            for (int row = 0; row < level.Height * level.Depth; row++)
                values[index].AsSpan(row * rowSize, rowSize).CopyTo(result.AsSpan((row + level.FirstRow) * stride));
        }
        return result;
    }
}
