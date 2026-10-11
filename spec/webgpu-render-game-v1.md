# 汎用 Browser Render Game v1

`render-game-webgpu-v1` は、静的にコンパイルした C# `IBrowserRenderGame` と、Cook 済み共通 Render Plan／Scene／Assets を合わせる NativeAOT-LLVM Browser profile である。Sea、GravityGate、特定 Material の分岐を持たない。既存の `gravity-gate-webgpu-v1` と C ABI は維持する。

## 作者契約

`Engine.Gameplay.Browser.Runtime` の `IBrowserRenderGame.InitialState` と `Update(acceptedState, input)` を実装する。template の `Game` が静的 factory であり、Reflection、任意 DLL の動的ロード、既存 Console `IGameModule` の自動変換は扱わない。作者は更新に必要な状態を JSON-compatible な UTF-8 string に含め、Update を同じ state/input に対する純粋な計算として実装する。外部 I/O や module 内部の可変状態は rollback の対象にできない。

入力は `deltaSeconds`（finite、0～0.1）、最大32個の重複しない名前付き float、成功済み Camera／描画 frame Uniform の52 float。出力は次の bounded patch である。

| 要素 | 上限と意味 |
|---|---|
| State | strict UTF-8 1MiB、NUL禁止 |
| FrameUniform | null または52 finite float。null は成功済み Cameraを保持 |
| Instances | 最大32、既存の非zero ObjectIdへ40 finite floatを更新 |
| Uniforms | 最大96、既存 PassId／名前へ1～4 finite floatを更新 |

名前は ASCII英数／underscore／hyphen の1～64文字。ObjectId・Uniform bindingの重複を拒否する。Instances patch は mesh／material／caster／Motion identity を変更しない。Mesh、Material、Shader、Plan、owned assets は静的 `Rendering/` publication に含める。Scene交換や実行時Shader Cookはこのpatchの範囲外である。

## 成功後の受理

1. C# Prepare は入力を所有コピーし、Updateを一度だけ評価する。候補 state／tick／time と JSON を検証・所有してから公開する。
2. JS Host は C ABI の proposal を非同期処理前に所有文字列へコピーする。Camera／instance／Uniform batchを候補へ適用する。
3. `WebGpuAuthoringRenderer.drawUpdate` はbatch全体を事前検証し、Uniform変更とHistory resetを候補側へstageする。numeric receipt、GPU scope、commit検査後に描画状態を進める。
4. 描画が成功してからC# Commitする。成功Commitはmodule呼出し／JSON生成／allocationを含まず、準備済み参照とclockを交換する。

失敗時は成功済みC# state／clock、Host Camera、描画の成功済みnumeric／Historyを進めない。同じ所有候補を `draw()` でretryでき、入力やUpdateを再評価しない。`discard()` は候補だけを破棄し、次Prepareのsequenceを新しくする。古いsequence、pending中の再Prepare／Dispose、描画中のexport操作を拒否する。

NonMotion Historyは既存のfront/back二本を維持し、候補backへ初期値を書いてresetする。Motion Historyの既存private seedとreset scopeを維持する。Storage Buffer上限8、owner256MiB予算は変更しない。Native state/error textとproposal bufferを分離し、proposalは次の成功PrepareまたはDisposeまで所有する。

## 明示 Clock mapping

game root の `browser-render.json` は新規作成時に `{ "schemaVersion": 1, "clocks": [] }` となる。elapsed timeへ接続する場合だけ作者が指定する。

```json
{ "schemaVersion": 1, "clocks": [{ "passId": "simulation", "name": "time" }] }
```

指定先はPlanで宣言したscalar `HistoryClock` Uniformである。Hostは候補 timeSeconds をその値へ渡し、C#出力による同bindingの上書きを拒否する。その他のHistoryClockは作者Uniformのまま保持する。例えばGeometryMotionの `rejectFrame` はHistoryClockでも自動で時間に変換しない。C#が明示Uniform patchを返す方式も使用できる。

## Linux build／公開SDK

固定.NET 10.0.401、Slang 2026.19、Emscripten 3.1.56を使う。compilerは実験版 `10.0.0-rc.1.26357.1`、host packageはWindows x64／Linux x64を選ぶ。NativeAOT-LLVM packageは `dotnet-experimental` feedを使用する。

```bash
source /workspace/.cloud-setup/LLMGameEngine/env.sh
pwsh eng/engine.ps1 webgpu setup
pwsh eng/engine.ps1 webgpu sdk build --render-publication <successful-common-site> --output artifacts/MyBrowserSdk
pwsh artifacts/MyBrowserSdk/new-game.ps1 -Path artifacts/MyBrowserGame
# Game.cs と、必要なら browser-render.json を編集する
pwsh artifacts/MyBrowserSdk/build-game.ps1 -Project artifacts/MyBrowserGame -OutputDirectory artifacts/MyBrowserBuild
# 同じSDK wrapperを使う通常CLI入口
pwsh eng/engine.ps1 project publish --path artifacts/MyBrowserGame --target webgpu --output artifacts/MyOtherBuild
```

公開SDKは同じ実装の `Engine.Core.dll`、`Engine.Gameplay.dll`、`Engine.Gameplay.Browser.Runtime.dll`、固定local NuGet feed、template、共通executor／Browser HostとCook済み描画を含む。Gameはこの三つのILだけを参照し、EngineのProjectReferenceを拒否する。`sources/` は閲覧用snapshotで、`Content/`／`Rendering/` とともにCompileから除外する。

SDK manifestは全payloadのサイズ／SHA256／inventoryを固定し、GameのbindingはSDK manifest hashとprofileを固定する。改変・欠落・余剰・symlink・profile違いを拒否する。公開出力も全file inventoryを持つ。出力は新規directoryを使い、SDK／Game／入力publicationへ重ねない。失敗stageとログは保持する。exportはsource／publication provenanceを保存し、処理中に入力が変わった場合は公開しない。

## 確認済みと残る確認

2026-10-11の証拠は [completion.json](../artifacts/webgpu-linux/browser-host-20261011/completion.json)。CoreCLRで実C ABIを含む18項目、real JS executor＋fake deviceで592項目、実三DLL／実Cook payloadを使ったSDK scaffold／inventory／MSBuild Compile評価22項目が成功した。C#成功Commitのallocation 0、Uniform batch事前拒否、receipt／scope失敗保持、retry／discard、WASM memory viewの所有コピー、描画中Dispose拒否、解放を確認した。SDK検証のNative bytesは明示fixtureで、実行していない。

LinuxでEmscripten install／version確認とengine IL buildは成功した。実SDK exportは固定LLVM packageの303転送先でproxy CONNECT 403となり、実NativeAOT WASM publishは未確認。環境設定案へ実際の転送先を保存したが、設定案の保存は適用ではない。Review/SaveとPublish後に新規outputでexportを再試行する。

実WASMができたら次を実行する。この検証器は空WASMやSDK fixtureを拒否し、実C ABIとCoreCLRの最初のproposalの同値を検査する。

```bash
node eng/verify-webgpu-render-runtime.cjs --runtime artifacts/MyBrowserBuild/site --expected artifacts/webgpu-linux/browser-host-20261011/coreclr-first --output artifacts/MyWasmVerification
```

実GPU／画面／GPU数値／性能、Windows host、一般GameごとのAOT互換性は未確認。resizeは既存のowner再構築契約を使い、このHostはviewport変更を暗黙に受理しない。次は実WASM確認の完了、Scene reflection-probe producer、その後にSeaの共通Shader／Compute接続を進める。
