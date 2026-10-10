# 静的Probeの実形状に基づく遮蔽判定

2026-10-06。「実形状に基づく遮蔽判定」の対象。[作者coverage／Bake budget](static-probe-quality-progress.md)の次工程。[公開契約・制作例](../spec/static-probe-visibility-v1.md)を参照する。

## 実装

同じ現在Sourceに対して、Probe位置から6方向の実GPU Depthを別にCaptureする`StaticProbeVisibilityBakeJob`を追加した。公開inverse VPでradial distanceへ復元し、距離／hitを既存Cubeへ保存する。専用の固定照明Passを増やさず、`StaticProbeVisibility.Bind`／`Factor`から既存coverage callbackへ接続する。Forward／DeferredのDiffuse／Specularで、同じbindingを共用できる。

独立SPV1は全数値Cube、recipe、exact linked DiffuseとSource receiptを最大512KiBで保存する。GPUなしLoad／Inspect、明示現在Source照合、GPU作成前の費用見積もり／budget拒否、失敗・cancel時の専用Renderer回収を実装した。SPB1／DPV／TPB1／wireとTexture上限4を維持する。

ShaderはLOD0のface texel中心へsnapし、radial distanceをface-axis distanceへ補正して比較する。近遠範囲外は寄与0、範囲内clearは1、遮蔽物の後ろは0。これは静的first-hitの有限角度近似であり、正確な任意ray、reflection directionの交差、動的GI／多bounceとは区別する。near前の遮蔽物、silhouette／薄い壁／細い開口には制限がある。

通常owned DPVは実行式と数値Cubeを保持する。TPB1にはSPV receiptの所有・atomic交換がないため、Visibility native式を含むCreate／Loadを具体的に拒否する。Probeだけ新しくして古いVisibilityを残す交換を防ぎ、Console／SDKでのProbe＋SPV atomic Reloadは後続に残す。

## 主要確認

Windows RTX 4070 Laptop／Vulkan 1.4.341、Capture16×16、receiver32×32。暖色／寒色2室、4 partition panelと戸口を使い、距離だけの対照と実Depth coverageを比較した。各Assetの6face×4固定texel中心rayを、実Sceneの全transform適用後のtriangle交差と独立double射影式へ照合する。初回2Assetと壁移動後1Assetのradial距離最大差は4.643115e-5以下。全画素／任意rayの品質認証ではない。

CoreCLR integration-core-v3／NativeAOT integration-native-v1は各104検査passed。各22 RendererのCreated=Destroyed=3,549、live0／allocation0。Forward／Deferredの各6固定receiver ROI、1 donorのDiffuse＋Specular＋Visibility、通常Drawの画像／tensor readback0、GPU不正候補の拒否と旧Revision／warm History／全保存bytes／保持tensor、元acceptedとowned coldのextracted全値一致を確認した。cold2個同士のPost RGBA一致も確認し、warm Historyとcold色の一致とは分ける。

|方式（両Runtimeで同じ数値）|sphereのwrong-room RGB比率|実Depth coverage|独立照明ROI最大誤差|
|---|---:|---:|---:|
|Forward Diffuse|0.4181904|0.01267539|1.6469954e-5|
|Deferred Diffuse|0.4181996|0.01267541|1.6875195e-7|

比率は壁側2固定点の平均で、左B/(R+B)、右R/(R+B)。一般Sceneの光漏れ割合やdonor weightではない。戸口中央の2固定点は両donorの寄与を通す。1完全donorの照明ROI最大誤差はForward8.910921e-5／Deferred7.1974304e-5。独立GPU Bakeの跨Runtime全float同値は別の未確認事項である。

実partitionを戸口へ移動すると、旧SPB＋現在Sourceの照合とBakeをstaleで拒否する。現在SourceからSPB／SPVを明示再Bakeし、元Asset全bytesを保持した。新Depthは独立triangle参照と一致し、事前に選んだ戸口点のfactorが1→0へ変わった。これは新Depthを同じShaderで利用する基盤確認であり、Consoleでの自動geometry変更検出／atomic更新の認証ではない。

SPVは各24,956bytes、decoded Depthは6,144bytes／Bake、Cube logicalは24,576bytes。今回の6面Depth Capture wallはCoreCLR約342〜396ms、NativeAOT約358〜366ms。専用Renderer初期化・描画・同期を含む小型単runで、通常描画／1080p更新性能／時間budgetへ外挿しない。予算拒否のGPU作成前順序は実装レビューで確認し、GPUなしEstimateと実保存量の一致を確認した。

Catalog v21／21契約、全UTF8 32,696bytes、各契約8KiB未満。既存の冗長説明／例を短縮し、容量上限を上げずAPIと修正用Codeを登録した。TPB1がVisibility Shaderを含むCreateを拒否することを両方式で確認した。

## 原本と修正

- 最終原本: `artifacts/static-probe-visibility/integration-core-v3`／`integration-native-v1`。report、summary、SPB／SPV／DPV、PNGと限定rawを保持する。
- 集計: 同rootの`acceptance-v1.json`、SHA256 `1035fd418d8ca3d1f0e63c849dd3632593cfdb05b6496376adafb8f57b6db384`。
- 今回10sourceは`source-frozen-v3.json`／`source-after-v3.json`で実行前後同bytes。各product／固定8Shaderも前後一致する。独立に捕捉した全依存閉包ではない。
- Core build-v1〜v3は各0警告／0エラー、Native publishはexit0・診断なし。最終製品は`products/core-v3`／`products/native-v1`。
- 失敗原本core-v1／v2を保持。`p+constant NaN`を含むNative fixtureの候補が拒否されなかった。raw positionとDeltaを座標演算／sampler前に既存typed Divideのbit有限性・sticky検査へ通すようにし、fixtureは実座標からbit演算で直接NaNを生成する形へ変更した。最終は両方式で実GPU finite拒否と全旧warm保持を確認。固定NaNのFP演算が最適化等でどう扱われたかは未確定で、任意Native式のNaN演算挙動を保証したとはしない。ROI許容／容量／保持assertを緩めていない。

## 再現

`eng/verify-static-probe-visibility.ps1`はbuilt PipelineProbeと固定Shaderを渡す。Build／GPUは直列、新しい出力先を使う。

```powershell
./eng/verify-static-probe-visibility.ps1 `
  -OutputDirectory artifacts/static-probe-visibility/new-core `
  -ProductDirectory artifacts/static-probe-visibility/products/core-v3 `
  -ShaderDirectory artifacts/render-resources/shaders-v1/a -Runtime CoreCLR
# NativeAOTのbuilt製品と-Runtime NativeAOT。GPUなしは-Gpu:$false。
```

decoded Depth論理量は`24C²`、Distance Cubeは`96C²`、SPV全bytesは`372＋IDのUTF8長＋96C²`。Capture全体のColor／ID／互換Shadowやnative形式を含む総readback、総VRAM／wallの予測とは分ける。

## 次の工程

Probe＋SPVを同じ候補で保存・更新するConsole／SDK統合、一般Sceneの配置／角度解像度／biasの品質、更新budgetの実測が次。自動Bake／scheduler、動的GI／多bounce／streaming、1080p再Bake／長期60、LLM制作pilot／DF5、他GPU・Target／全旧回帰／CI／正式保存点は別工程に残す。
