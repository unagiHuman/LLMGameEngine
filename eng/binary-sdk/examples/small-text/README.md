# Text for small Capture and Window

Copy Program.cs and ../state-checkpoint/StateCheckpoint.cs into a generated scene-window game, replacing its existing Program.cs. Use the pinned SDK build-game.ps1. Run with SDK shaders and a new output directory; append --capture for a 256x256 offscreen image, or use run-game.ps1 -Smoke for a bounded Window check. Both modes read the same generic state and create text for their actual output pixels. Shader paths include the distributed UI overlay pair.

Measure first, then FitWithCanvasAdvice. Fits=true supplies explicit fitted Options. Fits=false reports required canvas dimensions at minimumFontSize and the original wrapping width; SuggestedCanvasOptions is non-null only if remeasurement fits within 1024px. Adopt it explicitly only if it also fits your UI region/viewport. If unavailable, shorten/reflow the label or review padding and repeat Measure. No automatic resize, clipping or limit increase occurs. Existing Fit still throws TEXT_LAYOUT_OVERFLOW with required dimensions.

The example uses a 224x72 label at 256x256 and a 640x96 label at 1920x1080, with separate minimum readable fonts. It cooks once for each target size and places native texture pixels directly. It does not shrink a Window screenshot to claim that text is readable in Capture. Native RGBA files and extent.txt record the output. Text rendering depends on the installed Windows font.

If the suggested canvas cannot be adopted, the example throws TextAssetException(advice). The complete Message and the original Advice (including RequiredCanvasWidth/Height) remain available; keep them when reporting failure.
