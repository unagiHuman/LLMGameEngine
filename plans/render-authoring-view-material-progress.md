# 共通View／Depth・作者Materialの実装と確認状況

2026-10-11、`codex/webgpu`、`artifacts/worktrees/webgpu`。Windows CoreCLR／Vulkanを維持し、現在View／Depthとopaque作者Materialの宣言・Target診断・WebGPU実行を接続した。現在の変更は未commit。[公開契約](../spec/render-authoring-view-material-v1.md)、[人の操作とSample](../assets/showcase/render-authoring-view-material/README.md)を参照する。[初回Scene工程](render-authoring-scene-progress.md)の証拠は履歴として保持し、今回の確認へ件数を合算しない。

## 実装の範囲

共通Planに未Cook Material Programと固定Retained RGBA32Float fieldを保存し、SceneのProgramBindingとUniform／Srgb・Data Texture2D／field参照を対応チェックする。fieldのCompute／Copy producerは生成Geometryと合わせてRaster前に実行する。Rasterの現在Depthを読むproducerから同じRasterへ戻る循環はCook前に拒否する。既存のStandard／Extended、Pass／Buffer／History／Shader／StorageBudget上限は維持する。

Colorは暗黙の現在View入力と明示Depth、numerical Compute／Pairは明示UV／Depthと `RenderViewShader` を使う。BrowserはRaster後のDepthをGPUでprivate R32Floatへコピーする。C#とJSのCamera inverse／Forwardの演算順、24／44float入力と既存Windowsの座標規約を揃えた。受理Depthと候補Depthを別に所有し、失敗時は旧Depth／History／Revisionを維持する。

作者Materialはidentity Vertex／opaque Surfaceに絞る。専用Surface Vertexのmaterial color／materialのflat varyingsと、default Materialとも共有できる明示Frame／Base bind-group layoutを使用する。Srgb Textureはtexelごとにdecodeした後に公開wrapperのfloat補間へ渡し、Data Textureはraw値を使う。Windowsの既存Shader生成とrendererは維持する。

旧Plan schema1／2、Scene schema1／packet2はcanonical bytesを維持する。新Material宣言はPlan3、ProgramBinding付きScene2／packet3で保存する。Cooked reflection、Uniform型／Bool値／padding、Texture／field名と寸法を照合する。C#はbindingのcontent／static content hashを検証し、Browserはpacket bodyのexact JSON／hashとABI metadataを検証する。Browserがbinding hash自体を再計算した証拠として扱わない。

## 確認と証拠

今回の証拠rootは `artifacts/webgpu-view-material`。次の3原本で主要経路を確認した。最終Windows buildは14.37秒、Tool buildは`build-run-v5.log`の3.02秒で、いずれも警告0／error0。既存依存製品を再利用した今回のbuild結果で、cold build時間の認証ではない。

| 原本 | 対象と結果 |
|---|---|
| `run-v4/build-report.json` | CoreCLR host27項目成功。Plan3／Scene2復元、旧schema維持、Material所有・型・semantic・binding hash、producer循環／未対応Target拒否。production Shader compile1／process1、validation compile0 |
| `windows-run-v3/report.json` | RTX 4070 Laptop GPU／CoreCLR Vulkan、121×81、20項目成功。同じC# sourceとJSON復元のRGBA byte完全一致、field描画前生成、独立Material／Depth oracle、Uniform／field変更と旧版保持、回収 |
| `browser-run-v4.json` | Chrome WebGPU／Intel gen-12lp、125×83（resize後）、23項目成功。混在default・custom材質、Srgb＋Data＋Uniform＋field、直交／projective Cameraの明示・暗黙View、失敗frame／候補の旧Depth保持、resize、回収 |

WindowsのView最大絶対誤差は1.1920929e-7、field誤差0。独立Material oracleの4代表点は出力RGBA byte誤差0、HDR最大絶対誤差.000919164で、既存許容値HDR .002／byte2を維持した。Browserは別の独立CPU oracleと比較し、Backend間のpixel bit一致やbinding hashの再計算を証明した扱いにはしない。

