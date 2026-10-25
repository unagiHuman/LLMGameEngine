# Field → Shader API → 診断のエンジン本体化

2026-10-16。ユーザー指定の順に実装。[公開契約と使用例](../spec/render-foundation-api-v1.md)。海の見た目を固定Pass列にせず、標準C#の制作部品と検査基盤へ取り込む。

[最終集約](../artifacts/render-foundation-api-20261016/final-summary.json)はpassed。対象Source484入力のBuild時SHA一致、26runtimeの製品SHA、必要な限定検証と3runの回収を照合。[次工程の保存点](../artifacts/render-foundation-api-20261016/latest-checkpoint.json)。

## 実装

1. **Field**：CoreのAxis／Domain／Layout／名前付きslot・型付きchannelと共有座標変換、Vulkanのcurrent／completed NumericHistory bindingを追加。`At(point)`で座標式を明示共有し、slice端・half-texel・owner・extent・formatを検査。Native追加0。割当・History保存・resetは既存契約のまま。
2. **Shader**：数値Float2／3／4の組立／成分、Abs・Floor・Frac・Clamp・Smoothstep、Equal・Not・And・Orを追加。Compute／Fragment、canonical IR／CPU evaluator／Slangへ接続。新機能はschema32、旧Compute Float4 Componentsはschema27を維持。型・semanticの暗黙変換を拒否。
3. **診断**：Nativeの字数・開き括弧総数・最大深さ・引数・残枠・Sourceを事前取得でき、Liveのcomponent-inspectionにも掲載。CPU資源予算の内訳と既存の別gateを公開。Geometryの既存16byte receiptへ失敗理由unionを追加し、生成元Pass／resource／Shader hash／出力node・Sourceの文脈を取得。同期・background候補の破棄後もbounded DTOを保持する。

海のMaterialでは4slotの読取をField APIへ移し、座標変換を1回共有する。海固有のFieldLayout値はScene側に置き、密度・体積・年齢・流速・qの式／6tile／0.75秒epoch／光学は変更していない。高密度Geometry／流送Compute側の既存Native座標helperは残す。全helperの移行、一般GPU関数module／任意struct／可変topologyは今回の実装範囲ではない。

## Buildと固定製品

[最終Build](../artifacts/render-foundation-api-20261016/build-v3/build-receipt.json)は、本rootのCore／Rendering／Vulkan／Live.Contracts／Live／GraphicsShowcase.Liveの6project閉包をRelease・CoreCLR・win-x64でCompile。45.22秒、警告0／error0。SDK全体・NativeAOT・物理・Browser GPUはBuild／認証していない。

Build試行3回、成功2回。v1はNativeのnullable警告のerror化とSource変化検出で不採用、v2は45.41秒の中間成功。最終v3で背景候補DTOとLiveのNative費用表示を含めた。旧製品を上書きせず、[runtime-v3 receipt](../artifacts/render-foundation-api-20261016/runtime-v3-receipt.json)に26file・旧採用版から12変更／14同byteを記録した。固定ShaderはGeometry guardだけ再Cookし、他の固定製品を再利用。

## 限定検証

