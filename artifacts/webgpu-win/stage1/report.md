# Windows WebGPU 環境の段階 1（2026-12-20）

**GravityGate の再ビルドと計算プローブは成功した。配信サイトは依存する JavaScript が2本足りず、現状のままでは起動できない。** Node でモジュールの読込失敗を再現した。ブラウザと GPU は使っていない。

## GravityGate の再ビルド

- 基点は `edc2ca04`、初回の失敗記録は `572082a3`。承認済みの Claude の変更だけを `17f58fac` にコミットした。[Program.cs 54–55 行](../../../src/Engine.WebGpu.Build/Program.cs#L54) で、ライセンスのコピー元を作業場所の `.tools/emsdk` 固定から [Set-WebGpuEnvironment が検出する EMSDK](../../../eng/private/webgpu-environment.ps1#L78) に変更した。未設定時は明示的に失敗する。
- 初回は [130.402 秒で失敗](publish.json)。[最初のエラー](gravitygate.preparing-1c571a037d124241a89d9c6c1799767a/cook.log) は `Could not find a part of the path 'C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\worktrees\webgpu-win\.tools\emsdk\upstream\emscripten\LICENSE'.`。[未完成の37ファイル](incomplete-site.json)と失敗フォルダを保持した。
- 再実行は [終了コード 0、コマンド全体 61.531 秒](publish-02.json)。内部計測 58.663 秒。初回に生成した Emscripten キャッシュを再利用した。ビルド記録の `sourceDirty=true` は実行前の Git 状態に未追跡の作業指示書があるため。追跡中のファイルに未コミットの変更はなかった。
- [全出力の一覧と SHA-256](inventory-02.json)／[実行ログ](publish-02.log)／[復元](verification/publish-restore.log)／[NativeAOT](verification/publish-nativeaot.log)／[Cook ツール](verification/publish-cook-tool.log)／[Cook](verification/publish-cook.log)。配信台帳にある38件のサイズと SHA-256、共有 emsdk と同梱ライセンスの SHA-256 が一致。WGSL は7本。台帳自身を加えて39件。台帳は出力済みファイルから作られるため、コピー漏れは検出できない。

| 再実行の出力 | 件数 | バイト | gzip 後のバイト |
| --- | ---: | ---: | ---: |
| site/Engine.Gameplay.Browser.wasm | 1 | 2,899,500 | 1,013,246 |
| site 全体（上の WASM 込み） | 39 | 3,554,250 | 1,106,893 |
| gravitygate-02 全体（site、runtime、IL、ログ、記録込み） | 57 | 7,650,698 | 2,617,440 |

gzip は GZipStream の Optimal で各ファイルを個別圧縮した合計。配信サーバーでの実測転送量ではない。

## 道具と実行条件

[工具ログ](tools.log)／[Slang の確認](slang.log)。.NET SDK 10.0.403、Slang 2026.19、Emscripten 3.1.56（同梱 Node 18.20.3、Python 3.9.2）、検証用 Node 24.13.1。NativeAOT-LLVM 本体・win-x64 コンパイラ・browser-wasm ランタイムは 10.0.0-rc.1.26357.1。共有 Slang フォルダが空のため、`SLANGC` は `..\engine-integration\.tools\slang-2026.19\bin\slangc.exe` を絶対パスで読み取り専用参照。固定版の検査は維持した。

作業場所の絶対パスを基準に `DOTNET_CLI_HOME=.cache\dotnet-home`、`NUGET_PACKAGES=.cache\nuget\packages`、`EM_CACHE=.cache\emscripten`、`DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=0`。復元元はローカルのパッケージのみ。Git と Git を呼ぶスクリプトは昇格し、内部呼び出しにも `-c safe.directory=*` を渡した。実行したコマンドを示す。再実行時には空き出力名を使う。

~~~powershell
pwsh -NoProfile -File eng/publish-webgpu.ps1 -Project src/Samples.GravityGate -OutputDirectory artifacts/webgpu-win/stage1/gravitygate-02
~~~

## GPU なしの検証と Chrome への引き継ぎ

**起動の障害**　[描画モジュールの2–3行](../../../src/Engine.Rendering.WebGpu/webgpu-renderer.mjs#L2) が静的に import する `webgpu-preparation.mjs` と `webgpu-frustum-culling.mjs` はソースにあるが、[配信処理の24行目](../../../src/Engine.WebGpu.Build/Program.cs#L24) は描画側から `webgpu-renderer.mjs` だけをコピーする。[一覧照合](verification/checks.json)と [Node の ERR_MODULE_NOT_FOUND](verification/renderer-import.log) を確認。今回承認されたライセンス修正とは別の C# 変更が必要となるため、配信処理も出力も手直ししていない。

| 検証 | 結果 |
| --- | --- |
| tests/Engine.Gameplay.Browser.Probe（既存 webgpu-cook lock、Release） | [成功](verification/coreclr.log)。60刻みで保存、20刻み追加、復元・再実行、不正保存時の保持、リセット、インラインジョブの失敗と再利用 |
| eng/verify-webgpu-runtime.cjs | [成功](verification/nativeaot-wasm.json)。配信版の実 WASM と [CoreCLR 基準](verification/coreclr.json) で状態・保存が一致。C ABI、解放、再初期化前のリセットも確認 |
| eng/verify-webgpu-*.mjs の単独 CPU・模擬デバイス検査 | [preparation 19件](verification/preparation.json)、[frame-preparation 54件](verification/frame-preparation.json)、[history-copy-reuse 40件](verification/history-copy-reuse.json) が成功 |
| eng/verify-webgpu-cpu-deformation.mjs | [失敗](verification/cpu-deformation.err.log)。[テストの layerOwner](../../../eng/verify-webgpu-cpu-deformation.mjs#L51) に host がなく [webgpu-layers.mjs 88行](../../../src/Engine.Rendering.WebGpu/webgpu-layers.mjs#L88) の owner.host.options で TypeError。GravityGate の配信漏れとは別件。未修正 |

配信サイトの設定は `webgpu-game.json` の `gravity-gate-v1`。独立 SDK ゲーム用の browser-game.json や共通描画 Plan の追加作例は今回の出力に含まれない。作業場所からの再確認用コマンドは次の通り。最後のコマンドは Claude が実行する。

~~~powershell
$d = 'artifacts/webgpu-win/stage1'
$s = "$d/gravitygate-02/site"
node eng/verify-webgpu-runtime.cjs $s "$s/Content" "$d/verification" "$d/verification-recheck"
node "$s/webgpu-renderer.mjs"
node eng/webgpu-preview.cjs $s
~~~

1. Claude は Chrome で `http://127.0.0.1:8095/` を開く。現出力では上記モジュールの 404 と「読み込み中…」のままになることが予想される。Console と Network の最初の失敗を確認する。今回の単一スレッド構成に共有メモリ用の COOP／COEP は不要。既存のローカルサーバーが WASM と mjs の MIME を指定する。
2. 配信漏れの解決後は、球と門、「開始待ち」が見え、開始後に Tick が進み、左右キーと Space が反映されることを確認する。
3. `http://127.0.0.1:8095/?verify` は保存・復元・再実行、リサイズと GPU 検証を行う。保存先は同一オリジンの localStorage。成功時は「NativeAOT／WebGPU・保存／復元の確認に成功」と Console の `ENGINE_WEBGPU_VERIFY` で status が verified、errors が空。失敗時はモジュールの 404、`engineReport.status === 'failed'`、`WebGPU device lost`、WGSL やパイプラインのエラーを記録する。描画・操作・GPU 時間は未確認。

## 計算プローブ

[Calc.csproj](calc-probe/Calc.csproj) は Numerics.Deterministic、Physics.SoftStep、Simulation.Fast の3プロジェクトを直接参照する。[共通ソース](calc-probe/Calc.cs) は描画・窓なしで以下を実行する。計算式、演算順、初期値、入力は変更していない。

- [蜂の群れ](../../../src/Engine.Simulation.Fast.Probe/Example.cs) は1万匹の中心を行順に集計して各チャンクを更新する。FastJobs の呼び出し元だけで全行を処理できるか調べるため、例の4スレッドを1に設定し64刻み実行。
- [回転する箱](../../../src/Engine.Physics.SoftStep.Probe/Example.cs) は床への落下と接触を経て、64刻み終了後に1回力積を与える。衝突解決と最適化属性付きの経路を通すため、64 Hz で128刻み実行。

| 確認事項 | 結果 |
| --- | --- |
| AutoResetEvent と FastJobs | WASM で AutoResetEvent(false) の構築・破棄に成功。FastJobs は1スレッドで全64刻みを完走。SoftStep の実行スレッドも1。複数スレッドや待ち合わせ動作は未確認 |
| AggressiveOptimization | [RunTick](../../../src/Engine.Physics.SoftStep/SoftWorld.Workers.cs#L90) から [TickProgram](../../../src/Engine.Physics.SoftStep/SoftWorld.Step.cs#L99) を通る。NativeAOT-LLVM の[コンパイルとリンク](calc-probe/publish-browser-02.log)に成功し両場面を実行。対象メソッドのコンパイル不能を示す警告・エラーなし。属性の性能効果は未評価 |
| Vector128.IsHardwareAccelerated | browser-wasm は false、win-x64 は true。今回の WASM で Vector128 のハードウェア加速は無効 |
| SHA-256 | [Windows](calc-probe/trace-win.json) と [WASM](calc-probe/trace-wasm.json) で各 Step 後の Save 全バイトの SHA-256 が64＋128刻みすべて一致。別途計測した6実行でも各最終値が一致。最初の相違点なし |

| 場面 | 最終保存バイト | SHA-256 |
| --- | ---: | --- |
| 蜂 | 280,110 | `C16ABBD7F334E1CDAC2E4A062E032C43876644672196D7B60E59D7D80AF833D3` |
| 箱 | 673 | `092685531C87D417D9C5A1B00C28B233A26322B681EFB2A3FFB76B6255EBA639` |

### 1刻みの時間（µs）

win-x64 は CoreCLR .NET 10.0.14、WASM は NativeAOT-LLVM .NET 10.0.0-rc.1.26357.1 を Node 24.13.1 で実行。各回を新規プロセスで Windows → WASM と交互に3回。各場面の Step 呼び出しを Stopwatch で測り、力積投入・保存・ハッシュは区間外。全刻みの照合は別実行。中央値は中央2点の平均、p95 は昇順で ⌈0.95 × 件数⌉ 番目。小数第2位まで表示。

| 回 | 環境 | 蜂 中央値 | 蜂 p95 | 蜂 最大 | 箱 中央値 | 箱 p95 | 箱 最大 |
| ---: | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | Windows | 126.85 | 176.40 | 4,708.80 | 5.55 | 19.60 | 32,072.20 |
| 1 | WASM | 78.25 | 123.00 | 510.90 | 16.70 | 40.10 | 1,795.60 |
| 2 | Windows | 131.20 | 235.90 | 4,964.90 | 5.50 | 13.50 | 31,562.80 |
| 2 | WASM | 61.15 | 113.10 | 695.60 | 15.95 | 38.80 | 1,724.40 |
| 3 | Windows | 132.90 | 186.30 | 4,797.60 | 5.40 | 12.50 | 33,091.20 |
| 3 | WASM | 61.35 | 115.70 | 685.50 | 16.10 | 39.10 | 1,893.50 |

[集計](calc-probe/measure-01/summary.json) と各回の rawTicks を[再照合](verification/checks.json)。全12組の最大は1刻み目。ウォームアップを除外しておらず、CoreCLR の JIT など初回の費用が入り得る。蜂の中央値は WASM が短く、箱は Windows が短かった。この小規模な2場面から長時間性能や一般的な優劣は判断できない。[各回の前後](calc-probe/measure-01/processes.json) は全12時点で dotnet 15、codex 3、node 2。ほかのプロセスは停止していない。CPU 時間の取得不可は null で、存在数から負荷は断定できない。

### 復元と再現条件

- 既存 lock のパッケージ版・ハッシュと参照関係から、新規プローブ用の固定入力だけを calc-probe に用意した。[Browser.targets](calc-probe/Browser.targets) は元の Directory.Build.targets を読み、browser-wasm の参照先ごとに専用の lock を指定する。既存 lock・固定版・数値規則は変更していない。両環境とも同じ NuGet.Config で --locked-mode により復元。
- [WASM 復元](calc-probe/restore-browser.log)後、[初回リンク](calc-probe/publish-browser.log)は同梱 Node が親ディレクトリの lstat で EPERM。昇格して同一条件のまま出力を out/browser-02 に変えて成功した。
- [Windows 初回](calc-probe/restore-win.log)は作業場所のキャッシュに Microsoft.NETCore.App.Runtime.win-x64、Microsoft.AspNetCore.App.Runtime.win-x64、Microsoft.WindowsDesktop.App.Runtime.win-x64 の 10.0.14 がなく NU1101。既存のユーザーキャッシュを読み取り元に追加し、[オフライン復元](calc-probe/restore-win-02.log)と[ビルド](calc-probe/build-win.log)に成功。ネットワークは使用していない。

再現コマンドは上記環境変数を設定した作業場所が前提。ビルド出力はコミット対象外。測定用の出力名は新しいものを指定する。

~~~powershell
. ./eng/private/webgpu-environment.ps1
$dn = Set-WebGpuEnvironment $PWD.Path
$p = "$PWD/artifacts/webgpu-win/stage1/calc-probe"
$cfg = "$PWD/src/Engine.Gameplay.Browser/NuGet.Config"
$env:RestoreSources = $env:NUGET_PACKAGES
$b = @('-r','browser-wasm','-p:RuntimeIdentifier=browser-wasm',"-p:DirectoryBuildTargetsPath=$p/Browser.targets")
& $dn restore "$p/Calc.csproj" @b --configfile $cfg --locked-mode
& $dn publish "$p/Calc.csproj" -c Release @b --no-restore -o "$p/out/browser-02"
$env:RestoreSources = "$env:NUGET_PACKAGES;C:\Users\tiger\.nuget\packages"
$env:NUGET_CERT_REVOCATION_MODE = 'offline'
$w = @('-r','win-x64','-p:RuntimeIdentifier=win-x64','-p:SelfContained=false','-p:UseAppHost=false')
& $dn restore "$p/Calc.csproj" @w --configfile $cfg --locked-mode
& $dn build "$p/Calc.csproj" -c Release @w --no-restore
$env:PATH = (Split-Path $dn) + ';' + $env:PATH
& $dn "$p/bin/Release/net10.0/win-x64/Calc.dll" -1
node "$p/run.cjs" -1
& "$p/measure.ps1" -OutputDirectory "$p/measure-02"
~~~

`-1` は全刻みの照合用 JSON を標準出力に出す。[計測スクリプト](calc-probe/measure.ps1) は同梱の trace-win.json と trace-wasm.json を基準に最終値を検査する。段階2、ブラウザでの計算、Mac との比較、ゲーム規模での統合は未実施。

## 追記（Claude、2026-12-20）：配信漏れの修正とブラウザでの確認

- [Program.cs 24–25 行](../../../src/Engine.WebGpu.Build/Program.cs#L24) で、`webgpu-renderer.mjs` が静的に import する `webgpu-preparation.mjs` と `webgpu-frustum-culling.mjs` も配信へコピーするようにした（import の閉包はこの 3 本）。
- 再 build は `gravitygate-03`、終了コード 0、53 秒。
- Claude の desktop app 内蔵ブラウザ（Chromium）で `node eng/webgpu-preview.cjs .../gravitygate-03/site` を開いた。球・床・門・ゴールが描画され、開始で Tick が進み、門の開閉が反映された。
- `?verify` は `status: verified`、`errors: []`。adapter は NVIDIA lovelace、5 shader ready、保存・復元・再実行・不正保存の保持・リサイズ復元がすべて true。GPU の段合計は中央値 0.197 ms（60 frame）。
- Chrome 本体と Safari、キー入力、長時間の動作は未確認。
