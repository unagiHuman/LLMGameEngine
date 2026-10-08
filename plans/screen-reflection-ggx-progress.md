# Roughness対応GGX反射filterの進捗

2026-10-06。ユーザーの「では次の作業をお願いします」に従い、[影付き照明出力・一括Reload・guide容量](surface-lighting-residual-progress.md)の次として実装。[公開C#・数値・保存契約](../spec/screen-reflection-ggx-v1.md)。Windows CoreCLRの主要経路を確認した。

## 実装

- `ReflectionSignalFilter.GgxSample`は実View方向、N、roughnessから型付きGGX方向とFresnel-free Smith重みを返す。`Ggx`は既存SSR hitの局所平面へ8／16方向を投影し、Scene HDRを取得する。新たなray marchは追加しない。
- `ScreenReflectionOptions.Filter=Ggx`で公開recipeへ接続。既定Bilateral、共有hit、所有Resource、候補検査、保存を維持する。固定Pass列／Sample専用Shader分岐を追加しない。Temporal=falseでは不要なhit-source Pass／Bufferを省く。
- 正規化したsource normal cosine、exact source ID、予測／Depth再構築位置、画面外／pixel半径を検査。拒否tapをconfidence分母から除かず、作者のProbe fallbackへ残す。smoothはrawを保持、current miss／confidence0はzero。
- `ScreenReflectionCompositionPlan.WithGgxSettings`で値のfinite／範囲を先に検査し、公開filtered Passへ一度の値更新を渡す。Cook／native新規確保なし。sample数／方式は通常候補交換で変更する。
- IR／Binding ABI／Color Plan15は維持。Catalog v34、21契約、32,724bytes／各8KiB未満。DPV512KiB、numeric Storage256MiB、専用Deferred256MiBを拡大しない。CLI `render probe ssr-ggx`、Catalog、Pass Inspectから取得できる。

## 主要確認

[API／Catalog](../artifacts/screen-reflection-ggx/api-core-v4.json)は52確認passed。8／16 sampleの公開IRは各453／853 nodes、27 native functionsで既存4096／32上限内。JSON roundtripとColor lowering、sample domain拒否、独立CPUの角度support／重みを確認した。対象Buildは警告0／エラー0。

[GPU report](../artifacts/screen-reflection-ggx/gpu-core-v4/report.json)は27確認passed（上記機能のCPU7を含む）。RTX 4070 Laptop／Windows x64／CoreCLR、縞を持つ同ObjectのRoom、mixed metal／dielectric・Emission・保存済み単一Diffuse／GGX Probe、256×144／Camera0のroughness .02と.4、追加Camera1移動を使用した。Sceneの粗さは公開Surface Shaderに宣言し、ForwardMaterialの下限を維持する。donorは凍結SPBで、現在SceneからのBake証明を再付与していない。

- .02の有効floor hit7,684はraw RGBAと完全一致。.4は同じ7,684 hit中7,641でRGBが変化、6,409でconfidence低下。各条件の2,696 miss／confidence0はzero。roughnessによる広がりと未解決寄与を分けた機能確認であり、全画素の物理GGX誤差評価ではない。
- 入射HDR／confidenceの有限性・範囲、confidence非増加、Base＋responseを一度掛けたGGXとProbeの明示合成を確認。合成の独立式との差最大2.3841858e-7。
- 公開GgxSampleの4 Direction／Weight（roughness .1／.4／1）とCPU double計算との差最大7.9543179e-6（許容2e-5）。8 sample gatherを実GPU確認し、16 sample gatherは今回IR生成／loweringまで。全source境界／曲面／grazing品質と16sampleの費用は後続。
- 半径値更新はno-Cook／native新規確保0、不正0／NaNは旧状態を変更せず拒否。明示Buffer budget不足の候補は旧Renderer／Revision／RGBAを保持。owned cold RGBA一致、Camera移動でguide／画面が更新され、Cook／新規native確保なし。
- 通常Draw画像readback／CPU画像転送0。正常5 Renderer合計Created=Destroyed=1,478、live0／allocation0。失敗候補・cold・1080pを含む回収を確認した。

[画像](../artifacts/screen-reflection-ggx/gpu-core-v4/ggx-r0.40.png)、[同粗さraw](../artifacts/screen-reflection-ggx/gpu-core-v4/raw-r0.40.png)、[Camera1](../artifacts/screen-reflection-ggx/gpu-core-v4/ggx-camera1.png)。SSRのhit先にある縞のgatherであり、異なるObjectを混ぜた単純blurを品質改善として数えない。縞、薄面、隠れ面、normal mapを含む一般映像品質は未認証。

## 1080pと費用

[計測原本](../artifacts/screen-reflection-ggx/gpu-core-v4/summary.json)、[実GPU画像](../artifacts/screen-reflection-ggx/gpu-core-v4/1080p.png)。smallで保存した[display.dpv](../artifacts/screen-reflection-ggx/gpu-core-v4/display.dpv)を既存`CreateGpuPresentationRenderer`へ復元し、1920×1080で実Draw／要求Captureを実行した。主照明＋base／specular／responseの3出力、direct GBufferImage、Projected32／refine4、GGX8、Probe fallback、Bloom／Tone／FXAA、Temporal=false。

|項目|値と範囲|
|---|---|
|専用Deferred論理|248,864,176bytes = 237.34MiB／既存256MiB内|
|numeric Buffer論理|99,532,800bytes = 94.92MiB、guide／identity／hitsの3枚／明示128MiB内|
|全native allocation peak|614,855,680bytes = 586.37MiB、Post・要求診断等を含む。専用Deferred予算と区別|
|通常Draw wall|2warm＋4frame、中央値18.37705ms、17.0466〜21.0906ms|
|warm後要求CaptureのGGX GPU|1sample 1.737728ms、`user-ggx-filtered` Query|
|同CaptureのSSR Trace GPU|11.230208ms、`user-ggx-hits` Query、主な費用|
|同CaptureのPost GPU合計|16.667008ms、readbackを含む／source GPUを除外|
|ownedサイズ|ggx.dpv467,520bytes、display.dpv454,704bytes／512KiB内|
|通常画像転送|0|

品質条件・Scene・trace step数が異なる前工程の9.50msと、方式だけの高速化／悪化比較はしない。GGX8 filterの費用は実Queryで観測したが、旧Bilateralとの同条件速度比較、normal全GPU、実Present、長期60FPSは未測定。この代表Draw中央値は16.67msを超え、60FPS達成とはしない。GGXはopt-inのまま。summaryのviewsは先に.02、次に.4で、floatのroughness欄を既存metric writerが省略したためscope／check名／fixtureの対応で読む。

## 原本と入口

- build-core-v2は新CLI local変数名が既存の外側と衝突してfailed。入口の変数名だけを修正した。許容値やRenderer契約は変えていない。
- gpu-core-v3は試験ForwardMaterial.Roughness=.02が既存下限.045で拒否された。初期owner76／76・live0で回収。fixtureを公開Surface Shaderの`ggxRoughness`へ修正し、ForwardMaterial下限は維持した。失敗原本を保持し、core-v4の結果と区別する。

```powershell
./eng/engine.ps1 render shader catalog --id screen-space.effects
./eng/engine.ps1 render probe ssr-ggx --probe <saved.spb> --output <new-directory> --shaders <fixed-directory>
```

最小実行例は[ScreenReflectionGgxChecks.cs](../src/Engine.Rendering.PipelineProbe/ScreenReflectionGgxChecks.cs)。代表GPUは同じentryをbuilt DLLから実行した。wrapperはPowerShell parse／routingを確認した。正式保存点／全依存snapshotの認証とは区別する。

次は反射点のMotion／材質・照明変更とTemporalの履歴拒否を補い、その後に予算付きProbe／動的GIへ進む。GGXの曲面／normal map／grazing・画面端品質、16sample費用、SSR Traceの1080p費用、GGX＋Temporalの代表GPU比較、Console UI／watcher、他Target／NativeAOT／SDK／LLM制作評価／全旧回帰／CI／正式保存点は別工程。2 Probe完全保存容量の延期を維持する。主要確認が通ったため、この工程の通常検証は終了する。
