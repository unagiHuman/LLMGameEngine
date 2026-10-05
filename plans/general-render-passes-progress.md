# 一般Compute・Copy PassとTarget宣言移植性の進捗

2026-10-04の「一般Passや他Targetへの拡張もよろしこ」に対応。[公開Forwardの提案](../spec/render-target-composition-proposal.md)、[長期描画設計](../spec/llm-rendering-development-architecture.md)、原計画P6/W65〜76・P7のResource/Compute/Target依存を参照した。Three.js / TSL型の公開構成を維持し、ゲーム側の数値データ制作を実GPUへ接続した。契約・制作例は[一般Pass v1](../spec/general-render-passes-v1.md)と[Target宣言移植性 v2](../spec/render-target-portability-v2.md)。

## 実装

- `StorageBuffer` / `Compute` / `Copy` / `ColorSampleBinding.Buffer`。float4 / Noneの数値Bufferを色から区別し、固定1..512各軸またはrender-relativeのextent、usage、所有権、先行producer、単一writerを検査する。数値Bufferの合計は実extentへ解決して64MiB以下。これは総VRAM予算とは別。
- 新Compute ABI `engine-storage-compute-64-v1`。型付きUV/numeric Uniform/明示Sampling/Native関数をCookし、各numeric nodeとDivideを検査する。型付きExpはfloat32範囲を超える入力をGPU intrinsicの前に拒否する。自動のpointwise Color/Depth/Viewは拒否し、異extentの明示Samplingを使う。
- 宣言extentによる実Vulkan allocation/dispatch/Sampling metadata。Copyは `vkCmdCopyBuffer` と実Transfer Barrierで実行する。未使用の互換descriptorは公開Graphの依存へ加えない。通常DrawはGPUのみで、診断時に数値Bufferを読み取れる。
- ColorPlan schema5でtyped Buffer/Compute/Copyを保存する。既存schema1〜4を読む。Recompile・現在UniformのExport・DPV2/3所有復元でもBufferを保持する。Topology Identityにはwriter/output接続・extent・usageを含み、動的Uniform値を分離する。
- Windows/Linux/Android/Quest3の公開Catalog/Profile/Capability JSONとoffline Compile。Quest3はmono宣言でありXR経路ではない。Appleは未実装Metal、Switch2はplatform SDK必須、必須XR featureは未対応という具体的診断を返す。Runtime実装はWindowsのみで、別TargetをWindowsへ暗黙変換しない。
- `RecompileTarget` は保存Package内のMaterial/Shader/Texture/fixed SPIR-Vだけを使い、新しい所有DPV2/3を出す。CLIの `target catalog / inspect / compile` は実Device queryやGPU実行を行ったことにしない。実行Rendererは実Device factsを再取得する。
- 実frameのPassから所有Package/Shader/IR nodeへの局所Inspect。Console/Sample/SDKの診断にBufferの型・extent・usageを追加した。DPV3の所有InspectにはProfileとMaterial Programの両方を出す。

## 主要経路の結果

|対象|結果|原本|
|---|---|---|
|Windows CoreCLR / NativeAOT Direct|各86検査、各7 Renderer正常回収、live/allocation0|`artifacts/general-passes/direct-v2/report.json`|
|独立CPU oracle|13×7のUV数値生成→21×13のlinear Sampling/Compute→実Copy→40×26 Scene Color消費。最大float差は生成/変換約1.19e−7、Color約4.77e−7、事前abs0.003以内。Copyの全f32 bytes一致|上記各Runtime run|
|所有復元・候補|現在UniformのExport、46,045byteのDPV3、authoring folders切断後の別Renderer画像一致。zero Divideと未使用Exp異常の候補拒否・旧warm History保持、失敗資源回収|上記各Runtime run|
|宣言・Target|owner/usage/extent/producer/writer/capability拒否、writer接続Identity、relative合計予算のnative作成前拒否、JSON5、legacy宣言、Linux/Android/Quest3再Compile、Apple/SDK/XR拒否|上記各Runtime run|
|Core Console→Sample CoreCLR / NativeAOT / SDK v2 CoreCLR|42 / 40 / 40検査、93 script検査、Package CPU8/GPU7。所有保存、Preview/full、交換・失敗保持、別PID完全復元、Buffer/構成/Device出所|`artifacts/general-passes/integration-v2/report.json`|
|Console GPU表示|3経路それぞれ1920×1080・実Present8、通常画像readback/CPU画像転送/診断0。producer Renderer28（うちGPU表示3）、consumer3を正常回収。各consumer NT9/9、export9/9/process1/1回収|各caseの `gpu-consumer-retirements.json` / `renderer-evidence`|
|既存Forward/Profile回帰 CoreCLR|従来の47検査・10 Renderer正常回収、手動/生成効果の画像一致、DPV2保存とwarm候補交換|`artifacts/general-passes/forward-regression-core/report.json`|
|CLI|Linux/Android/Quest3所有再Compile成功、`deviceQueried=false / gpuStatus=unverified`。両Runtimeの実frame→所有Compute Package/IR node Inspect成功|`artifacts/general-passes/cli/`|

