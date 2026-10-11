# 汎用 Browser Render Game v1

`render-game-webgpu-v1` は、静的にコンパイルした C# `IBrowserRenderGame` と、Cook 済み共通 Render Plan／Scene／Assets を合わせる NativeAOT-LLVM Browser profile である。Sea、GravityGate、特定 Material の分岐を持たない。既存の `gravity-gate-webgpu-v1` と C ABI は維持する。

## 作者契約

`Engine.Gameplay.Browser.Runtime` の `IBrowserRenderGame.InitialState` と `Update(acceptedState, input)` を実装する。template の `Game` が静的 factory であり、Reflection、任意 DLL の動的ロード、既存 Console `IGameModule` の自動変換は扱わない。作者は更新に必要な状態を JSON-compatible な UTF-8 string に含め、Update を同じ state/input に対する純粋な計算として実装する。外部 I/O や module 内部の可変状態は rollback の対象にできない。

入力は `deltaSeconds`（finite、0～0.1）、最大32個の重複しない名前付き float、成功済み Camera／描画 frame Uniform の52 float。出力は次の bounded patch である。

| 要素 | 上限と意味 |
|---|---|
| State | strict UTF-8 1MiB、NUL禁止 |
| FrameUniform | null または52 finite float。null は成功済み Cameraを保持 |
| Instances | 最大4096、Sceneが明示したcapacity以内。既存の非zero ObjectIdへ40 finite floatを更新 |
| Uniforms | 最大96、既存 PassId／名前へ1～4 finite floatを更新 |
| MeshUpdates | 最大128、合計16MiB。固定index上の32byte little-endian ForwardVertex stream、vertexCount、不変indexSha256を所有する |

名前は ASCII英数／underscore／hyphen の1～64文字。ObjectId・Uniform binding・MeshIdの重複を拒否する。Instances patch は mesh／material／caster／Motion identity を変更しない。MeshUpdatesは既存MeshのvertexCount／index SHA256を維持し、有限のposition／normal／UVだけを更新する。Material、Shader、Plan、owned assets と初期Mesh/indexは静的 `Rendering/` publication に含める。Scene交換、可変topology、実行時Shader Cookはこのpatchの範囲外である。proposal上限32MiBは、input／stateの1MiBとは別である。

## 成功後の受理

1. C# Prepare は入力を所有コピーし、Updateを一度だけ評価する。候補 state／tick／time と JSON を検証・所有してから公開する。
2. JS Host は C ABI の proposal を非同期処理前に所有文字列へコピーする。Camera／instance／Uniform batchを候補へ適用する。
3. `WebGpuAuthoringRenderer.drawUpdate` はbatch全体を事前検証し、Uniform変更とHistory resetを候補側へstageする。numeric receipt、GPU scope、commit検査後に描画状態を進める。
4. 描画が成功してからC# Commitする。成功Commitはmodule呼出し／JSON生成／allocationを含まず、準備済み参照とclockを交換する。

失敗時は成功済みC# state／clock、Host Camera、描画の成功済みnumeric／Historyを進めない。同じ所有候補を `draw()` でretryでき、入力やUpdateを再評価しない。`discard()` は候補だけを破棄し、次Prepareのsequenceを新しくする。古いsequence、pending中の再Prepare／Dispose、描画中のexport操作を拒否する。

NonMotion Historyは既存のfront/back二本を維持し、候補backへ初期値を書いてresetする。Motion Historyの既存private seedとreset scopeを維持する。CPU固定topology Motionの旧World頂点は、前成功streamから現在三角形上で補間する。候補描画が失敗しても旧streamは交換しない。Native state/error textとproposal bufferを分離し、proposalは次の成功PrepareまたはDisposeまで所有する。

