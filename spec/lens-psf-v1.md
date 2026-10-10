# 公開C#の有限Lens PSF畳込み v1

`LensPsfKernel`は最大64 taps、整数pixel offset各軸±32、offset重複無し、各RGB channelの非負weight合計1へ正規化したimmutable kernel。入力列をbounded snapshotにし、`Taps`はreadonly、`ContentSha256`はoffset／正規化weightのexact bytesを照合する。無効なshape／offset／weightは具体的に拒否する。欠けたchannelのweightを暗黙に補わない。

`LensPsfKernel.FromPupil(quality, settings)`は、8〜32²の有限regular polygon pupilのFraunhofer DFTから3波長の強度をCPUで求める。既定は4 blades、24² pupil、RGB650／550／450nm。`FrequencyPerPixel`は明示の制作設定で、焦点距離・pixel pitchを校正したcameraではない。Lowは3×3 core＋連続wingで25 taps／radius3、Balancedは5×5 core＋wingで49 taps／radius5、Highは57 taps／radius6。支持領域外を切った強度を各channelで再正規化する有限光学近似で、全連続PSF・多波長積分・レンズ収差・画面画像のFFT畳込みとは区別する。off-axisのPSF変化・offscreenの未描画光源は扱わない。

## 明示のimage response

`LensPsfAuthoring.Build(composer, id, input, kernel, options)`は公開Color／Shader APIから1 HDR Color Passを追加する。`Convolve`は同builderのlinear HDR resource、incoming Float4/LinearColor、UVとtexel Float2/Noneを受け取る。texelはsourceの1pixelに対応する必要がある。各source tapは`uv - offset * texel`、明示LOD0を読む。BuildはNearestで正確な1pixel samplingを宣言する。Sun projectionやScene種別へのBackend分岐はない。

全画面のbright radiance `B = max(HDR - Threshold, 0)`がPSF応答源。結果は `HDR - f*B + f*(PSF * B)`、alphaはincomingを保持する。`ScatteredFraction=f`は0〜1、Thresholdは有限非負RGB。閉じた支持域では明るい成分を再配分し、加算BloomのようにScene energyを増やさない。画面外sourceはzero、画面境界で失われたweightは再正規化しない。edge texelのclamp複製を寄与へ含めない。Depthは光源側HDRへ既に反映され、lens responseをreceiver側Depthで切らない。

全実sampleのRGBは有限0〜65504、alphaは0〜1。UV／texelも有限・正の範囲を検査する。画面外座標は安全な中心／clamp座標へ退避してからreadし、inside=falseで寄与をzeroにするが、実sampleの無効値はeagerに拒否する。fraction=0やzero weightによってinvalid sourceを隠さない。数値和は決定的なbalanced treeで括弧深度を抑える。public resource／expression owner、stageとsemantic、Native32／Resource8／Node4096、24Pass／4History、Graph96資源／48Pass・保存容量を維持する。新しいIR/schema/Capabilityは追加しない。

`Evaluate`は独立CPU full-source scatter oracle。source pixelから各offset先へfluxを配り、finite frame外へのfluxを失う。GPUのdestination gatherと異なる方向・順序で参照値を求め、alphaを保持する。

## Tidalの明示選択

通常制作では同じcomposerのScene／Temporal出力へ次の関数を接続する。`hdrColor`は同ownerのlinear HDR Colorで、返値を後段のTone出力へ接続する。Tidalの実例は[GlareRecipe](../assets/showcase/tidal-cove/GlareRecipe.cs)。Target側のoptional Bloomも使う場合は二重応答になるため、制作側で明示選択する。

```csharp
RenderColor AddLens(RenderAuthoringComposer graph, RenderColor hdrColor)
{
    var kernel = LensPsfKernel.FromPupil(LensPsfQuality.Low);
    return LensPsfAuthoring.Build(graph, "lens", hdrColor, kernel,
        new LensPsfOptions { Threshold = new Vector3(.65f), ScatteredFraction = .32f });
}
```

`RenderingAuthoringCatalog.Get("pipeline.color")`のPublicApi／制限から入口を探索できる。詳細制御には同じkernelを`Convolve`から公開Compute／Colorへ接続し、CPU診断には`Evaluate`を使う。独自kernelも同じ所有・数値・tap上限へ従う。

旧recipeは既定`TIDAL_LENS_MODE=Legacy`で元の9tap Bloom／Sun周辺応答を保つ。`Psf`は既存`tidal-lens`の1PassをPSFへ置換し、`TIDAL_LENS_QUALITY=Low/Balanced/High`を選ぶ。水面の各きらめき、灯り、可視太陽のすべてが同じHDR imageから応答源になる。通常のworld Historyやsource光学計算は変更しない。

tap数の追加による性能は実測が必要。100tap以上の広いfilterや完全image FFTは今回の実装範囲へ含めない。全Clearwater品質、一般camera、安定60FPS、他Targetの認証を主張しない。
