namespace Engine.Assets;

/// <summary>Explicit authoring decision after Measure/Fit. When Fits is false, Options is the minimum-font
/// attempt and must not be cooked as if it fitted. Required dimensions keep that wrapping width;
/// SuggestedCanvasOptions is non-null only after remeasurement proves it fits within the selected canvas budget.
/// Adopting a suggested canvas is the caller's decision; this API never clips or changes the target.</summary>
public sealed record TextFitAdvice(bool Fits, TextCookOptions Options, TextMeasurement Measurement,
    int RequiredCanvasWidth, int RequiredCanvasHeight, TextCookOptions? SuggestedCanvasOptions,
    string? Code, string? Message);

public static unsafe partial class WindowsTextRasterizer
{
    /// <summary>Use the production Measure/Fit path, then report the canvas needed at the minimum font.
    /// Invalid options/font/native failures still throw their existing diagnostics. No texture is created.</summary>
    public static TextFitAdvice FitWithCanvasAdvice(string text, TextCookOptions options, float minimumFontSize = 1)
    {
        try
        {
            var fitted = Fit(text, options, minimumFontSize);
            var measurement = Measure(text, fitted);
            return new(true, fitted, measurement, fitted.Width, fitted.Height, null, null, null);
        }
        catch (TextAssetException e) when (e.Code == "TEXT_LAYOUT_OVERFLOW")
        {
            var minimum = options with { FontSize = minimumFontSize };
            var measurement = Measure(text, minimum);
            int width = Math.Max(options.Width, measurement.RequiredWidth);
            int height = Math.Max(options.Height, measurement.RequiredHeight);
            TextCookOptions? suggestion = null;
            if (width <= options.CanvasLimit && height <= options.CanvasLimit &&
                (options.DeviceBudget is null || (long)width * height * 4 <= options.DeviceBudget.InputBytes))
            {
                var proposed = minimum with { Width = width, Height = height };
                if (Measure(text, proposed).Fits) suggestion = proposed;
            }
            return new(false, minimum, measurement, width, height, suggestion, e.Code,
                e.Message + $" Required canvas at this wrapping width: {width}x{height}; maximum={options.CanvasLimit} per axis. "
                + (suggestion is null ? "Shorten/reflow text or review padding and measure again; no supported canvas suggestion was certified."
                    : "Explicitly enlarge the UI region/canvas using SuggestedCanvasOptions, then Cook; keep the label inside the target viewport."));
        }
    }
}
