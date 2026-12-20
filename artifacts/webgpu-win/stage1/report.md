# Windows WebGPU 環境の段階 1（2026-12-20）

**GravityGate のビルドは 130.402 秒で失敗した（終了コード 1）。** NativeAOT-LLVM の WASM と WGSL 7 本は生成された。配布物にライセンスを同梱する C# の処理で停止したため、指示書の「段階 1・2」に従い、修正と後続の実行は行っていない。

## 失敗点

[最初のエラー](gravitygate.preparing-1c571a037d124241a89d9c6c1799767a/cook.log) は次の通り。

~~~text
Could not find a part of the path 'C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\worktrees\webgpu-win\.tools\emsdk\upstream\emscripten\LICENSE'.
~~~

[環境設定の 78–81 行](../../../eng/private/webgpu-environment.ps1#L78) は親をたどって emsdk を検出し、EMSDK に設定する。実際に共有の `C:\Users\tiger\UnityProj\LLMGameEngine\.tools\emsdk\upstream\emscripten\LICENSE` は存在する。一方、[Cook の 54 行目](../../../src/Engine.WebGpu.Build/Program.cs#L54) はリポジトリ直下の `.tools` を固定で参照する。ここでコピーが失敗し、[呼び出し元の 45 行目](../../../eng/publish-webgpu.ps1#L45) が `WebGPU Cook failed` を返した。C# の参照先を変更するかは次の判断事項。作業場所に `.tools` を作らず、検査・lock・版・ソースは変更していない。

## 条件と記録

- `codex/webgpu-windows` の `edc2ca04`。SDK 10.0.403、Slang 2026.19、Emscripten 3.1.56（Node 18.20.3、Python 3.9.2）、Node 24.13.1。NativeAOT-LLVM 本体・win-x64・browser-wasm は全て 10.0.0-rc.1.26357.1。[工具の出力](tools.log)／[Slang の確認](slang.log)。
- 共有 Slang フォルダは空だったため、既存の `SLANGC` に `..\engine-integration\.tools\slang-2026.19\bin\slangc.exe` の絶対パスを指定し、読み取り専用で利用した。固定版の確認に成功した。
- `DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=0`。作業場所からの絶対パスで `DOTNET_CLI_HOME=.cache\dotnet-home`、`NUGET_PACKAGES` と `RestoreSources` は `.cache\nuget\packages`、`EM_CACHE=.cache\emscripten`。ローカルのみで既存の両 lock を使用した。Git は昇格し、スクリプト内も `-c safe.directory=*` を渡す設定で実行した。

~~~powershell
pwsh -NoProfile -File eng/publish-webgpu.ps1 -Project src/Samples.GravityGate -OutputDirectory artifacts/webgpu-win/stage1/gravitygate
~~~

[実行結果](publish.log)／[コマンド全体の時間](publish.json)／[復元](gravitygate.preparing-1c571a037d124241a89d9c6c1799767a/restore.log)／[NativeAOT](gravitygate.preparing-1c571a037d124241a89d9c6c1799767a/nativeaot.log)／[Cook ツールのコンパイル](gravitygate.preparing-1c571a037d124241a89d9c6c1799767a/cook-tool.log)。

| 失敗時点の部分出力 | バイト | gzip 後のバイト |
| --- | ---: | ---: |
| Engine.Gameplay.Browser.wasm | 2,899,500 | 1,013,245 |
| site 内の 37 ファイル（WASM 込み） | 3,543,159 | 1,103,313 |

[一覧と計測値](incomplete-site.json) は各ファイルを GZipStream の Optimal で個別に圧縮して合計した。失敗時のフォルダはローカルに保持。ライセンス、webgpu-payload.json、build-receipt.json が揃わず、完成版の容量は未確定。

## 未確認事項

- 段階 1 の 3・4 は未実施。Node 検証・Chrome・GPU 実行なし。計算プローブは作成していない。AutoResetEvent と FastJobs の 1 スレッド実行、AggressiveOptimization 付き計算のコンパイル、Vector128 の有効性、両環境の状態ハッシュ一致はいずれも未確認。交互 3 回の時間・プロセス記録はない。
- Claude 向けの確認先はビルド成功後の完成版に限る。現時点では下記の配信元は未生成。既存の [配信スクリプト](../../../eng/webgpu-preview.cjs) と [画面処理](../../../src/Engine.Gameplay.Browser/web/main.mjs) に基づく手順で、今回は実行していない。

~~~powershell
node eng/webgpu-preview.cjs artifacts/webgpu-win/stage1/gravitygate/site
~~~

Chrome で `http://127.0.0.1:8095/` を開き、Gravity Gate の球と門、開始待ち表示を確認する。開始後に Tick が増え、左右移動・Space での門の開閉が反映されること。自動確認は `http://127.0.0.1:8095/?verify`。画面の「NativeAOT／WebGPU・保存／復元の確認に成功」と Console の `ENGINE_WEBGPU_VERIFY` の status が verified、errors が空であることを確認する。起動できません、engineReport.status が failed、WebGPU device lost や検証エラーの出力があれば失敗として記録する。