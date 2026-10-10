# 既知rayの投影Depth再利用と反射費用

2026-10-09、描画制作10.73。10.72に続くGPU高速化の候補として、反射rayの投影後に同じWorld位置をinverse VPで再構築する重複を減らす。ゲーム側の公開C#から選択し、旧world-step traceの方式・step数・donor検査を保つ。

## 実装と契約

[公開投影Depth契約](../spec/render-projected-view-depth-v1.md)の`RenderViewShader.ProjectWithDepth`／`ShaderViewDepthProjection`とCPUの`RenderViewInputs.ProjectWithDepth`を追加。同じ投影からUV／device depth／linear ViewDepth／Validを返す。finiteな画面外位置は全出力0、非有限World入力はCPU拒否／GPU sticky検査とし、後段で隠して成功扱いしない。

使用するShaderだけIR25と`projected-view-depth-v1`を宣言する。When／finite literal proof／outlined検査／ComputePair／条件付きsamplingを維持し、新しいBinding・Uniform成分・Resource・Pass・Historyを追加しない。旧操作だけのcanonical JSON／生成Shaderを維持する。Catalog v71／Plan26、既存予算・保存上限を維持する。

`WaterSceneReflectionOptions.ReuseProjectedViewDepth`は既定falseの明示選択。Tidal Coveはtrueを選ぶ。16 march／4 refinement／start／fineの22箇所でray側のinverse復元を省き、donorの21箇所とreceiver復元を残す。texel中心のdonor位置、self exclusion、depth crossing、厚さとroughness、fallbackは維持する。float32の演算順による命中境界差はあり得るため、bits一致を仮定しない。

## 確認と計測

RTX4070 Laptop／Windows CoreCLR、新しい同一Live Productで旧10.72の凍結Sourceと新Sourceを順に実行。Shallows／Time6／Balanced可視16・反射8、各120共有Present、warm seq20〜120の101点。producer1920×1080／consumer1440×810 scaled、GPU queryありの短期比較である。

|項目|旧inverse復元|投影Depth再利用|
|---|---:|---:|
|全GPU中央値|20.773120ms|19.331808ms|
|全GPU p95|22.170336ms|19.984800ms|
|全GPU最大|23.862496ms|21.236224ms|
|反射中央値|6.187008ms|4.776960ms|
|host Draw中央値|24.2966ms|22.2953ms|
|host Draw p95|26.7766ms|24.5893ms|
|host Draw最大|28.4390ms|29.0405ms|
|producer native peak|873,812,896bytes|同左|

全GPU中央値は約6.94%、反射は約22.79%減。前工程の約12%へ足した改善率ではない。解像度・step・24Pass／4Historyと確保量を保つ。固定PNGの1920×1080 RGBAは完全一致。ただし一般の交差境界までbits一致を約束しない。GPU確認の独立oracle最大差は3.8147e-6、旧inverse経路との差は最大.0007401 World単位だった。

通常画像readback／CPU画像転送0、終了時producer807／807・live／allocation0。最終BeachはFixedTimeなし・animationStep1/60・120Present／Camera119変更／parameter480更新、4History世代1・frame121。producer807／807、consumer25／25、discovery76／76、export／NT9／9・outstanding0を確認。host Draw最大は悪化したため、ばらつきの全面改善とはしない。

Live Build警告0／error0。runtime CPU29、小さいCPU／GPU131、旧API10構成の比較84確認passed。旧canonical／Generate／Wrap／SourceMap／Manifestを前10.72製品とSHAで直接比較して一致。Catalog v71／Plan26は全7Target込み32,003bytesで既存32KiB内。IR25の保存・Cube共存・型／所有／Stage／Capability／When scope拒否、動的overflowの候補拒否と旧Revision・tensor・画面保持、5owner500／500・live／allocation0を確認した。

原本は`artifacts/projected-ray-depth/`、比較は`optimized-profile-comparison.json`、再現・Source／Product・失敗原本は[completion.json](../artifacts/projected-ray-depth/completion.json)へ記録する。途中の失敗は小fixtureのFloat2.Dot、Native登録名、Stage診断名、ComputeのWorld Uniform指定、nested Build出力の既定glob。fixtureを公開契約と明示Compile／Referenceへ修正し、productionの閾値を緩めず再確認した。誤って旧DLLを参照した途中legacy結果は新製品の証拠に使わず、最終DLL hashを照合した。全旧回帰／全GPU suiteは実行しない。

High可視Cloud32／反射16も4Present・24Pass／4Historyで成功、producer803／803・consumer25／25・通常転送0・回収を確認。長期性能や一般画質の認証ではない。最終ゲームSourceは10cs＋6manifestで、凍結した10.72から変更したfileはPipeline.csのopt-inだけ。Engine Source receiptは現在の統合overlayであり、純main／全依存snapshot／全Targetの検証とはしない。

## 残務

60FPSの16.67ms予算にはまだ届かない。反射が最大の個別Color／Compute費用で、残るdonor取得・再構築・命中後の不要計算が次の候補。一般の条件付き評価やbounded実行として公開し、trace数を減らす品質変更と区別する。Scene照明／raster、大気・雲とhost待ちも残る。一般Scene／動画品質、真のframe跨ぎGPU同時進行、NativeAOT／SDK／他Target、前工程の完全owned保存容量は別工程で、新構成の完全保存容量は未再測定。
