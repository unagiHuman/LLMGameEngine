# 公開View入力とゲーム側の距離Fog

2026-10-04。「UE相当ロードマップを進めて。ただし、LLMが描画全体を組み立てられる要素を基礎に置いた上で開発して」による継続。[UE対応表](../spec/ue-rendering-capability-roadmap.md)のD5/D6とR18、[長期描画設計](../spec/llm-rendering-development-architecture.md)のView入力を進めた。原104週計画のW65/66にある公開Graph・Shader bindingの後続基盤として追加し、週全体・UE領域全体の完成とはしない。

## 実装したこと

[契約・制作例](../spec/render-view-inputs-v1.md)の`worldPosition`（Float3 / WorldPosition）、`viewDepth`、`cameraDistance`、`surfaceValid`を公開Color Shader入力へ追加した。ゲーム側の型付きノード、Uniform、Sampling、Native純粋式を使い、任意の位置・距離依存効果を組み立てる。検証用距離Fogは公開APIだけでBeer-Lambert式を構成し、ColorPipelineBuilder.Shaderへ接続した。便利な`distance-fog` presetは同じ公開契約上の線形距離式で、旧device-depthの`fog`は維持する。

新しい2 ABIでCook identityを分離し、旧ABIの生成sourceと既存のUniform・Native関数名を維持する。Viewを宣言する時だけ新しい名前を予約する。Shader IR本文をwrapper先頭へ置きSource Mapを維持する。

Vulkanの同frame DepthからGPU上で位置を復元する。透視・平行投影、上左UV、device depth 0..1、row-vectorのinverseVPを明示する。背景depth=1はvalidity=falseと有限0。光軸深度とEyeからのユークリッド距離を別入力にする。無効CameraはGPU書込・History Reset・保持Previewの破棄より前に拒否する。

Viewの24floatは既存Uniform bufferのnumeric値・Sampling metadataの後へ置く。毎Drawはこの領域だけ更新し、通常表示の画像readbackを要求しない。GPU Fence完了後の`InspectRenderView()`、Planの`ViewInputs`/`ReadsDepth`、CLI capabilities、保存FrameのPass→Cook→入力→Viewで依存と出所を発見できる。公開Inspect配列は所有コピー。

DPV2はView入力を含む所有Shader/Planを保存し、復元先RunnerのCameraへ接続する。Camera runtime値やGPU pixelsをPlanへ焼き込まない。SampleとSDK生成ゲームのConsoleメタデータにもView依存を残した。1MiB asset、512KiB DPV2、4MiB wireの既存予算を維持する。

## 実施した確認

|証拠|結果|範囲|
|---|---|---|
|`artifacts/render-view/direct-v3/report.json`|Windows CoreCLR/NativeAOT各41検査・実GPU成功、各8 Renderer live/allocation=0|直交座標の直接式と、camera basis/FOV/既知平面のdouble ray-plane oracle。inverseVP helperをoracleへ流用せず、透視・非正方extent・斜めCamera・Camera移動を比較|
|`artifacts/render-view/integration-v1/report.json`|87 script検査、Package CPU26/GPU6、Console→Sample Core33/Native31/SDK v2 Core31検査|元Shader/Textureフォルダを参照できないDPV2、交換、Preview/完全診断、別PID全Snapshot/画像復元、非有限候補の旧版保持。正常producer19 Renderer live/allocation=0|
|`artifacts/render-view/view-console-1080p-v1/report.json`|Core Console→Sample Core36検査、1920×1080実Present8回|View Planを独立GPU Game Viewへ接続、通常画像readback/CPU画像転送0、必要時Capture・選択・Source。producer8 Renderer/consumer1を回収|
|`artifacts/render-view/frame-inspect.json` / `capabilities.json`|実CLI成功|typed View入力・新ABI・背景契約、PassのCook/Depth依存、記録されたCamera/extentを局所取得|
|`artifacts/render-view/distance-fog-preset-command.json`|実CLI Cook/Reflection/所有Package読込成功|ゲーム側の構築例を便利presetから生成|

透視・Camera移動のWorld位置最大誤差は約0.000178 world units、距離/深度は約0.000280。受入予算0.001以内。距離Fogの独立式との誤差、density変更後のSampling metadata/View末尾保持、背景、GPU-only draw、Depth native barrierも確認した。

不正Camera候補の回収、無資源/資源あり両View Shaderの隠れたゼロ除算拒否、CPU reference拒否、同Rendererへの不正Camera入力で旧warm History/保持frameを残すことを確認した。旧tint wrapperは既存完了runとsource bytes一致。以前の`cameraDistance` Uniformと`worldPosition` Native関数を含む旧ABIも実Cook/Package読込成功。

1080p消費側はCreated23/Destroyed23、Present fence8/8、NT opened9/closed9。生産側はslot0/outstanding0、export9/9、process1/1、remote duplicate9/adopt9、Device idle/teardown成功。通常表示の0転送と明示Captureのreadbackを区別する。GPU表示の機能確認はCoreCLR一経路であり、NativeAOT/SDKの1080pは今回追加認証していない。

初回buildのCapture型不一致と`direct-v1`の平面z二重加算によるfixture失敗を原本保持した。`direct-v2`は両Runtime各38検査成功。その後は旧名前の互換性とCPU拒否を追加し`direct-v3`を最終Direct結果とした。`integration-v1`と1080pはこの旧名前許可の追加前の結果で、既存のView Plan/Shader/Backend動作は変わらない。CLIの入力情報追加も別のCoreCLR buildで確認した。

## 利用と次の依存

```powershell
eng/engine.ps1 shader capabilities
eng/engine.ps1 shader color build --preset distance-fog --output <new> --engine-root <repository>
eng/engine.ps1 shader color inspect --package <package.json>
eng/engine.ps1 render inspect --report <report.json> --capture view-distance-fog --pass user-fog --package <package.json>

eng/verify-render-view.ps1 -OutputDirectory <new> -Gpu -ShaderDirectory <fixed-shaders>
```

保存経路の確認は`eng/verify-development-color-pipeline.ps1`へ生成した`view-plan.json`、`view-alternate-plan.json`、`view-failure-plan.json`と固定Shaderを渡す。View入力を持つPlanは実GPU Game Viewも確認する。`direct-v3/run-CoreCLR`に制作IRとPlanがある。

次は一般Material Surface出力（BaseColor以外のMetallic/Roughness/Emission/Normal等）を公開契約へ広げ、その上へ環境光/反射を組み立てる。一般Compute資源/Store/dispatchも別の共通依存として残る。今回のViewは単一・同pixel・現在frameに限定し、一般View/Normal/Motion、他pixelのWorld復元、再投影/TAA、GI/SSR/体積散乱、Neural組合せ、他Target、長期60FPS、全旧回帰/Clone/CI/正式保存点は追加認証していない。
