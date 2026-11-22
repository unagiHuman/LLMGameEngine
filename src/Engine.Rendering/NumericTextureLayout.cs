namespace Engine.Rendering;

internal readonly record struct NumericTextureLayout(bool HalfFloat, TextureMipFilter MipFilter)
{
    internal bool IsExtended => HalfFloat || MipFilter != TextureMipFilter.None;
}
