# 公開Target・Profileの宣言移植性 v2

2026-10-04。対象はRenderTargetCatalog、公開Profile／Capabilityの所有JSON、宣言factsによる既存Planの再Compileと所有DPV2／3保存。LLMと人間が同じScene／Material／Shader／一般Buffer Passを保持して、Targetへの適合と不足を機械可読で確認するための契約である。

実Device上のGPU実行・Present・実機認証・性能測定は別の受入である。本書は他Targetの実機動作や実測値を主張しない。既存[公開Forward構成 v1](render-target-composition-v1.md)のWindows限定Profileを、この宣言移植性の範囲で拡張する。

## Catalog・Device・認証の分離

|情報|意味|情報だけでは確定しないこと|
|---|---|---|
|Target|制作側が指定する出力先のstable ID|GPUの形式・機能・速度|
|OperatingSystem|Catalogに登録したOS経路。Quest3の経路はAndroid|OS上のloader／surface／XR adapter完成|
|Backend|そのProfileが要求する実装契約ID|別Backendへの自動変換|
|CompilerImplemented|登録経路の宣言を現在のGraph／Cook製品へ適合検査できる|対象OSでのGPU実行・Present|
|RuntimeImplemented|エンジンに対象経路の実行adapterがある|指定実機・driver・Runtimeでの受入完了|
|Capability facts|queue、形式、limits、実装ID等の宣言／query snapshot|factsの真正性・最新性・対象実機の認証|
|実行観測・認証|特定Source／製品／OS／Deviceを対象とした別の証拠|他Device・他Source・長期性能への一般化|

RenderTargetCatalog.All／Get(target)は不変descriptorを返す。CompilerImplementedとRuntimeImplementedはエンジン側の登録状態であり、GPU名から推測しない。VerificationStatusはno-target-certification-implied。現在の表はGPU製品仕様表ではない。

|Target|登録Backend|宣言Compile|Runtime統合|現在の不足|
|---|---|---|---|---|
|windows|vulkan-forward-v1|対応|対応|指定実機・条件の確認は別|
|linux|vulkan-forward-v1|対応|未統合|Linux loader／Present adapter|
|android|vulkan-forward-v1|対応|未統合|Android loader／lifecycle／surface adapter|
|quest3|vulkan-forward-v1|mono宣言のみ対応|未統合|Android adapter／OpenXR、stereo等|
|ios|metal-forward-v1|未実装|未統合|Metal Backend／Cook／platform adapter|
|macos|metal-forward-v1|未実装|未統合|Metal Backend／Cook／platform adapter|
|switch2|platform-sdk-forward-v1|SDK必須として拒否|未統合|許可されたplatform SDK／Backend|

Linux／Android／Quest3の宣言Compileは現在のVulkan Forward／SPIR-V契約との適合検査である。対象OS向け実行ファイル、アプリpackage、surface、署名、XR sessionを生成したことにはならない。Quest3の既定Profile IDはquest3-mono-lightまたはquest3-mono-standard。片眼表示やXR head trackingの実装済みという意味でもない。

Appleでは登録BackendをMetalとして明示し、現在のCompileはTARGET_BACKEND_NOT_IMPLEMENTEDで拒否する。Vulkanへの書き換えやportability adapterを暗黙に採用しない。未登録のBackendを要求するとTARGET_BACKEND_UNSUPPORTED。Switch2はTARGET_PLATFORM_SDK_REQUIRED。既知TargetのProfileを保存・Inspectできることと、Compileできることを区別する。

## Profileと要求

~~~csharp
var linux = RenderTargetCatalog.Profile("linux", standard: true);
var authored = new RenderTargetProfile(
    "game-android-light", 2, "android", ["forward-v1"],
    backend: "vulkan-forward-v1",
    requiredFeatures: []);
File.WriteAllText("android-profile.json", RenderTargetProfileJson.Write(authored));
~~~

ProfileはID／版／Target／Backend／有効実装候補／RequiredFeaturesを所有する。不明Target、重複実装／feature、不正な版・識別子、配列上限を拒否する。返却配列やconstructor入力の変更で保存済みProfileを変えられない。

通常の表現要求は既存RenderRequirementが持つ必須／任意と作者が許す候補順に従う。omitは明示された任意要求のみで許可する。ProfileはTarget名を理由に独自Shader、一般Compute、Buffer Copy、Texture Binding、History Storeを削除・置換しない。RecompileはProfileが管理するBloom／Tone／FXAAを組み直す。

RequiredFeaturesは一般の実装候補と別の必須feature宣言である。現在、multiview-v1、foveation-v1を含む未実装featureはTARGET_FEATURE_UNSUPPORTED。Capability JSONに同名featureを宣言してもBackend実行pathが生まれることはない。唯一登録したexternal-gpu-sharing-v1はWindowsかつExternalGpuSharing=trueが必要で、不足はTARGET_FEATURE_UNAVAILABLE。これはWin32共有の適合factsであり、任意のPresent／XRを保証するものではない。