共通作者容量の `Standard`／`Extended` は既存契約を維持する。明示 `BoundedComposition` は作者Pass32、Geometry／History等を含むgraph40、Storage Buffer24、History4、descriptor96を上限とし、Storage Buffer論理予算256MiBを維持する。このprofileだけWebGPU候補front/back、GBuffer、History、Motion、arenaを含むowner予算を2GiBとする。1080pの実海はprivate候補Color等だけでも旧256MiBを超えるため、preflightは必要bytesと選択した上限を報告する。低解像度への暗黙変更やWindows予算の変更は行わない。deviceのstorage binding／buffer／attachment上限と実allocationの成功も別途必要である。

## 元Live sourceからの共通出版

CoreCLR source exporterは元 `IRenderLiveModule.Frame(0)` と `Compose` を実行し、公開Shader IR／Compute／History／Material Field／Geometry／Layer別layout／Shadow／owned Textureを共通Planへ写す。内部capture packageは未Compile宣言であり、GPU Assetアクセスとproduct exportを拒否する。Windows SPIR-VをWebGPU製品として流用せず、後続 `render publish` が同じIRをSlangでWGSLへCompileする。

```powershell
pwsh eng/engine.ps1 render export-source --manifest <live.json> --configuration <owned-values.json> --output artifacts/SourceCommon
pwsh eng/engine.ps1 render publish --plan artifacts/SourceCommon/plan.json --scene artifacts/SourceCommon/scene.json --target webgpu --output artifacts/SourceSite
pwsh eng/engine.ps1 webgpu sdk build --render-publication artifacts/SourceSite --output artifacts/SourceSdk
pwsh artifacts/SourceSdk/new-game.ps1 -Path artifacts/SourceGame
pwsh artifacts/SourceSdk/build-game.ps1 -Project artifacts/SourceGame -OutputDirectory artifacts/SourceBuild
```

manifestは既存Liveの完全修飾typeと最大16 source filesを指定する。optional configuration JSONは環境名→string/nullを固定する。省略した宣言キーはexport時のprocess環境値（未設定ならnull）を所有する。literal、const-string、literal/constを渡す単純helperのgetterを解析し、実行時に構築する未宣言keyは拒否する。元sourceのgetterだけを `RenderBuildConfiguration.GetEnvironmentVariable` へ機械変換し、raw／prepared SHA256と変換数をreceiptへ記録する。source gameの算法を別fixtureへ置換しない。

生成Gameは同じ作者C#を静的にCompileし、shippingでは最小 `Engine.Rendering.Live.Contracts.dll` とengine ILを参照する。CoreCLR compiler assembly／Roslyn／動的DLLロードをSDKへ入れない。WASM初期化時にcapture-only Composeを一度実行して作者Parametersのhandleを初期化し、毎候補で同じFrame／SetViewCamera／全Parametersを呼ぶ。Cameraは作者Frameの値が既定で、明示Host modeだけ外部Cameraを使用する。owned configurationは各呼出しscopeで戻し、game再初期化で他gameの設定を消さない。

`source-export-receipt.json` のstatus=captured／published=falseはビルド成功を意味しない。`desktop-probes/` は1/60、2/60、3/60、1、8秒のCamera52値、全Uniform、全Instance、CPU vertex streamを含み、実WASM同値検証の入力にできる。有限floatは絶対＋相対1e-5、固定index SHA256は完全一致を比較基準とする。実WASM、Browser GPU、画面、性能の結果は個別の実行artifactへ記録する。

2026-10-11の実海source検証では、未変更の16 sourceとgetter変換後のCoreCLR出力が5clockで完全一致した。一方、実NativeAOT WASMのCPU頂点法線は絶対＋相対1e-5の基準を一部超え、最大差4.0591e-5だった。Windows／WASMの `MathF.Atan2` は同じ実lobe template入力で1ulp異なる。位置差は最大9.5368e-7、UVとindexは一致し、各Runtime自身の位置から元のCross／accumulate／NormalizeをCoreCLRで再計算すると全法線bitが一致した。描画Build成立とCPU浮動小数同値は別の受入項目であり、MathF／算法の置換や許容値変更でこのfailureを成功扱いにしない。[限定した進捗と原本](../plans/webgpu-ocean-source-progress.md)を参照する。

