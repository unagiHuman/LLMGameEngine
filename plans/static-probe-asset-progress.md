# 静的Probeの独立保存と明示再Bake

2026-10-06。「UEのロードマップに戻って作業を進めて」の次工程として、Shadow付きCapture・Projection現在値の後続だったProbe保存と再Bake recipeを実装した。R10／R13とD4／D10の限定拡張で、[公開契約・C#例](../spec/static-probe-asset-v1.md)を参照する。

## できること

- `StaticProbeAsset.Create`／`Save`／`Load`でDiffuse／Specular Probeを独立SPB1として保存する。Cube全face／mipのfloat bits、Bake recipe、Capture／Shadow出所、Environment／Probe hashを保持し、復元時にGPU Captureやconvolutionを再実行しない。
- `RequireCurrentSource`で現在の明示Sourceを照合し、`Rebake`で保存recipeを使った新候補を生成する。Tick／監査用Stateだけの変化をScene編集と扱わず、transform／CastShadow／現在Projectionなどの依存変更はstaleとして拒否する。
- 再Bakeへ新Capture packageと現在Sourceを渡せる。旧Assetはimmutableのまま保持され、失敗／cancelで書き換えない。成功候補の公開は作者が明示する。
- 復元したProbeは既存の公開Forward Material／Deferred lightingへ渡せる。通常Drawの画像readbackを増やさず、生成された描画Packageの所有保存・cold復元にもつながる。
- `./eng/engine.ps1 render probe inspect --input <asset.spb> --output <new>`でGPUなしの保存値Inspectを取得する。現在Source未照合を明示し、古い保存物をlatestと表示しない。API探索はCatalog v18／21契約、全UTF8 32,614bytesで既存32KiB／個別8KiB上限を維持する。

独立SPB1上限は1MiBで、DPV512KiBやConsole wireの上限は変更しない。元Scene／Capture package／raw radianceは含まれず、再Bakeにはcallerが現在Sourceを供給する。保存hashは完全性と出所識別であり、真正性やBake実行の再証明ではない。

## 主要確認

Windows CoreCLR／NativeAOTの新suiteは各201検査、計402検査passed（RTX 4070 Laptop GPU）。Shadowなし／3 Cascadeのreal 6面Capture、Diffuse／Specularの全保存bytes・Cube全float bits・recipe／provenance、内部digestを修復した不正入力拒否、各Runtimeの別PIDInspectを確認した。Scene変更→stale→明示再Bakeで実HDRと保存hashが変わり、旧bytesを維持する。新Projection packageからの再Bakeも確認した。

各Runtime内の元Probe／復元ProbeのForward／Deferred RGBAは全bytes一致し、それぞれのowned cold復元も一致した。通常Drawの画像readbackは0。各21 RendererのCreated=Destroyed=2,508、live=0／allocation=0を確認した。代表Cascade保存はDiffuse 1,598bytes／Specular 10,155bytes（Capture16角／Diffuse3角／Specular8角4mip／32 samples）であり、大規模Bake容量・速度の実測ではない。

公開CoreCLR CLIと、CoreCLR生成SPB1を読むNativeAOT CLIの5確認もpassed。GPUなし／Source未照合の表示、元SPB1とcanonical再保存の全bytes、両Inspectの全Asset metadataが一致した。両Runtimeで独立Bakeした結果全体の跨Runtime一致や、元Capture／積分の再証明を主張する確認ではない。3 PowerShell入口のAST parse errorsは0。

最初のCoreビルドは新検証JSON contextの重複生成でfailedとなり、専用contextへ分離した。原本`artifacts/static-probe-asset/build-core-v1.log`を保持し、修正後Coreビルドは0警告／0エラー、NativeAOT publishと公開CLIの変更検出→CoreCLR準備→Inspectも成功した。

## 再現

Build済み製品と固定Shaderを明示し、GPU使用中にBuild／別GPU suiteを重ねない。

```powershell
./eng/verify-static-probe-asset.ps1 `
  -OutputDirectory artifacts/static-probe-asset/<new> `
  -ProductDirectory artifacts/static-probe-asset/products/core-v2 `
  -ShaderDirectory artifacts/render-resources/shaders-v1/a `
  -Runtime CoreCLR

./eng/engine.ps1 render probe inspect `
  --input artifacts/static-probe-asset/integration-core-v1/static-probe-asset/cascade/specular.spb `
  --output artifacts/static-probe-asset/<new-inspect>
```

原本は`artifacts/static-probe-asset/integration-core-v1`／`integration-native-v1`。公開CLIは`public-inspect-v1`、Core保存物のNativeAOT読取は`native-load-core-v1`。製品は`products/core-v2`／`products/native-v1`で、Native再現時は`-Runtime NativeAOT`と製品pathを切り替える。

最終集計は[acceptance-v1.json](../artifacts/static-probe-asset/acceptance-v1.json)、SHA-256 `f00b77b07bcfa4bfe4a8713508e021eac529430d0be6363b2629f568d1697b1c`。変更9 source・製品・fixed Shader・原reportのhashを事後記録した限定receiptであり、全依存の独立snapshotではない。先行性能実装と他工程の作業は保持し、Commit／branch変更はしていない。全旧suite／CI／正式保存点の認証とは区別する。

## 次の工程

1. 保存Probe AssetをConsole／SDKの変更検出・候補交換へ接続し、成功時反映／失敗時旧warm保持／Reload・Runner再接続を確認する。
2. Probe配置・複数donor・visibility／parallaxを実Sceneで評価し、品質とBake／更新budgetを公開制作側で選べるようにする。
3. 動的GI／多bounceやstreamingは、その公開Resource・同期・保存契約を整えて別工程で追加する。

Console編集UI／Asset Reload、1080p再Bake性能・長期安定60、一般GI品質、LLM制作pilot／DF5、他GPU・Target、全旧回帰／CI／正式保存点は今回の完了に含めない。