新しいBackend／featureは対応コード・Cook契約・同期・寿命・必要な検証を接続してから登録する。作者が未実装BackendをProfile JSONへ書くことは、その実装を追加する操作ではない。

## 宣言factsと実Device再確認

RenderDeviceCapabilitiesの公開constructorはdry Compile用の宣言を作る入口であり、既定Originはdeclared。今回Targetと所有Featuresを追加した。既定Targetは旧呼び出しと同じWindows。実装ID、features、数値limitsは保存されるが、保存物の記述は署名されたhardware証明ではない。

~~~csharp
var facts = new RenderDeviceCapabilities(
    "declared Android requirements", "1.3",
    graphicsQueue: true, computeQueue: true,
    hdrColorAttachmentSampled: true, depthAttachmentSampled: true,
    colorTransferOutput: true,
    maxColorAttachments: 8, maxStorageBufferRange: 128u * 1024 * 1024,
    maxComputeWorkGroupInvocations: 1024, maxPushConstantsSize: 256,
    depthFormat: "D32_SFLOAT", externalGpuSharing: false,
    target: "android");
~~~

この例の数値は制作側の宣言であり、Android端末から取得した測定ではない。RenderTargetCatalog.ValidateCompilation(profile, facts)はTarget／Backend一致、必須feature、queue・形式・最低limitsを検査する。対応実装IDを書くだけで不足limitsを回避できない。Target不一致はTARGET_CAPABILITY_TARGET_MISMATCH、Backend不一致はTARGET_CAPABILITY_BACKEND_MISMATCH、数値／形式等の不足はTARGET_DEVICE_INCOMPATIBLE。

実RendererのCapabilitiesは選択physical device／queue／形式／limitsから生成し、Origin=device-query、Target=CurrentHostTargetを持つ。保存Planを実行する際はこの実Rendererのfactsへ再照合する。作者のCapability JSONをその代わりに渡さない。

公開constructorでもOrigin="device-query"という文字列を指定できる。文字列自体は真正性の証明ではない。ValidateExecutionという公開検査関数へ作者が作ったfactsを渡して成功した場合も、実Deviceをqueryしたことにはならない。権威ある実行境界はRenderer内部のselected-device queryと再確認である。

実行時はquery由来、保存Target／Backend、登録Runtime、host OSを照合する。不一致はTARGET_EXECUTION_REQUIRES_DEVICE_QUERY、TARGET_EXECUTION_TARGET_MISMATCH、TARGET_EXECUTION_BACKEND_MISMATCH、TARGET_RUNTIME_NOT_IMPLEMENTED、TARGET_EXECUTION_HOST_MISMATCH。既存のDepth形式変更／保存選択変更も拒否し、Deviceに合わせて独自Passを黙って減らさない。別Deviceへ移す場合は作者が明示Recompileする。

## JSON版と所有保存

Standalone Profile JSONはschemaVersion=1で、次の閉じたfieldを持つ。

~~~json
{
  "schemaVersion": 1,
  "id": "game-linux-light",
  "version": 1,
  "target": "linux",
  "backend": "vulkan-forward-v1",
  "implementations": ["forward-v1"],
  "requiredFeatures": []
}
~~~

RenderTargetProfileJson.Parse／Load／Writeで読み書きする。UTF-8容量上限64KiB、浅い構造、unknown／重複field、配列上限を検査する。CapabilityはRenderTargetCompositionJson.ReadCapabilities／LoadCapabilities／WriteCapabilitiesで読み書きする。Capability JSONも閉じたfieldを使い、Targetとfeaturesを保存する。

ColorPlan内のComposition宣言はversion=2に更新し、ProfileのBackend／RequiredFeaturesとCapabilityのTarget／Featuresを保存する。旧version=1は元のWindows／Vulkan解釈で読める。Standalone Profileのschema版、ColorPlanのschema版、Compositionのversion、DPV payloadの版は別である。一般Buffer PlanのColorPlan schema5を、Composition version2の別名として扱わない。

DevelopmentPipelinePackage.RecompileTarget(profile, declaredCapabilities)は公開の所有再Compile入口で、GPU Deviceを作らない。

~~~csharp
var owned = DevelopmentPipelinePackage.Load(File.ReadAllBytes("pipeline.dpv3"));
var profile = RenderTargetProfileJson.Load("linux-profile.json");
var facts = RenderTargetCompositionJson.LoadCapabilities("linux-capabilities.json");
byte[] candidate = owned.RecompileTarget(profile, facts);
File.WriteAllBytes("linux-pipeline.dpv3", candidate);
~~~

元の所有DPV2／3からMaterial／Program Library／Cook済みShader／Texture／UI／effectsを再所有保存し、authoring folderや合成されたPackagePathへfallbackしない。一般Bufferの形式・extent・usage、Compute／Copyの接続、独自Color Shader、Sampling、History宣言／initial／Store、保存された現在Uniformを保持する。Planの静的IdentityはTarget／Backend／Profileによって変わり得るが、Uniform値変更だけでShader再Cookを要求しない。

