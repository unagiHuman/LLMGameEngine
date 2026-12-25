using System.Collections.ObjectModel;
using Engine.Rendering;

namespace Engine.Assets;

public sealed class TextAssetException : Exception
{
    public string Code { get; }
    /// <summary>Original minimum-font advice, including required dimensions and any certified canvas suggestion.</summary>
    public TextFitAdvice? Advice { get; }
    /// <summary>Preserve the complete diagnostic and structured advice when the caller cannot adopt its canvas.</summary>
    public TextAssetException(TextFitAdvice advice) : base(advice?.Message)
    {
        ArgumentNullException.ThrowIfNull(advice);
        if (advice.Fits) throw new ArgumentException("Expected failed text advice.", nameof(advice));
        Code = advice.Code ?? "TEXT_LAYOUT_OVERFLOW";
        Advice = advice;
    }
    public TextAssetException(string code) : this(code, null) { }
    public TextAssetException(string code, string? detail) : base(detail is null ? code : code + ": " + detail) { Code = code; }
}
public enum TextAlignment { Leading, Trailing, Center }
public enum TextDirection { LeftToRight, RightToLeft }
public enum TextFontStyle { Normal, Oblique, Italic }
/// <summary>Pixel-sized, single-format text. Width/Height include Padding and bound the cooked coverage texture.</summary>
public sealed record TextCookOptions(string FontFamily = "Yu Gothic UI", float FontSize = 32, int Width = 512, int Height = 128,
    int Padding = 4, bool Wrap = true, TextAlignment Alignment = TextAlignment.Leading,
    TextDirection Direction = TextDirection.LeftToRight, int Weight = 400, TextFontStyle Style = TextFontStyle.Normal,
    string Locale = "ja-jp", bool AllowClipping = false)
{
    public const int MaximumCanvasDimension = 1024;
    public const int MaximumBudgetedCanvasDimension = ImageAsset.MaximumBudgetedDimension;
    /// <summary>Opt into larger raster coverage. The explicit policy is supplied again when loading a large asset.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RenderBudgetPolicy? DeviceBudget { get; init; }
    /// <summary>Pixels added after each character (CSS letter-spacing). Not saved with a cooked asset.</summary>
    internal float CharacterSpacing { get; init; }
    internal int CanvasLimit => DeviceBudget is null ? MaximumCanvasDimension : MaximumBudgetedCanvasDimension;
    /// <summary>Validate canvas/font/padding options before Measure/Fit/Cook, with no native layout or texture allocation.
    /// The default canvas limit is 1024 pixels per axis. A device budget permits up to 4096.</summary>
    public void Validate()
    {
        static void Require<T>(bool valid, string field, T value, string allowed, bool hasAdvice = false)
        {
            if (!valid) throw new TextAssetException("TEXT_OPTIONS", $"{field}={(object?)value ?? "null"}; allowed={allowed}"
                + (hasAdvice ? "" : $". Set {field} to an allowed value before measuring or cooking text."));
        }
        Require(TextAsset.ValidString(FontFamily, 128, false), nameof(FontFamily), FontFamily, "nonblank valid UTF-16, length 1..128");
        Require(TextAsset.ValidString(Locale, 85, false), nameof(Locale), Locale, "nonblank valid UTF-16, length 1..85");
        Require(float.IsFinite(FontSize) && FontSize is >= 1 and <= 256, nameof(FontSize), FontSize, "finite 1..256 pixels");
        if (Width < 1 || Width > CanvasLimit || Height < 1 || Height > CanvasLimit)
        {
            string canvasAdvice = $"1..{CanvasLimit} pixels; use Wrap=true with width at most {CanvasLimit}, split text across textures, and check with Measure/Fit";
            Require(Width >= 1 && Width <= CanvasLimit, nameof(Width), Width, canvasAdvice, hasAdvice: true);
            Require(Height >= 1 && Height <= CanvasLimit, nameof(Height), Height, canvasAdvice, hasAdvice: true);
        }
        try { DeviceBudget?.ValidateInput((long)Width * Height * 4); }
        catch (RenderContractException error) { throw new TextAssetException(error.Code, error.Message); }
        if (Padding is < 0 or > 128 || 2 * Padding >= Width || 2 * Padding >= Height)
            Require(false, nameof(Padding), Padding, $"0..128; 2*Padding < Width={Width} and Height={Height}");
        Require(Weight is >= 100 and <= 900, nameof(Weight), Weight, "100..900");
        Require(Enum.IsDefined(Alignment), nameof(Alignment), Alignment, "Leading|Trailing|Center");
        Require(Enum.IsDefined(Direction), nameof(Direction), Direction, "LeftToRight|RightToLeft");
        Require(Enum.IsDefined(Style), nameof(Style), Style, "Normal|Oblique|Italic");
    }
}
/// <summary>DirectWrite measurement at the supplied canvas / wrapping width, including padding and glyph overhang.
/// Required dimensions describe the logical/ink extent including padding; Fits also checks overhang against each canvas edge.
/// Fonts and fallback match Cook on this machine; measuring retains no native font handles.</summary>
public sealed record TextMeasurement(int RequiredWidth, int RequiredHeight, int ProvidedWidth, int ProvidedHeight, int LineCount, bool Fits)
{
    public float LeftOverhang { get; init; }
    public float TopOverhang { get; init; }
    public float RightOverhang { get; init; }
    public float BottomOverhang { get; init; }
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
        Texture = new(options.Width, options.Height, rgba, TextureColorSpace.Data,
            TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false), options.DeviceBudget, takeOwnership: true);
    }
    internal static bool ValidString(string? text, int maximum, bool layout)
    {
        return text is not null && ValidString(text.AsSpan(), maximum, layout);
    }
    internal static bool ValidString(ReadOnlySpan<char> text, int maximum, bool layout)
    {
        if (text.Length > maximum || !layout && text.IsWhiteSpace()) return false;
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
