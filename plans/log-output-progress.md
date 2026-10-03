# ログ出力の改善（2026-10-03）

ユーザー追加依頼「それぞれ対応してください」に対し、Previewのまとめ書き、Telemetryの文字列化遅延、旧Runnerの履歴差分保存を実装した。Windows先行の通常開発であり、正式保存点の受入とは区別する。仕様は[Previewログ](../spec/development-preview.md)と[Diagnosticsログ](../spec/log-output.md)。

## 実装

- Previewの要求・返信metadata・Runner観測は、接続ごとに3本のNDJSONへ追記する。原本のbyte範囲と順序をreceiptへ記録し、借用metadataは64KiB以下の所有bufferへコピーする。容量/追記中250msとstrict操作・拒否・失敗・Kill・終了境界でFlushする。最初4 Color、完全Snapshot/Capture/ReloadとIPC即時Flushは維持する。
- Telemetryの固定Run/Entity/Buildは一度検証した不変contextを共有し、毎試行のTick/Status検証と同じrate/ring/countersを使う。座標はprivate値型ringでInt64のまま保持する。公開Snapshotの独立exportとcanonical UTF-8直接出力を使い分ける。共有JSONの64bit Rawは文字列で出力する。
- 旧Diagnostics Runnerは全観測StateとTelemetry試行を差分追記し、各返信前にcommitをFlushする。従来の完全JSONは初期・strict・terminal・正常終了時に構築する。Kill/取得/CLI `--recover`は最後の完全commitから全履歴を復元し、未commit suffixを明示する。復元prefixを個別State行へ分け、追加aggregate上限を導入しない。epoch間のRun固定、State/hash/bindingと従来のreference/observed分類を保持する。

## Diagnosticsの確認

[修正後v4](../artifacts/diagnostics/log-output-20261003-v4/report.json)で両Runtime CPU各18項目、script25項目成功。既存canonical境界108観測、Int64端点と旧numeric読取り、publicコピー隔離、直接UTF-8同値、未commit/不完全末尾/異なるRun/破損の拒否を確認した。実別processのStep、全56 terminal State、Checkpoint、Restore拒否、Resetの旧epoch保存、強制終了後seq9/epoch3の全State復元、正常stdin EOFを確認。担当Source22ファイルは前後変更0（一覧SHA256 `87c8ce625cd85d8efb087a324e9089cd50fa21bd944314b788d518e93865cec4`）。

|固定W20条件|記録のみ確保量・1,792試行|総合log overhead|5%目標|
|---|---:|---:|---|
|CoreCLR|585,728 → 1,024 bytes|12.3928%|未達|
|NativeAOT|585,728 → 1,024 bytes|−0.2949%|今回の測定内で達成|

component確保量はcontext/ring構築と公開Snapshot exportを含まず、全engineのzero allocationを主張しない。総合測定は元の3 warmup・7交互ON/OFF・各20 complete replayとSnapshot exportを保持し、JSON/ディスクI/Oは含まない。Nativeの負値は測定ノイズを含み、高速化保証ではない。Coreの5%未達はBacklogに保持する。Core性能は[v2原本](../artifacts/diagnostics/log-output-20261003-v2/suite-coreclr/report.json)、Nativeは[v3原本](../artifacts/diagnostics/log-output-20261003-v3/suite-nativeaot/report.json)を参照し、journalだけの後続修正では再測定していない。

失敗も保持する。v1は制限下NuGet auditのNU1900で確認未開始。v2はCore CPU/実Kill確認と性能取得後、正常EOFのharnessがCRLFを送る不具合で失敗。v3はharness・prefix行分割・Run固定後に両Runtime成功。v4はRaw文字列出力後の確認。異なるSource/runを同じ成功runへ混ぜない。

## Previewの確認