ここで保持する現在Uniformは入力Packageに保存された値である。別の生存Rendererにだけ反映した最新値を自動取得しない。Renderer側の更新を保存する制作側は既存ExportColorPipeline()等の保存入口を先に使う。

GPU History pixels、native handle、frame途中の資源状態は保存しない。別Rendererではcold initialから再蓄積する。既存DPV2／3の512KiB上限、DPV3の展開8MiB、Visual asset／wireの予算を引き継ぐ。Compile成功は候補の実GPU有限性、実Present、資源回収の成功を示さない。

## CLIと局所Inspect

入口はeng/pipeline.ps1。以下はartifacts/general-passes/direct-v2/run-CoreCLRの保存入力を使うコマンド例であり、本書作成時に再実行したことを示さない。出力先には未作成のdirectoryを指定する。

~~~powershell
pwsh eng/pipeline.ps1 target catalog
pwsh eng/pipeline.ps1 target inspect --target-profile-json artifacts/general-passes/direct-v2/run-CoreCLR/linux-profile.json --capabilities artifacts/general-passes/direct-v2/run-CoreCLR/linux-declared-capabilities.json
pwsh eng/pipeline.ps1 target compile --payload artifacts/general-passes/direct-v2/run-CoreCLR/general-pipeline.dpv3 --target-profile-json artifacts/general-passes/direct-v2/run-CoreCLR/linux-profile.json --capabilities artifacts/general-passes/direct-v2/run-CoreCLR/linux-declared-capabilities.json --output artifacts/general-passes/offline-linux-from-v2
pwsh eng/pipeline.ps1 inspect --payload artifacts/general-passes/offline-linux-from-v2/pipeline.dpv3
~~~

target catalogはTarget／OS／Backend／compiler・runtime状態／不足経路を返す。target inspectは既知の未実装TargetもInspectでき、factsがあればcompileCompatibleと具体的compileDiagnosticを返す。Inspectのstatus=passedは診断を取得した意味で、未実装BackendのCompile成功ではない。

target compileは所有入力を公開APIで再Compileし、所有pipeline.dpv2／pipeline.dpv3、profile.json、capabilities.json、composition.json、report.jsonを保存する。composition.jsonは宣言Inspectであり、authoring依存を持つ実行用ColorPlanの代用品ではない。reportはdeviceQueried=false、gpuStatus=unverifiedと、供給factsを使ったoffline操作であるscopeを明記する。CapabilityのOriginが保存物にdevice-queryと書かれていても、このCLIが新規queryを行ったとは表示しない。

既存authoring Buildには--target-profile-json <profile.json> --capabilities <facts.json>を組で渡せる。この組はoffline Recompile。既存--target-profile windows-standard|windows-lightは実Deviceをqueryする従来入口であり、両指定を混ぜない。wrapperは共通Build製品を準備するが、offlineコマンドの処理はGPU実行を行わない。

実frameのCook製品・IRノード出所は別の局所Inspectへ接続する。

~~~powershell
pwsh eng/shader.ps1 frame --report artifacts/general-passes/direct-v2/run-CoreCLR/report.json --capture general --pass user-create --pipeline-payload artifacts/general-passes/direct-v2/run-CoreCLR/general-pipeline.dpv3 --node 0
~~~

この操作は保存Graphの実Pass Shader SHAと所有Packageを照合し、IR型／意味／依存／定数／元Sourceを返す。所有PlanのIdentityと保存frame全体の真正性を同一視しない。通常描画のGPU転送やSimulation操作を増やす検査ではない。

## 次のRuntime統合

他OSではloader、platform surface／Present、lifecycle、必要なpackage／署名／SDK、選択Deviceのqueryを実装する。Quest3のstereo／multiview／foveationは対応featureとOpenXR実行契約を追加する。AppleではMetal BackendとCook／資源・同期・Shader契約の接続が必要になる。

これらは今回の共通Scene／Material／Shader／一般Pass／Resource／Profileを入口として足す。Profile名やOS分岐で独自Passを削除する制作経路へ戻さない。実装状態はCatalog、実機受入は対応する進捗と実行証拠へ分けて更新する。

接続Source: [Target Catalog](../src/Engine.Rendering.Vulkan/RenderTargetCatalog.cs)、[Composition](../src/Engine.Rendering.Vulkan/RenderTargetComposition.cs)、[所有Package](../src/Engine.Rendering.Vulkan/DevelopmentPipelinePackage.cs)、[CLI](../src/Engine.Rendering.PipelineProbe/DevelopmentPipelineCommands.cs)。関連契約: [公開Forward v1](render-target-composition-v1.md)、[長期描画設計](llm-rendering-development-architecture.md)。
