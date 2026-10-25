# 日本語UI用の配布SDK profile — v1

2026-10-19。`scene-ui`／`scene-ui-v1`／template schema12を追加し、従来のscene-game-v1／scene-window-v1を維持する。実結果は[工程進捗](../plans/instant-game-text-sdk-progress.md)で管理する。これは公開契約であり、Build・GPU・配布先での認証は個別のreportを確認する。

profileはscene-window familyを再利用する。直接ProjectReferenceの定義はGameplay.Scene／Platform.Windows／Rendering.Vulkanの3本、配布先は従来と同じ11 engine DLLを明示Referenceする。ゲームCompileはProgram／SceneGame／Pngの3file。新しいaggregate bundleやengine SourceのCompileを要求しない。SDK manifest、package feed、Source snapshotとhash guardは[共通SDK契約](binary-game-sdk-v1.md)を継承する。

```powershell
pwsh -File EngineSdk/new-game.ps1 -Template scene-ui -Name MyUi
pwsh -File EngineSdk/build-game.ps1 -Project MyUi
pwsh -File EngineSdk/build-game.ps1 -Project MyUi -Runtime NativeAOT
# Produced CoreCLR DLL:
dotnet <product>/MyUi.dll EngineSdk/shaders <new-run> --self-test
```

Programは日本語のText Cook／TextAssetCache、TEXTA001保存と共通AssetCache hit、UiDocument／UiInteraction、既存PointerInteraction／LogicWorld、Window／Presenterを組み合わせる。Button、Focus、disabled／取消、Anchor、HUD、UI外の3D選択とCameraを含む。入力とUI transient stateを含む全game checkpoint／完全再生の契約にはしない。入力記録・再生の既存例はscene-windowを使える。

固定shaderにui-overlay.vert.spv／ui-overlay.frag.spvと実reflectionを追加する。従来のforward／shadow／opaque UIを保持し、同じ固定Slang／SPIR-V1.3の独立a/b buildとhash照合を行う。使うgameは明示OverlayShadersを指定する。

Source-free consumer検査は`eng/verify-ui-sdk.ps1`。非Source payloadだけをcheckout外へコピーし、空NuGet cache・SDK内feedから生成して両runtimeをBuildし、実Win32 messageで各40Presentと7Capture、文字cache、Button／Logic、resize／Camera、回収を確認する。engine Source／ProjectReference0とgame Compile3の評価も記録する。UIのrenderer対応Target、Font環境と未対応機能は[UI契約](ui-widgets-v1.md)／[Text cache契約](text-cache-v1.md)を継承する。