Direct v2が描画実装の最終確認。後続の変更はConsole試験のMaterial Library個数前提とDPV3 Inspectの合成出力で、統合v2とCLIで確認した。全Sourceの正式保存点、全旧回帰、fresh clone、CIを追加受入した扱いにしない。

最初の `dev-run1` は未使用Expの異常が拒否されず失敗した。出力finite検査だけではGPU intrinsicの挙動に依存するため、型付きExpの入力範囲を追加して `dev-run2` とDirect v2で確認した。最初のConsole `integration-v1` は試験がMaterial Program/Bindingを2種類以上と仮定して失敗した。1Program・未割当Libraryも有効なので、宣言に応じた試験へ修正して統合v2を確認した。両失敗runは保持した。CLI初回のcapabilities filename誤指定も失敗結果を保持し、正しい宣言ファイルで3Targetを確認した。

## 日常の入口

```powershell
pwsh eng/verify-general-passes.ps1 -OutputDirectory artifacts/new-general-pass-run -Gpu -ShaderDirectory artifacts/gpu-game-view/integration-v7/shaders/a
pwsh eng/pipeline.ps1 target catalog
pwsh eng/pipeline.ps1 target compile --payload artifacts/general-passes/direct-v2/run-CoreCLR/general-pipeline.dpv3 --target-profile-json artifacts/general-passes/direct-v2/run-CoreCLR/android-profile.json --capabilities artifacts/general-passes/direct-v2/run-CoreCLR/android-declared-capabilities.json --output artifacts/new-android-offline-plan
pwsh eng/shader.ps1 frame --report artifacts/general-passes/direct-v2/run-CoreCLR/report.json --capture general --pass user-create --pipeline-payload artifacts/general-passes/direct-v2/run-CoreCLR/general-pipeline.dpv3 --node 0
```

一般PassのConsole統合は `eng/verify-development-color-pipeline.ps1` にschema5 main/alternate/failure PlanとMaterial Libraryを渡す。今回の完全な引数は統合reportのcommandsに保存した。DPV2の非圧縮・DPV3の圧縮いずれも既存512KiB payload、1MiB asset、4MiB wireを緩めていない。3つのShaderを持つ今回のfixtureは明示Material Library付きDPV3を使う。

## 続き

現段階はfloat4の2D数値Bufferと固定8×8 Compute、同extent Copy、単一Forward producer / queue / ownerの限定実装。一般Image/RW Texture、任意Buffer layout/atomic、任意dispatch、multiple Geometry/Light、alias、並列Queue、新方式/GI/反射/Volume Fog、GPU History checkpoint、Neural組合せは後続。Native関数内部の任意数式の数学的domainまで保証したものではない。

他TargetのRuntimeにはOS loader、surface/Present、lifecycle、実Device query、package/署名が必要。Quest3はOpenXR/stereo/multiview/foveation、AppleはMetal Backend/Cook、consoleは正式SDKの統合を足す。このWindowsの確認を他GPU/OS/ARM64へ転用しない。60FPS/長期性能/物理scanoutは今回測定していない。
