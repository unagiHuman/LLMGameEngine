using System.Collections.ObjectModel;
using Engine.Rendering;

namespace Engine.Assets;

public sealed class TextAssetException(string code) : Exception(code) { public string Code { get; } = code; }
public enum TextAlignment { Leading, Trailing, Center }
public enum TextDirection { LeftToRight, RightToLeft }
public enum TextFontStyle { Normal, Oblique, Italic }
/// <summary>Pixel-sized, single-format text. Width/Height include Padding and bound the cooked coverage texture.</summary>
public sealed record TextCookOptions(string FontFamily = "Yu Gothic UI", float FontSize = 32, int Width = 512, int Height = 128,
    int Padding = 4, bool Wrap = true, TextAlignment Alignment = TextAlignment.Leading,
    TextDirection Direction = TextDirection.LeftToRight, int Weight = 400, TextFontStyle Style = TextFontStyle.Normal,
    string Locale = "ja-jp", bool AllowClipping = false)
{
    internal void Validate()
    {
        if (!TextAsset.ValidString(FontFamily, 128, false) || !TextAsset.ValidString(Locale, 85, false)
            || !float.IsFinite(FontSize) || FontSize is < 1 or > 256 || Width is < 1 or > 1024 || Height is < 1 or > 1024
            || Padding < 0 || Padding > 128 || 2 * Padding >= Width || 2 * Padding >= Height || Weight is < 100 or > 900
            || !Enum.IsDefined(Alignment) || !Enum.IsDefined(Direction) || !Enum.IsDefined(Style)) throw new TextAssetException("TEXT_OPTIONS");
    }
}
public sealed record TextLineMetrics(int Utf16Length, int TrailingWhitespaceLength, int NewlineLength, float Height, float Baseline);
public sealed record TextLayoutMetrics(float Width, float WidthIncludingTrailingWhitespace, float Height, int LineCount,
    int GlyphRuns, int Glyphs, bool Clipped);

/// <summary>Owned, grayscale-antialiased text coverage. Cook once, use its ordinary Texture2DAsset on any supporting render target.
/// Font shaping/rasterization belongs to the cooker; no native font handle is retained by this asset.</summary>
public sealed partial class TextAsset
{
    public string Text { get; }
    public TextCookOptions Options { get; }
    public TextLayoutMetrics Metrics { get; }
    public ReadOnlyCollection<TextLineMetrics> Lines { get; }
    public Texture2DAsset Texture { get; }
    public string Provider { get; }
    internal TextAsset(string text, TextCookOptions options, TextLayoutMetrics metrics, TextLineMetrics[] lines, byte[] coverage, string provider)
    {
        Text = text; Options = options; Metrics = metrics; Lines = Array.AsReadOnly((TextLineMetrics[])lines.Clone()); Provider = provider;
        byte[] rgba = new byte[checked(options.Width * options.Height * 4)];
        if (coverage.Length != rgba.Length / 4) throw new TextAssetException("TEXT_COVERAGE");
        for (int p = 0; p < coverage.Length; p++) { rgba[4 * p] = rgba[4 * p + 1] = rgba[4 * p + 2] = 255; rgba[4 * p + 3] = coverage[p]; }
        Texture = new(options.Width, options.Height, rgba, TextureColorSpace.Data, TextureFilter.Linear, TextureAddress.Clamp);
    }
    internal static bool ValidString(string? text, int maximum, bool layout)
    {
        if (text is null || text.Length > maximum || !layout && string.IsNullOrWhiteSpace(text)) return false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsControl(c) && !(layout && c is '\r' or '\n' or '\t')) return false;
            if (char.IsHighSurrogate(c)) { if (++i == text.Length || !char.IsLowSurrogate(text[i])) return false; }
            else if (char.IsLowSurrogate(c)) return false;
        }
        return true;
    }
}
