# Lantern Trail Web配布

2026-10-18追補：[共通ホストv1](code-game-host-v1.md)へ接続。通常の操作はCameraに基づく`controls`、world軸の`tick`はリプレイ用。自己検証は別ゲームinstance／メモリー保存へ隔離する。

同じ`TrailGame`・`TrailScene`・`TrailLook`をNativeAOT-LLVMでWASMへCompileし、共通WebGPU Rendererで実行する。ゲームルール・整数座標・配置・材質・CameraをJavaScriptで再実装しない。Windowsの既存CoreCLR経路とlockは維持する。

## 生成と試遊

固定.NET 10.0.401、実験版LLVM 10.0.0-rc.1.26357.1、Emscripten 3.1.56、Slang 2026.19を使用する。工具のdownloadを配布物の起動へ持ち込まない。

```powershell
pwsh -File eng/publish-lantern-trail-web.ps1 `
  -OutputDirectory artifacts/lantern-trail/my-web-build `
  -EmsdkRoot <fixed-emsdk> [-PackageCache <existing-nuget-cache>]
node eng/webgpu-preview.cjs artifacts/lantern-trail/my-web-build/site 8108 /trail/
```

`http://127.0.0.1:8108/trail/`をWebGPU対応Browserで開く。生成済みの`site`全体は移動でき、.NET・エンジンcheckout・CompilerをBrowser環境に必要としない。HTTPSへの外部公開は別操作。localhostの確認を全Browser／モバイル／公開Hostの認証へ読み替えない。

WASD／矢印・Shift、または矢印ボタンで画面方向へ移動。Spaceで停止／再開。1／2、Enter、Backspaceで昼夜のPreview／採用／Revert。保存は安定したgameIdとSave schema別のlocalStorage、Source hashは来歴情報。Captureは明示PNG取得。blur／非表示で保持・押下を解除して停止する。起動準備中と資源回収後は操作を無効にし、初期化失敗は理由を表示して所有GPU資源を回収する。

## 対象profile

Windows Planはそのまま対応済み扱いにしない。`target-diagnostics.json`に元Plan／Sceneの非対応理由を保存し、このゲームの明示代替Planを作る。独自Surface、tint、Toneは共通APIを再利用し、**Directional Shadow・Bloom・FXAAはWebでは省略**する。画面にも表示し、Windowsとの同画質は主張しない。

初期63instanceは32件ずつ2pageへ分割する。`drawPages`は共通Rendererの明示入口で、1〜4page／合計128件まで、全pageで同じCamera／Clear、Object IDは全体で一意。各pageの材質・mesh・行列を従来どおり検査する。通常の`draw`とScene Documentの32件上限を緩めない。Motion／Geometry Prepass併用は拒否する。Depthと色を一度だけClearし、全pageを同じForward Passで描画してからPostを一度実行する。通常の画素読み戻しは0、数値guard receiptは別計上。

Browser ABIは`trail_init/tick/look/camera/state/frame/save/restore/dispose`とUTF-8所有buffer。1MiBを上限とし、例外をC ABIの外へ伝播させない。Saveは既存Worldの同形式。ゲーム更新64Hz、1描画で最大8Tick。JSは入力と表示・実行状態・保存先を扱い、ゲーム判断を持たない。

## Manifestと検証

生成時にCompile入力・工具script・Shader Sourceのhashを`source-manifest.json`へ固定し、そのSource hashをWASMへ渡す。`distribution.manifest.json`は配布するJS／WASM／WGSL／Scene／Planなどの全path・bytes・SHA256を持つ。manifest自身のhashは自身へ含めない。Native debug情報、Compiler、C# Sourceはsiteへコピーしない。

Publish時に実Native WASMをNodeで動かし、CoreCLRと同じ入力列の最終状態・Save完全一致、不正入力／Save時の旧状態保持、近遠Camera各4方向を確認する。Lantern Trailは206入力、Clockwork Crossingは失敗を含む99入力。これはBrowser GPU検証の代用ではない。Browserの「ゲームを検証」はクリア・Save一致・bounded page・GPU error・Shader validationと通常Save／実行中ゲームの不変を検査する。「検証の途中失敗を試す」でも通常Saveを保持する。「状態を確認」は現在のゲーム座標・Tick・Playbackを表示する。「終了・資源回収」はWASM所有とGPU資源を解放する。

実行と画像・失敗原本・未確認は[配布進捗](../plans/lantern-trail-delivery-progress.md)へ記録する。