同日の `codex/webgpu-ocean-local-20261011`／Build-v6は、[実Chrome154・Intel gen-12lpの1080p](../artifacts/OceanLatest/browser-v6/report.json)で17項目、58 WGSL module／54 pipeline、Moving Cameraと固定topology泡／History／Motion、失敗候補保持・retry・全回収を確認した。[80stepの8秒進行](../artifacts/OceanLatest/browser-cycle-v6/report.json)も成功し、1／4／8秒の実画像を保存した。最終WASMは数値failureのBuild-v2とbyte一致し、そのfailureを保持する。論理GPU受理容量約1.52GB、owner上限2GiBの重い構成で、凍結frameの4warmup＋12sampleはGPU中央値462.291ms、60FPS未達。低容量device／mobile対応やVulkan画質同等をこの確認から主張しない。再現コマンドと画像は上記進捗、最終製品と残務の集約は [completion.json](../artifacts/OceanLatest/completion.json) に記録する。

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

公開SDKはgame profileに必要な同実装のengine IL依存closure、固定local NuGet feed、template、共通executor／Browser HostとCook済み描画を含む。通常の純更新gameはCore／Gameplay／Browser.Runtimeの三DLL、source gameはRendering／Vulkan制作helper／最小Live.Contracts／Browser.AuthoringRuntime等も参照する。Gameは配布ILを参照し、EngineのProjectReferenceを拒否する。`sources/` はAI／人間が読む対応snapshotで、`Content/`／`Rendering/` とともにCompileから除外する。source gameの作者 `RuntimeSources/` は静的game Compileに含める。

SDK manifestは全payloadのサイズ／SHA256／inventoryを固定し、GameのbindingはSDK manifest hashとprofileを固定する。改変・欠落・余剰・symlink・profile違いを拒否する。公開出力も全file inventoryを持つ。出力は新規directoryを使い、SDK／Game／入力publicationへ重ねない。失敗stageとログは保持する。exportはsource／publication provenanceを保存し、処理中に入力が変わった場合は公開しない。

## 確認済みと残る確認

2026-10-11の証拠は [completion.json](../artifacts/webgpu-linux/browser-host-20261011/completion.json)。CoreCLRで実C ABIを含む18項目、real JS executor＋fake deviceで592項目、実三DLL／実Cook payloadを使ったSDK scaffold／inventory／MSBuild Compile評価22項目が成功した。C#成功Commitのallocation 0、Uniform batch事前拒否、receipt／scope失敗保持、retry／discard、WASM memory viewの所有コピー、描画中Dispose拒否、解放を確認した。SDK検証のNative bytesは明示fixtureで、実行していない。

LinuxでEmscripten install／version確認とengine IL buildは成功した。実SDK exportは固定LLVM packageの303転送先でproxy CONNECT 403となり、実NativeAOT WASM publishは未確認。環境設定案へ実際の転送先を保存したが、設定案の保存は適用ではない。Review/SaveとPublish後に新規outputでexportを再試行する。

実WASMができたら次を実行する。この検証器は空WASMやSDK fixtureを拒否し、実C ABIとCoreCLRの最初のproposalの同値を検査する。

```bash
node eng/verify-webgpu-render-runtime.cjs --runtime artifacts/MyBrowserBuild/site --expected artifacts/webgpu-linux/browser-host-20261011/coreclr-first --output artifacts/MyWasmVerification
```

実GPU／画面／GPU数値／性能、Windows host、一般GameごとのAOT互換性は未確認。resizeは既存のowner再構築契約を使い、このHostはviewport変更を暗黙に受理しない。次は実WASM確認の完了、Scene reflection-probe producer、その後にSeaの共通Shader／Compute接続を進める。
