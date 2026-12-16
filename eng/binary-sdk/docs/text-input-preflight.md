# Text and input authoring preflight

TextCookOptions.MaximumCanvasDimension is 1024 pixels per axis, including Padding. Call options.Validate() before any native text/layout/texture is created. Then Measure the actual string; if it does not fit, explicitly Fit (which returns adjusted options), and only then Cook. Fit cannot repair a 1025px canvas or invalid padding, and cannot fit below its minimumFontSize. Use `WindowsTextRasterizer.FitWithCanvasAdvice` for a structured result: Fits=false includes RequiredCanvasWidth/Height at the minimum font, and SuggestedCanvasOptions only after a supported canvas was remeasured successfully. Explicitly adopt it after checking your UI region/viewport, or shorten/reflow and remeasure. If your game cannot adopt it, throw new TextAssetException(advice): it retains the complete Message and the original structured Advice, including required canvas dimensions. Do not replace it with a shorter custom error. [Small Capture and Window example](../examples/small-text/README.md) cooks text for both output sizes without implicit clipping. Wrap controls line wrapping; no automatic clipping is enabled.

```csharp
var options = new TextCookOptions(FontSize: 32, Width: 512, Height: 128);
options.Validate();
var measurement = WindowsTextRasterizer.Measure(label, options);
if (!measurement.Fits)
    options = WindowsTextRasterizer.Fit(label, options, minimumFontSize: 12);
var text = WindowsTextRasterizer.Cook(label, options);
var ui = new UiDocument();
var image = ui.AddImage("label", UiRectTransform.Fixed(0, 0, 512, 128), text.Texture);
UiLayoutFrame layout = ui.Layout(512, 128);
UiLayer layer = layout.Draw(new UiInteraction());
// Later: ui.SetImage(image, updatedText.Texture); ui.SetTransform(image, rect);
```

UiDocument has AddPanel/AddImage/AddButton, SetImage/SetTransform/SetVisible/SetEnabled/Remove and Layout; it has no text-node or string-label setter. Text is a Texture2DAsset. Use `find-api.ps1 -Type Engine.Gameplay.Scene.UiDocument` for actual member signatures and optional defaults. Keep the native text canvas size when placing the image if native text pixels are desired.

```csharp
int proposedCount = bindings.Count;
InputActionMap.ValidateBindingCount(proposedCount); // before construction
var actions = new InputActionMap(bindings); // validates every binding as well
int count = actions.BindingCount, available = actions.RemainingBindingCapacity;
```

InputActionMap.MaximumBindings remains 256 total bindings, minimum 1. ACTION_BINDINGS_LIMIT includes currentCount/minimum/maximum; count means the proposed full array, not action names. No clipping or capacity increase occurs. Count preflight does not replace individual binding validation or action-mode conflict checks.

```csharp
UiCanvas.ValidateCapacity(proposedQuads, proposedDistinctTextures);
var canvas = new UiCanvas(width, height);
int? quadsAvailable = canvas.RemainingQuadCapacity, texturesAvailable = canvas.RemainingTextureCapacity;
```

The standard canvas accepts 512 quads. Texture capacity depends on device resources and the active renderer budget, so `RemainingTextureCapacity` is always null. Pass the renderer's `RenderBudgetPolicy` to `new UiCanvas(width, height, policy)`, `new UiDocument(policy)` or `layout.Draw(interaction, policy)` for input validation during drawing. Allow 192 bytes per visible quad plus the logical bytes of each distinct texture once per layer. An explicit policy also replaces the quad count limit.

The default `TextAssetCache.GetOrCook` uses `Fit` on layout overflow and retains the original canvas. Read the effective font size from `asset.Options.FontSize`. Use `new TextAssetCache(cooker: WindowsTextRasterizer.Cook)` to reject overflow at the requested font size.
