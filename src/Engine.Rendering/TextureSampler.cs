namespace Engine.Rendering;

public enum TextureMipFilter { None, Nearest, Linear }
public enum TextureWrap { Clamp, Repeat, MirroredRepeat }

/// <summary>Independent normalized 2D minification, magnification, mip and U/V wrapping.</summary>
public readonly record struct TextureSampler(TextureFilter MinFilter, TextureFilter MagFilter, TextureMipFilter MipFilter,
    TextureWrap WrapU = TextureWrap.Clamp, TextureWrap WrapV = TextureWrap.Clamp)
{
    public const int MaximumAnisotropy = 16;
    private readonly int anisotropyMinusOne;
    /// <summary>Maximum ratio of the sampled footprint axes. Set to one for isotropic filtering.</summary>
    public int Anisotropy
    {
        get => unchecked(anisotropyMinusOne + 1);
        init => anisotropyMinusOne = unchecked(value - 1);
    }

    public void Validate()
    {
        if (!Enum.IsDefined(MinFilter) || !Enum.IsDefined(MagFilter) || !Enum.IsDefined(MipFilter)
            || !Enum.IsDefined(WrapU) || !Enum.IsDefined(WrapV)) throw new RenderContractException("TEXTURE_SAMPLER");
        if (Anisotropy is < 1 or > MaximumAnisotropy)
            throw new RenderContractException("TEXTURE_ANISOTROPY_RANGE", $"Requested anisotropy {Anisotropy}. The sampler accepts 1 through {MaximumAnisotropy}.");
    }
    public static TextureSampler Legacy(TextureFilter filter, TextureAddress address, bool generateMips)
    {
        if (!Enum.IsDefined(filter) || !Enum.IsDefined(address)) throw new RenderContractException("TEXTURE_SHAPE");
        return new(filter, filter, !generateMips ? TextureMipFilter.None : filter == TextureFilter.Linear ? TextureMipFilter.Linear : TextureMipFilter.Nearest,
            (TextureWrap)address, (TextureWrap)address);
    }
    public bool TryGetLegacy(out TextureFilter filter, out TextureAddress address)
    {
        filter = MinFilter; address = WrapU == TextureWrap.Repeat ? TextureAddress.Repeat : TextureAddress.Clamp;
        return Anisotropy == 1 && HasLegacyFiltering;
    }
    internal bool HasLegacyFiltering => MinFilter == MagFilter
        && (MipFilter == TextureMipFilter.None || MipFilter == (MinFilter == TextureFilter.Linear ? TextureMipFilter.Linear : TextureMipFilter.Nearest))
        && WrapU == WrapV && WrapU is TextureWrap.Clamp or TextureWrap.Repeat;
    // Preserve 0/1 for the old shader ABI. Extended states fit exactly in float32 uniform lanes.
    public int FilterCode => Anisotropy == 1 && MinFilter == MagFilter && (MipFilter == TextureMipFilter.None || MipFilter == (MinFilter == TextureFilter.Linear ? TextureMipFilter.Linear : TextureMipFilter.Nearest))
        ? (int)MinFilter : 2 + (int)MinFilter + 2 * (int)MagFilter + 4 * (int)MipFilter;
    public int AddressCode => WrapU == WrapV && WrapU is TextureWrap.Clamp or TextureWrap.Repeat ? (int)WrapU : 2 + (int)WrapU + 3 * (int)WrapV;
    public bool UsesLinear => MinFilter == TextureFilter.Linear || MagFilter == TextureFilter.Linear || MipFilter == TextureMipFilter.Linear;
}
