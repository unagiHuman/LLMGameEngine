# G7 共通Game Host・固定更新・Windows adapter

2026-10-21。G7の最初の単位として、任意のゲームclientを駆動するplatform非依存HostとWindows adapterを公開する。[契約](../spec/game-host-v1.md)／[独立DLL例](../examples/GameHostStarter/README.md)。G7全体と49カテゴリの完了ではない。

## 実装

- `Engine.Gameplay`の`GameFixedStepClock`／`GameHost`／`IGameHostClient`。表示とは独立した固定更新、bounded catchup・discard診断、成功後ack、補間率を共通化。
- 0step frameの入力を順序保持し、次のstepだけにbatchを渡す。catchupによるedge／Delta／pointerの多重適用を防ぐ。世代epoch、容量拒否、事前検証、owner thread／再入guardを持つ。
- Pause／focus喪失／0surfaceと復帰で時間・入力をrebase。callback失敗時はFaultedで停止し、clientの復旧後に明示Resetする。Hostによるclient stateの自動undoは行わない。
- Windows adapterは既存GameWindowとInput／Pointerを再利用。Stopwatchの通常駆動と明示timestampの駆動、F10終了を提供。
- 旧Development時計は公開型と診断を維持し、共通時計へ委譲。Development→Gameplay依存と3種lock、利用側7lockを更新。Console経由の既存Live.Contracts参照不足のlockも補正した。
- 使用例は実PrimitiveSceneの物理／Impulse、GPU Window、日本語HUD、自由Camera、client固有checkpointを接続。F9は実保存fileを読み戻し、復元後Host.Resetする。

## 製品と検証

限定runtimeは `artifacts/instant-game-g7-host-20261021/engine-v5/runtime`。通常G6 SDK-v3の15DLLを基準にGameplay／Platform.Windowsを変更し、Developmentを追加した16DLL。最終はGameplay／Windows／Developmentだけを3限定Buildし、各警告0・error0（3.55／22.74／23.04秒）。他13DLLは基準SDKと同byte。新しい通常SDKは未出力で、G6 SDKのmanifest・payloadは変更していない。

`eng/build-game-host-runtime.ps1`は参照をDLLへ限定して変更した3projectだけをBuildする。通常SDK出力の入口を置き換えるものではない。

CPUは `cpu-core-v3`／`cpu-native-v1`。独立fixtureのC#1file、Engine ProjectReference0・4DLL参照で、各46条件を実行した。

- 30／60／144Hzの表示に対し同じheld入力とtapから各128tick／移動128・tap1。同一のsimulation結果。
- 初回anchor、fractional remainder、未ack保持、catchup cap／discard、Pause／Resume／Reset、最大timestampでのInt128算術。
- 0stepのDown／Up・tap・Delta保留、batch順序・copy、catchup一度消費、heldとedgeの区分。
- 不正時刻／surface／pointer／snapshot、容量超過の事前拒否と状態保持。
- focus／最小化／手動Pause、復帰時の負債破棄。FixedUpdate途中失敗／Present失敗のcommit境界、明示復旧、再入・別thread拒否、1回だけのDispose。
- 旧Development APIの時計結果と診断互換。

独立Window例は `window-core-v5`／`window-native-v3`。gameのCompileはProgram／HostGame／共有PNG writerの3fileだけ、Engine ProjectReference0。CoreCLRはDLL、NativeAOTは全体ILC／linkしたexeを実行する。

|各runtime|確認結果|
|---|---|
|実表示／固定更新|180Present／138成功更新。保存復元で12tick巻き戻り、最終tick126|
|0step／複数stepの表示|102／54frame。1Present=1tickの関係を解消|
|入力／保存|実Space4回・Score4・球へのImpulse、P停止／復帰、F5保存・F9 file復元とbyte一致、不正保存1件拒否・保持|
|停止／時間上限|実focus喪失1回と復帰、停止中表示6frame、catchup cap／discard1frame。最小化はCPUで確認|
|Camera|実右dragの回転とD移動8frame、12camera pose、実近景・中間・遠景|
|通常画像転送|readback0／CPU画像転送0。PNGは明示診断captureだけ|
|回収|renderer1342/1342、presenter23/23、NT handle9/9、Font5369/5369、live／allocation0|

