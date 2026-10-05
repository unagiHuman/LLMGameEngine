# Shadow Projection現在値更新とCamera移動の進捗

2026-10-05。ユーザーの「Shadow Projectionの値更新とカメラ移動への対応」に従い、[制作ロードマップ10.17](llm-rendering-authoring-roadmap.md)の次工程を実装した。[公開契約・C#例](../spec/shadow-projection-values-v1.md)を参照する。

## 実装した範囲

`RenderDirectionalShadow.WithProjection`／`WithCascades`／`Refit`は、同じMap構成でVP、Cascade選択Camera、split、bias、PCF、blendを変更した所有宣言を作る。再Fitは作者のMap ID／size／interval／個別sampling／blend／Light directionを保持する。`RenderSceneFrame.WithDirectionalShadowValues`は既知の明示Material Bindingを所有copyで交換し、Camera操作とSimulation Bindingを分離する。

Renderer／Session／制作Jobの`SetDirectionalShadowValues`は、Material、Deferred lighting、一般Color／Compute／Fogを同じ受理済み現在値へ接続する。optional FrameのCamera／geometry／Bindingと全書込範囲・保存closureを変更前に検査し、完了Fence後に既存metadataへ反映する。値更新だけではDrawしない。Mapの投影UBOは次Drawで更新し、再Cook・Shader／画像／Framebuffer／descriptorの新規作成は行わない。

旧宣言は元の所有handleとして使用できるが、任意の同ID別hashは拒否する。失敗時は旧値・Revision・出力・warm Historyを保持する。成功時は保持画像／DepthとPreview cacheを無効化し、再描画前の旧pixelsを新値として返さない。History pixels／世代／frame数はsetter自体では変えず、作者が必要なresetを別途指定する。

Inspectは受理済みhash／値Revisionと前完了Drawのhash／pendingを区別する。`SaveCurrent`は現在値をMaterial宣言／default、Deferred Binding、一般Pass sampleへ閉じ、旧IR／SPIR-V／Reflectionを使う。GPU Depth pixelsは保存せずcold再生成する。独立したG-buffer lighting producerのtarget別Mapを保持し、設定済み宣言との同ID衝突は変更前に明示拒否する。

Catalogは`render-authoring-v17`／21契約。CPU確認の全体UTF-8は32,562bytes、各局所8KiB以内。DPV512KiB／wire4MiB、旧宣言schema1／2、旧既定・Shader製品の意味を維持する。

## 主要結果

最終製品はCoreCLR `artifacts/render-shadow-projection/build-core-v2`、NativeAOT `build-native-v1`。最終runは`integration-core-v2`／`integration-native-v1`。[集計原本](../artifacts/render-shadow-projection/summary.json)からreport／rawへ辿れる。Windows x64／RTX 4070 Laptop GPUで各219検査成功／0失敗。各親reportに記録した正常Rendererは21（うち別PID復元4）で、すべてCreated=Destroyed／live0／allocation0を確認した。

単一／3 Cascade × Forward／Deferred、64×48で平行移動Cameraと回転Cameraを使用した。手動VP／split／sampling変更とCamera再Fitの2段階で、全MapのImage／View／Framebuffer／UBO／Descriptor handle、Cook数、native Created／allocationを保持した。通常Drawの画像readback／CPU画像転送は0。

独立caster矩形からのMap depth参照は事前許容10⁻⁴以内。実Mapから計算する8 step Fog midpoint参照との差は両Runtimeとも最大5.9775093×10⁻⁷、既存許容4×10⁻⁵以内。一般Color Visibility参照は一致。65×49 Materialの独立Light／Emission／PCF／split／blend参照との差は最大2.6226467×10⁻⁶、既存許容内。独立した同ID別投影のG-buffer producer2つも、別Map／異なるHDRと元Bindingの再Drawを保持した。

4構成の現在値owned保存は71,441〜108,668bytesで、既存512KiB以内。同Runtimeのcold復元と4別PID復元は最終Color／Fog全bytes一致。Revision競合、構成変更、Cascade Camera不一致、任意同ID別hash、standalone-only／authority衝突を拒否し、旧warm History・現在値・出力・native資源を保持した。投影更新後も元の型付きFog recipeから通常Uniformを変更・復元できた。

両Runtime間は4構成の2段階Fog、最終Color、別PID Color／Fog計20 rawファイルのSHA-256が一致した。この限定構成の一致を一般Sceneや全保存製品のRuntime間同値へ広げない。

## 途中の失敗と修正

CoreCLR `integration-core-v1`は75検査後、一般Colorの独立参照でfailed。背景Depth=1をfar-plane World位置として計算していた参照側を、既存の無効背景WorldPosition=0契約へ修正した。実装の背景処理と許容値は変更していない。失敗report／raw／製品を保持する。

独立レビューで、初期authority集約が独立G-buffer producer同士の同ID別投影を混同する互換性問題を見つけた。設定済みPipelineだけのauthorityに限定し、独立producerは従来のtarget別検査を維持した。曖昧なsetterを`RENDER_SHADOW_VALUES_AMBIGUOUS`で変更前に拒否する専用回帰を追加した。最終の限定レビューでは具体的なblockerはなかった。

## 再現

scriptは暗黙Buildを行わない。固定Shaderとビルド済み製品、新しい出力先を指定する。BuildとGPUは排他。

```powershell
./eng/verify-shadow-projection-values.ps1 `
  -OutputDirectory artifacts/render-shadow-projection/<new-run> `
  -ProductDirectory artifacts/render-shadow-projection/build-core-v2 `
  -ShaderDirectory artifacts/render-resources/shaders-v1/a `
  -Runtime CoreCLR
```

NativeAOTはProductDirectoryを`artifacts/render-shadow-projection/build-native-v1`、Runtimeを`NativeAOT`へ変更する。

## 次工程と範囲

次はProbe provenanceの単独保存と再Bake recipe。今回の更新はProjection／選択／sampling値に限り、Map数／size／ID／Light direction等の構造変更は候補交換を使う。自動Camera追従は作者が`Refit`とsetterで明示構成する。Probe creation sourceを暗黙更新・再Bakeしない。

Console／SDK新操作・必要時Previewの実統合、1080p更新性能／長期安定60、一般Shadow漏れ・ちらつき品質、Point／Spot／Virtual Shadow Map／動的GI、通常metadata／逐次Fence、LLM制作pilot／DF5、他Target・全旧回帰／CI／正式保存点は追加認証していない。

この工程は実装・限定検証・記録を完了し、別チャットのmain統合に向けて変更を凍結した。今回のBuild／publishは既存Restoreを使う`--no-restore`であり、標準CLIのlocked Restore全体を確認した結果ではない。統合担当が報告した他projectのILCompiler lock整合は、その統合工程で別途確認・修復する。ここではlockfile、git branch、未コミット物理変更を変更していない。