今回Sampleは0Historyで、以前のHistory認証・GPU件数は合算しない。Browserの汎用報告に残るhistory counterも、今回History資源の実行証拠へ読み替えない。既存executorのHistory保持契約を維持し、成功済みの初回Scene／Compute全suiteの再認証へ拡張しない。

通常入口は `render example-webgpu --recipe view-material` → Plan／Sceneを一緒に `render check` → `render publish` → node preview。公開操作はSample READMEへ集約する。人向け`render check`も同じPlan／SceneでcanExecute=true、diagnostic0を確認した（`cli-check-v2.json`）。Source・製品の凍結照合は`source-products-v1.json`、原本と条件の集約は`completion.json`へ記録した。

## 短期費用と回収

両runとも4warm／12frameの短期計測。GPU、解像度、GPU時間とwallの対象範囲が異なるため速度比を主張しない。

| run | GPU stage中央値／p95 | wall中央値／p95 | memory peak |
|---|---|---|---|
| Windows／121×81 | .138304／.139744ms | diagnostic capture1.7001／2.9415ms | native allocation5,090,096byte |
| Browser／125×83 | .65536／.720896ms | draw32／70ms | logical5,094,004byte |

Windows GPUはreadback／diagnostic copy／host、Present／compositorを除いたstage合計で、wallは明示Capture／mapを含む。Browser GPUはCompute／guard／Forward／extract／postのtimestampで、commit copy／resolve／Present、queue gap／map／compositorを含まない。draw wallはGPU検査待ちを含む。native allocationとBrowserの論理所有量も異なる測定で、driver全体の物理使用量ではない。1080p性能や安定60の認証へ読み替えない。

正常画像readbackは両側0。Browserは通常guard receipt800byte、明示tensor診断3,174,016byte／Depth診断375,296byteを別に記録した。Windowsは作成166／回収166、live0／allocation0／poisoned=false。Browserはdispose後resource0／logical0、uncaptured GPU error0。これらは今回所有者の限定確認。

## 失敗原本と修正

`run-v2`はproduction Surfaceのinvalid sentinelがSlang WGSLでvector NaN literalへ出力され、BrowserのShader compileに拒否された。WGSL output helperをscalarだけからvec2／3／4 splatへ拡張し、同じNaN bitsをruntime bitcastで生成するよう修正した。cache recipeをv2へ更新し、既存WindowsのShader生成を維持した。

`run-v3`は失敗frameのfixtureがHDR attachment overflowから必ずNaNになると仮定していた。Sampleの`rejectFrame` Uniformでpost Colorへ明示NaNを注入する検証に変更し、最終Browser reportで旧Depth／field／View／Color／Revisionの保持と復帰を確認した。GPU有限値guardやoracleの閾値は変更していない。両runのShader／manifest／reportを失敗原本として保持する。

`windows-run-v1/report.json`と`windows-run-v2/report.json`は直接C#と保存Sceneのintent一致が失敗した。Instanceの自動random MotionIdentityで再制作のhashが変わるため、SampleだけObjectIdから固定identityを指定した。source／JSONの一致確認を緩めず、最終v3で同一Plan／Sceneと出力RGBA byte完全一致を確認した。これはMotion backend対応の追加ではない。

## 残務

2026-10-11、PreviousView／通常MeshのMotionは[次工程](render-authoring-motion-progress.md)で実装・検証を進める。この工程の凍結原本・件数を追加実装の証拠へ読み替えない。

暗黙View入力のnumerical Compute、PreviousView／Motion、Shadow／Cube／GBuffer、作者MaterialのView／custom Lighting、透明blend、WorldGrid、Bloom／FXAA、Scene差分更新、EveryFrame以外の再利用は未対応。無断fallbackや宣言のdropは行わない。

NativeAOT GPU／一般ゲームWASM、SDK同梱、他Target／Browser／GPU、全海・VFX、全root Build／旧suite、HTTPS公開、長期性能・安定60は未認証。今回の短い代表確認と正式受入を区別する。

今回のpreview processを終了し、空の一時logと終了済みPID記録を削除した（`cleanup.json`）。失敗原本、実測・Build logと次の差分Cook／Buildに使うcache、共有tools／packagesは保持する。