自己テストの時計は192000Hzの明示列で、0／1／複数更新・Pause・1秒stallを再現する。GPU／Windowと入力は実adapterで、テストのkey／mouseだけ対象HWNDへ同期送信する。通常試遊は実Stopwatchとqueue入力を使う。物理64Hz契約の検証であり、実時間60FPSや全GPU frameの性能認証ではない。

利用側のPhysicsWalk（両runtime設定）、DebugConsole（development両設定と通常Native設定）、Development.Probe、Physics.Labの7条件で`--locked-mode` Restoreが通ることも確認した（`lock-restore-v2/report.json`）。これら上流アプリ全体の再Compile／実行は今回の認証範囲へ含めない。`lock-restore-v1`の既存Live.Contracts lock不足の失敗原本は保持する。

## 見た目と比較

実1920×1080の`near`／`mouse-travel`／`middle`／`far`を確認した。近景はCamera(4,3,6)→(0,.8,0)、遠景は(10,8,15)→同target。最初の近景では強いImpulseで球が画面外になったため、軽いImpulseへ調整して3形状を近遠に収めた。照明・材質・scene・露出・runtimeの条件は同じだが、動作例なのでcaptureごとにtickは異なる。各captureのstateをPNGと対で保持する。

機能確認用の単純な3形状と床。形状・HUDとCamera移動を確認したが、shadowを無効にしており、床との接触の奥行きは弱い。写実材質・自然な接触光・海の参考品質を受理したものではない。LOD／Temporalの追加変更はない。

最終比較は `completion-v3.json`。CPU結果2組、Window保存／trace14組が全byte一致、PNG11組も全byte一致。Window metadataのhost.json／Font集計も一致。古いcapture寸法の画像は最終比較へ混ぜない。

## 原本と修正

- engine-v1はDevelopment基準DLLのパス誤り、v2は参照overrideが遅く新APIを解決できず失敗。v3／v4のAssembly参照競合はoverrideを`AssignProjectConfiguration`より前へ移し、不要なtransitive Core明示参照を外してv5で警告0へ修正。旧製品は保持。
- CPU v1は検証側がFix64の丸め値を切捨てと誤認。実APIの丸め値へ修正し、両runtimeで再確認。
- Window Core v1は自己テスト時計のswitch式の括弧不足で除算0。v2／Native v1は診断PNGへlogical window寸法を渡して縞状に保存。native framebuffer寸法へ修正した。
- Core v3の強いImpulseによる近景外の球を修正し、マウス方向変化の明示検査を追加。Core v4／Native v2のcapture state名とcheckpoint名の衝突を修正し、最終版では別fileへ保存・実fileから復元する。全て原本保持。
- NativeAOTと実Windowは、既存MSVC／Windows SDK、固定.NET、clean PATHを使って実行。既存G6 SDKのself-test focus待機／thread接続解除・同期snapshot手法を再利用した。

## 起動と残務

`pwsh -File eng/play-game-host.ps1`。Nativeは `-Runtime NativeAOT`。Space、P、F5／F9、右drag／WASD／QE、F10。新しい試遊保存先を作り、確認済み製品を使う。

次はWeb側の共通Host／WASM・Input／Audio公開、HostのSDK template統合、Hot Reload・材質／Light／LOD・Audioの残りを順次進める。全game ownerのcheckpoint・任意wall時刻入力のtick再割当・一般asset lifecycle・既存全templateのHost移行は未完了。[49カテゴリ](instant-game-capability-roadmap.md)を継続する。
