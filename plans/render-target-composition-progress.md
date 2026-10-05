# 公開Forward・要求・Target構成の進捗

2026-10-04の「新規に記載した、llmに適応したパイプラインの実装を理解した上で進めて」に対応。[新規引継ぎ提案](../spec/render-target-composition-proposal.md)と現在のMaterial Program/Color executorを照合し、Normal/Motion追加より先に公開実行構成の基盤を進めた。実装契約・ゲーム側C#例は[公開Forward・Target Profile v1](../spec/render-target-composition-v1.md)。既存Pipelineを維持し、公開宣言から既存GPU実行計画へlowerする初回の範囲である。

## 実装した範囲

- `RenderTargetCompositionBuilder.Forward` のScene/View宣言とowned Color/Depthハンドル、型付きShader/Sampling/Historyへの接続。`CaptureComposition`/`DrawComposition` はSceneラベルとowned FrameのCamera IDを照合する。
- 実GPU選択時のqueue、HDR/Depth/出力形式、limits、外部共有の互換queryを `RenderDeviceCapabilities` へ公開。宣言factsと実Device queryを区別し、実行時に要求/Pass/Depth形式を再検査する。
- 公開の要求・Profile・許可された省略/選択理由。Windows標準はForward/Bloom/FXAA、軽量はForward、Toneは共通。同じScene/Material/独自Fogを保持し、同extentで効果構成を変える。作者の独自Passを無断で削除しない。
- 非破壊Compile/Recompile、公開Pass/Resourceから実GPU Graphへの対応Inspect。必須不足、省略許可なし、未知Target/実装、所有/色空間/ID衝突、生成効果への許可不足や接続改変を拒否する。一般RenderGraphCompilerも入力配列を所有する。
- ColorPlan schema4と既存DPV2/DPV3の所有保存、実行中Uniformを持つExport。構成IdentityはProfile/要求/Backend/Depth形式/静的接続/Shader/Sample/History initialを含み、動的Uniform値を分離する。完全保存物のSHAとは区別する。
- SessionのRevision付きProfile候補交換。失敗時は旧Plan/Uniform/warm Historyを保持し、成功・別Renderer復元時はinitialからcoldで蓄積する。成功候補の確認描画はHistoryを一回進める。GPU完了後に旧資源を回収する。
- CLIの`build --target-profile windows-standard|windows-light`、`inspect --payload`。Console/Sample/SDKの診断には保存された構成と実Device factsを別に出す。従来の低レベルsingle-Scene互換経路ではSceneラベルのtyped wrapper検査を行ったことにしない。

## 今回の主要検証

|対象|結果|原本|
|---|---|---|
|最終Windows CoreCLR / NativeAOT Direct|各47検査、各10 Renderer正常回収、live/allocation0|`artifacts/render-target-composition/direct-v3/report.json`|
|公開構成と従来手動構成|同じForward/Fog/Bloom/Tone/FXAAの全RGBA byte一致。軽量は同じScene/Materialの異なる選択構成を実行|上記各Runtime run|
|実実行と保存|宣言の全lower Pass/Resourceが実Graphに存在。通常Drawの画像readback0、資源再利用、DPV2のauthoring folder不在で新Renderer画像一致|上記各Runtime run|
|候補/Profile/History|GPU非有限候補の旧warm保持、成功候補のcold開始、旧資源回収。RecompileのShader/Uniform/Sampling/History保持|上記各Runtime run|
|Console→Sample CoreCLR / NativeAOT / SDK v2 CoreCLR|40 / 38 / 38検査、87 script、Package CPU26 / GPU6。保存/別PID復元、Preview→full、Texture/Mesh更新、失敗保持、構成と実Device factsのInspect|`artifacts/render-target-composition/integration-v2/report.json`|
|Console GPU表示|3経路それぞれ1920×1080、実Present8、通常画像readback/CPU転送0。正常producer22 / consumer3 Renderer回収、consumer各NT9/9、live/allocation0|上記各caseのretirements|
|CLIによる実Profile再Compile|標準manifestから軽量DPV2をbuild、CoreCLR CPU26/GPU6 verify、両Runtimeのowned Inspect一致|`artifacts/render-target-composition/cli/`|

統合後のレビューで「geometry要求だけの保存宣言へ、選択要求のない生成Bloom/FXAAを追加できる」境界を修正し、生成chainの末尾・依存、必須geometry、Backend/Depth形式Identityも明確化した。これらの最終差分はDirect-v3の両RuntimeとCLIで確認した。Console/SDK統合の原本は修正前のintegration-v2であり、同じSourceで最終統合を再実行した証拠とはしない。wire/Console処理の変更はこの最終修正にない。

CLI軽量payloadは447,998 bytesで、512KiBの保存予算内。診断extentと1080p表示は従来の別予算を維持した。今回60FPSや長時間性能の測定は追加していない。

## 失敗と修正

- 初回buildのCapability hookでローカル名`depthRequired`が既存loopと衝突したため、Capability側の変数名を分離。buildの出力と最終成功原本を区別する。
- integration-v1はPackage CPU確認の旧History fixtureがschema4の`composition`を残したままschema3へ変換して拒否された。独立した旧fixtureでは新宣言を外すよう修正し、integration-v2で通過。実保存時のstrict schemaを緩めていない。
- direct-v2は追加拒否fixtureの`JsonArray.Add<T>`がAOT/trim analyzerで拒否された。`JsonNode` overloadを明示し、direct-v3で両Runtime通過。失敗runは保持した。

## 確認入口と次の作業

```powershell
pwsh eng/verify-render-target-composition.ps1 -OutputDirectory artifacts/new-target-check -Gpu
pwsh eng/pipeline.ps1 build --material cooked/material/package.json --color-plan standard-plan.json --target-profile windows-light --width 128 --height 128 --output artifacts/new-light-pipeline
pwsh eng/pipeline.ps1 inspect --payload artifacts/new-light-pipeline/pipeline.dpv2
```

公開構成を通常制作の基礎として、次はNormal/Roughness/Motion等の画面Resource、Tangent/Normal map、複数Lightへ接続する。最初の2 Profileは同じForward executorの構成差であり、新しい描画方式を実装したものではない。

任意Geometry/dispatch、一般Resource生成/format/extent/subresource/alias、複数Queue、Clustered/Deferred/Visibility Buffer、GI/反射/体積Fog、XR/Quest/他Targetは後続。今回の新規DPV3 Material Libraryとの組合せGPU試験、SDK NativeAOT、Console本体NativeAOT、全旧回帰/fresh clone/CI/正式保存点、長時間60FPSは追加認証していない。既存Material Programの認証範囲は[前回の進捗](material-program-bindings-progress.md)に従う。
