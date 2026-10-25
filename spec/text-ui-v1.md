# 日本語Text Cookと画像UI — v1

2026-10-19。[49カテゴリの目標](../plans/instant-game-capability-roadmap.md)のP0-04／10／11に対する限定対応。[実検証と残務](../plans/instant-game-text-progress.md)。

## 公開APIと所有

`Engine.Assets.WindowsTextRasterizer.Cook(string, TextCookOptions)`はWindowsのsystem font familyからparagraphをshape／rasterizeする。日本語、正しいUTF-16 surrogate pair、結合文字、Font fallback、改行、折返し、文字サイズ、weight／style、LTR／RTL、配置をDirectWriteへ渡す。存在しないfamily、不正文字列、容量、既定の描画範囲超過は診断で拒否する。`AllowClipping=true`の場合だけ範囲超過を許し、`Metrics.Clipped`へ記録する。

戻り値の`TextAsset`は元Text、Options、Layout／Line metrics、Providerと通常の`Texture2DAsset`を所有する。白RGB＋grayscale alpha、Data色空間、Linear／Clamp、mipなし。ClearTypeのRGB成分をUIへ持ち込まない。native font／glyph analysis参照をAssetへ残さず、同期Cook終了時に解放する。`NativeObservation()`は取得／解放／生存数の診断用である。

```csharp
var text = WindowsTextRasterizer.Cook("日本語HUD\nScore 10",
    new TextCookOptions(FontSize: 32, Width: 512, Height: 128));
text.Save("hud.texta");
var portable = TextAsset.Load("hud.texta");
var overlay = new UiCanvas(1920, 1080)
    .AddPanel(new UiBounds(20, 20, 550, 160), new(0.02f, 0.03f, 0.05f, 0.9f))
    .AddImage(portable.Texture, new UiBounds(32, 32, 512, 128))
    .Build();
// ForwardShaderPaths.OverlayShadersにUI用vertex／fragment SPIR-Vを明示する。
presenter.Present(frame with { Overlay = overlay });
```

文字数上限は16,384 UTF-16単位、FontSizeは1〜256px、extentは各1〜1024、paddingは0〜128かつ内側の有効範囲を残す。family128文字、locale85文字。これらは単一formatのparagraphで、glyph単位の公開atlasではない。

## 保存契約

`TextAsset.ToBytes／FromBytes／Save／Load`は`TEXTA001`を使用する。little-endian数値、strict UTF-8、options／metrics／line情報と1pixel 1byte coverage、末尾SHA-256。最大2MiB。hash、版、bool／enum、文字列、有限metrics、行のUTF-16長、extentとcoverage長を検証する。読み戻しはDirectWriteを呼ばず、保存済みcoverageを復元する。

Cook結果はインストール済みfontとfallback、Windowsの実装に依存する。同一入力を異なる機械でCookして同byteになる保証はない。Cook済みAssetの読み戻しでは再shapeしない。font fileの配布権はこの形式からは決定しない。

## UIの描画契約

`UiCanvas`は仮想pixel座標の`AddPanel／AddImage`を受け、`Build()`でowned・不変の`UiLayer`を作る。追加順に重ねる。viewportと任意clipをCPUで交差させ、UVも同時に切る。画像のalphaとlinear tintを使用し、frame当たり512quad／32種類texture、canvas extent各1〜32768。0alpha／範囲外は描画を生成しない。

`ForwardFrameInput.Overlay`および`ForwardPreviewFrameInput.Overlay`で接続する。Vulkanは明示`UiOverlayShaderPaths`がある時だけUI native資源を生成する。未指定で非空UIを要求すると`UI_OVERLAY_SHADERS_REQUIRED`。旧矩形UI経路は維持する。

UIはsceneとtone／bloom等の色処理の後、SRGB viewを介してlinear lightでalpha blendする。world depth／object IDは変更しない。独立したimported-image RenderGraphでcolorのread/writeを宣言し、`UiObservation()`で別に診断する。旧scene timestampのGPU時間にはUIを含めない。Capture時はUI後のcolor planeを最終readbackへ反映する。通常のshared GPU PresentにCPU画像転送を追加しない。

textureはcontent hashで共有し、完了済みFenceの後に次frameから不要なtextureを回収する。32種類の制約はframe当たりであり、Score更新36回の累積を拒否しない。空UI後のcacheは次の非空UIまたはDisposeまで上限内で保持する。

確認済みはWindows CoreCLR／NativeAOTの同期Forward shared PresentとCapture、CoreCLRのHDR／tone／bloom＋shared publication。複数frame in flightの非空UIは`UI_OVERLAY_SYNCHRONOUS_FRAME_REQUIRED`で明示拒否する。Deferred出力への接続コードはあるが、この工程の専用検証はしていない。

## 継続範囲と資料

Button／Focus／AnchorとUI hitは[共通UI](ui-widgets-v1.md)、paragraph cacheとtyped共通AssetCacheは[Text cache](text-cache-v1.md)、Source不要の配布は[scene-ui SDK](scene-ui-sdk-v1.md)へ接続した。text edit／IME、rich text、private TTF／OTF file、color font、glyph atlas、Font自動更新、Web描画とcooker、Hot Reloadと他種別の共通cache統合は残る。

DirectWriteのnative契約はMicrosoftの[DrawGlyphRun](https://learn.microsoft.com/en-us/windows/win32/api/dwrite/nf-dwrite-idwritetextrenderer-drawglyphrun)、[Factory2 glyph analysis](https://learn.microsoft.com/en-us/windows/win32/api/dwrite_2/nf-dwrite_2-idwritefactory2-createglyphrunanalysis)、[alpha texture](https://learn.microsoft.com/en-us/windows/win32/api/dwrite/nf-dwrite-idwriteglyphrunanalysis-createalphatexture)と固定Windows SDK headerを照合した。