[Preview主要run](../artifacts/development-console/preview-logs-20261003-v1/report.json)は成功。両Runtime CPU各61項目、実GPUのSample両Runtime/SDK v2 CoreCLR主要操作各29、継続各10、script156項目を確認した。全要求/返信/観測の順序・byte locator・Run/Build/State/frame対応と最初4 Color、拒否時の保持、Pause/Capture/実再Build/失敗保持、全Tick履歴と別process完全復元を確認。12 Rendererの正常Dispose live0、Fence/copy/map完了も確認した。goal112のGameState/Color SHAは3経路とも前回と一致（[要約](../artifacts/development-console/preview-logs-20261003-v1/goal-and-dispose-summary.json)）。

|5秒warmup＋55秒計測|Previewログファイル・前回→今回|全保存行・今回|TPS|平均WM_PAINT/秒|最小5秒窓/秒|100ms超間隔|
|---|---:|---:|---:|---:|---:|---:|---:|
|Sample CoreCLR|11,295 → 3|11,094|64.009|61.54|58.99|0|
|Sample NativeAOT|11,268 → 3|11,142|64.002|61.82|59.59|0|
|SDK v2 CoreCLR|11,166 → 3|11,088|63.983|61.38|59.28|0|

全行は各Previewの要求/返信/観測の3行分で、間引いていない。ファイル数には最初4 Colorとstrict保存物を含めない。前回preview-buffers-v1と今回の別runではbatch数が異なるため、全行数の違いを欠落と扱わない。3本を継続して開くことで毎Previewのファイル作成・開閉を省いた。書き込み呼出回数の99.97%減や全engineの同率高速化とは呼ばない。

55秒のConsole累積確保量はCoreCLR159,484,312→152,924,376、Native160,160,448→154,036,480、SDK157,700,360→152,647,832 bytes（約3〜4%減）。Runnerは1,170,479,312→1,134,359,056、1,173,551,992→1,141,093,696、1,157,439,152→1,131,692,528 bytes（約2〜3%減）。今回のGen2はConsole0/1/1、Runner29/27/29。これも履歴対照であり、単独要因の厳密な因果効果を証明しない（[比較原本](../artifacts/development-console/preview-logs-20261003-v1/comparison.json)）。

平均60回/秒は全経路で超えたが、全5秒窓の60目標は3経路とも未達。表示速度の向上は断定しない。最大画面間隔64.01/64.16/65.34msで100ms超は今回0。完全wire最大3,840,182/3,836,781/3,839,886 bytesは既存4MiB以内。固定64Hz・全履歴・完全Snapshot/hash/Color契約と性能目標を維持した。

主runは基点HEAD `57f115f`上の変更を含むBuild、SourceScope `7c10ea8c400092a7fcc223837208108fbd853b1a4fc20a84675f2604c9132343`。終了後505 Source fileの照合で変更0を確認した（[範囲付き確認](../artifacts/development-console/preview-logs-20261003-v1/source-after-check.json)）。Diagnostics v4は別担当Source22件の確認であり、このGPU全Scopeと同一認証と扱わない。

予備CPUで継続writerを標準File.ReadLinesから読めないWindows共有競合を検出し、FileShare.ReadWriteの専用readerへ修正した。修正後CoreCLRのwriter/journal61項目が成功。予備Source bindingはsyntheticで、後続の実SourceScope付き主要runと区別する。

## 制約と日常確認

Preview診断ログは最大64KiBの未Flush末尾が外部からのprocess終了で失われ得る。Consoleの明示KillはConsole側ログを先にFlushする。書き込み失敗後は曖昧なbytesを再書き込みせず失敗扱いにする。不完全行を完全receiptと扱わない。Replay入力/全State/完全Checkpointのlossless契約は維持し、OS-visible Flushを停電durabilityと呼ばない。

`eng/verify-preview-logs.ps1`（実GPU/生成ゲームは`-Gpu -SdkV2`）と`eng/verify-log-output.ps1`を使う。新しい依存、GC設定、物理/描画所有thread、性能目標は変更していない。全旧回帰・fresh clone・hosted CI・全保存物監査/ZIP・正式保存点、物理Present・無期限・他Targetは今回追加していない。
