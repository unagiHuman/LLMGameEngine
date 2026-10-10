# 静的Probeの実Scene品質とBake budget

2026-10-06。「つぎよろしく」の対象。[Console／SDK Probe Reload](development-probe-pipeline-progress.md)に続き、作者coverageとGPUなしBake見積もり／明示予算を追加した。[公開契約・C#例](../spec/static-probe-quality-budget-v1.md)を参照する。

## 実装

既存1〜2donor・sphere混合・Box parallaxの上に、`StaticProbeCoverageBuilder`を公開した。contextからreceiver位置／SurfaceとdonorのID／index／位置／半径を使い、作者が型付きShader式で寄与を選ぶ。Box／HalfSpace helperをDiffuse／SpecularのForward／Deferredへ接続し、weighted sumとtotalを同じfactorで変える。callback省略時の旧IRとShader sourceを保持する。

coverageは有限な[0,1]を要求する。native guardのNaNだけでは後続演算により失敗が消えることを実GPUで発見し、既存の型付きDivideへ接続した。Surface／Computeの無効operand検査状態に記録して、最終候補を拒否する。専用Pass／ABI／Resourceは追加しない。失敗時の旧Revision／warm History全値／保存全bytes／保持HDR出力を維持する。

`StaticProbeBakePlanning.Estimate`はGPUなしで6面HDR tensor量、Cube logical bytes、現在のCPU積分iteration、SPB全保存bytesを返す。明示`StaticProbeBakeBudget`付きBake／RebakeはSource／Packageと予算をGPU作成前に検査する。`AssessUpdate`は現在Sourceの一致をCurrent／RebakeRequiredで報告し、別の無効入力エラーを隠さない。旧Assetはimmutableで保持する。

Specular Bakeの現在のDiffuse積分2回を費用へ計上し、この工程では削除していない。見積もりは総readback・VRAM・wall／細粒度時間予算を表さない。既存SPB1／TPB1／DPV／wire上限を維持する。Catalog v20／21契約、全UTF8 32,722bytes、各契約8KiB未満から新APIと文書を発見できる。

## 主要確認

Windows RTX 4070 Laptop／Vulkan 1.4.341。Capture16×16の6面、receiver32×32、2室・4 partition panel・明示戸口を使用する。独立にBakeした暖色／寒色donorを共用し、sphereだけの対照と作者room／portal式を比較した。金属0／roughness .6と金属1／roughness .08、固定12 receiver texel、1移動View、Box有無を対象とする。

CoreCLRは最終integration-core-v6で125検査passed、26 RendererのCreated=Destroyed=4,573／live0／allocation0。Forward／Deferredの独立sphere／room／portal、Cube・BRDF・slab参照、所有cold2復元のRGBA一致、Source stale→予算拒否→明示再Bake、新SPB保存bytesと見積もりの一致を確認した。実行時のreceiver位置を使う不正coverage（2＋worldZ）を両方式で拒否し、候補回収と旧warm保持を確認した。通常Drawの画像／tensor readback0を維持する。

NativeAOTも最終integration-native-v1で同じ125検査passed、26 RendererのCreated=Destroyed=4,573／live0／allocation0。同じ主要経路・不正候補・通常readback0を確認した。両Runtimeの今回13source、各product／fixed Shader全bytesは実行前後一致する。

|Runtime／方式|非金属: sphere → coverage|金属: sphere → coverage|独立linear HDR ROI最大誤差|
|---|---|---|---|
|CoreCLR Forward|0.4205132 → 0.013570853|0.44395497 → 0.013039021|0.003687089|
|CoreCLR Deferred|0.42052245 → 0.013570889|0.4439643 → 0.013039043|0.003605786|
|NativeAOT Forward|0.4205132 → 0.013570853|0.44395497 → 0.013039021|0.003687089|
|NativeAOT Deferred|0.42052245 → 0.013570889|0.4439643 → 0.013039043|0.003605786|

上表は壁側の2固定点におけるwrong-room RGB比率の平均。左点B/(R+B)、右点R/(R+B)であり、donor weightや一般Scene全体の光漏れ割合ではない。戸口中央の隣接2点は別室端点より小さな変化を保った。作者領域の明示maskの比較であり、geometry visibility／ray tracingや一般GI品質の完成とは分ける。

CoreCLRのこの小型Capture4 Bakeは各約376〜394ms、NativeAOTは約354〜369ms。2候補Applyの合計wallは初回Forward約5.73／5.53秒、Deferred約13.52／13.12秒、後段は各約0.72／0.72秒と0.93／0.96秒。Cook・初期化・同期を含む単runで、1080p再Bakeや通常描画性能へ外挿しない。元／復元の同Runtime比較と、Core／Nativeの独立Bake間完全float同値を分ける。

## 再現と原本

`eng/verify-static-probe-quality.ps1`はbuilt製品とfixed Shaderを渡して実行する。Build／GPUは直列、新出力先を使う。

```powershell
./eng/verify-static-probe-quality.ps1 `
  -OutputDirectory artifacts/static-probe-quality/new-core `
  -ProductDirectory artifacts/static-probe-quality/products/core-v8 `
  -ShaderDirectory artifacts/render-resources/shaders-v1/a -Runtime CoreCLR
# 同様にproducts/native-v1と-Runtime NativeAOT。GPUなしは-Gpu:$false。
```

- 最終Core原本: `artifacts/static-probe-quality/integration-core-v6`（report／quality-summary／SPB／DPV／PNG／限定raw）。
- 最終Native原本: `artifacts/static-probe-quality/integration-native-v1`。集計は同rootの`acceptance-v1.json`。Native publishも診断0警告／0エラーで終了した。
- source固定: `source-frozen-v5.json`の今回13file。product／fixed8 Shaderの全bytesはhelperで実行前後照合する。独立に捕捉した全source依存閉包ではない。
- 失敗原本: `integration-core-v1`（Catalog 32,814bytes超過）、v2／v3（通常入力からMaterial Bindingを除去したfixture誤り。neutral HDR＋旧History残留PNG）、v4（NaN guardだけでは不正factor候補を拒否できない実装不具合）、v5（Deferred SurfaceへLightingRadiance=0も渡したfixture誤り）。上限／ROI許容・旧保持assertを緩めず、重複説明短縮／入力修正／既存sticky検査への接続／G-buffer SurfaceとLighting分離で修正した。
- Core build-v1〜v8は各0警告／0エラー。owner拒否fixtureのBuild済みGraphもGPU run前にfresh Graphへ修正した。

## 次の工程

実geometryからのvisibilityを実現する方式を、公開Resource／Shader／PassとCapture出所へ接続する。自動watcher／Bake／scheduler、動的GI／多bounce／streaming、一般Scene品質、1080p再Bake／長期60、LLM制作pilot／DF5、他Target、全旧回帰／CI／正式保存点は別工程である。無関係な全旧suite・Console全matrix・独立snapshot／Clone／ZIPは今回へ加えていない。