- [Field CPU](../artifacts/render-foundation-api-20261016/checks-v3b/field.json)：43条件passed。非一様座標のCPU／Compute／Fragment式一致、型付きchannel、所有・extent・History／Material拒否、slot端、明示式共有、最小例。
- [Shader CPU](../artifacts/render-foundation-api-20261016/checks-v3b/numeric-run.log)：57条件passed。数値意味、型／semantic拒否、旧IR完全一致、Source、Surface／Temporal／Pair／Fold／When併用、Nativeの実制限。
- [候補失敗DTO CPU](../artifacts/render-foundation-api-20261016/checks-v3b/candidate.json)：14条件passed。独立snapshot・容量・旧Revision・経路・未特定中間原因を維持。
- [資源予算 CPU](../artifacts/render-foundation-api-20261016/checks-v3b/budget-v2/report.json)：114条件passed（基本52を含む）。fresh Cook製品からpublic builderでCompute／Geometry、LayeredRows、History二面、narrow Image／packing、相対extentを構成。65×37のA gateは30,800>24,000、B gateは18,832≤同cap、History16,384未課金を独立照合した。非zero Deferred／late／影経路はこのfixtureでは未確認。
- [実GPU](../artifacts/render-foundation-api-20261016/checks-v3b/geometry6.json)：40条件passed。Native0のField生成／読取、非一様domain／外域Clamp／channel／completed Historyを2frameの独立CPU oracleへ照合。通常Drawの画像転送0。4種の不正Geometryを実GPUで理由付き拒否し、同期・background候補の破棄後もDTO・旧Revision・描画継続・資源回収を確認。

上記のCPU件数を途中版の件数へ加算しない。fixtureの旧Material構築経路、旧BuildCompute名、Bindingのstate hash、Cook出力dir再利用、未対応Native名、生成Pass接頭辞の誤認は途中失敗として保持し、最終fixtureへ修正した。これらをエンジン動作成功へ数えない。

再実行入口は `eng/verify-render-foundation-api.ps1 -BuiltProductDirectory <runtime> -OutputDirectory <新dir> -Gpu -ShaderDirectory <新guardを含む固定Shader dir>`。既存の容量・有限性・候補拒否を緩めずに通す。

## 海への適用確認

同じ凍結32作者入力／26runtimeで、実1920×1080 producer・1440×810共有の[近景125frame](../artifacts/render-foundation-api-20261016/near-v3-motion/live.json)、[遠景125frame](../artifacts/render-foundation-api-20261016/far-v3-motion/live.json)、[距離移動24frame](../artifacts/render-foundation-api-20261016/distance-v3/live.json)が終了。通常画像readback／CPU転送0、5History各126／126／25completed、failure／cleanupFailureなし、終了時のproducer／consumer／共有handle回収を確認。

近遠のnative等倍画像を確認。旧v12の同番号Captureとの[10画像RGB比較](../artifacts/render-foundation-api-20261016/material-image-comparison.json)は完全一致ではなく、最大channel差12、各画像の平均channel差は最大約0.000041（0–255）。API移行で座標演算が変わった微小差という仮説であり、全時刻のbit一致や画質合格を主張しない。近景の青い薄面／fin／網、遠景の不連続白筋など、泡の画質未受理は継承する。固定3.8秒で4frameだけの近遠はcold Historyの初期疎状態を確認した補助runであり、自然な時間品質の証拠にはしない。24frame移動も代表経路の接続確認に限る。

NoProfile、GPU時間／安定60FPSは未認証。新実写比較・波の全周期品質の受理は行っていない。旧操作用demoは旧DLLをロード済みなので、新API製品へ自動更新されたとは扱わない。次の制作には本taskのcandidate-v3／runtime-v3と新guardを使用する。

## 既知の境界

- GPU理由はstream内のunion。最小vertexの理由や特定のNative中間式・slot・値を断定しない。cold製品のSourceは保存されたIR位置であり、失われた作者の原本位置を推測しない。
- 旧guardは理由未指定として互換受理する。理由詳細には新guard製品が必要。
- 予算は既存gateの論理bytes。GPU総常駐量・alignment・driver負担・全Device限界ではない。
- 古い `ocean-foam-submersion/gpu-v8/owned.dpv` は旧採用DLLでも `MATERIAL_PACKAGE_SOURCE` になる。[独立比較](../artifacts/render-foundation-api-20261016/legacy-dpv-audit/summary.json)で、旧／新の再生成Sourceは全byte一致し、保存SourceとのCRLF31箇所の差を確認。今回のShader API退行ではなく既存保存物の改行契約不整合であり、検査を緩めたりarchiveを書換えたりしていない。
