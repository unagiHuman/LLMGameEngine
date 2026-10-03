# ログ出力の確保量と履歴保存

2026-10-03の追加依頼に対するWindows先行の通常開発改善。既存Telemetry schema、canonical JSON、allowlist、rate/ring上限と欠落カウンタ、Replay入力/Stateのlossless契約を維持する。正式保存点の再受入ではない。

## Telemetry

`CourseTelemetryContext`はRun/Entity/Buildの固定値を既存と同じcanonical GUID/hash条件で一度検証し、変更できない。`RecordCourseStep`は毎試行のTick/Statusを検証し、座標のInt64をprivate値型ringへ記録する。数値を公開文字列へ変換するのは独立した`Snapshot()`のexport時だけ。既存の`Record(TelemetryEvent)`も同じprivate ringへ入る。過去Tick・不正payload・rate loss・evictionの順序とaccepted/dropped/evicted/rejectedを維持する。

`WriteTo(Utf8JsonWriter)`はringを直接UTF-8へ出力し、完全Snapshot配列・一時event/observation・JSON文字列を作らない。既存sourcegen canonical JSONと全byteが一致する。公開Snapshotへ返す配列を内部ringと共有しない。

## 旧Diagnostics返信のUTF-8出力

`DiagnosticReplyWriter`は固定のprocess identityと独立コピーしたBuildFilesを保持し、毎返信のState/Frame/CheckpointとTelemetryのprivate ringを再利用writerへ直接出力する。通常返信では`Telemetry.Snapshot()`・`RunnerReply` object・JSON文字列を構築しない。公開の`RunnerReply` schema、property順序、sourcegenのescaping/null/数値出力、Int64 Raw文字列と返信の即時LF/Flushを保持する。Frame/Checkpointの入れ子は既存sourcegen metadataを使う。

実際のJSON payloadは既存の1,048,576 bytes以下、LFはその外の1 byte。完全payloadをprivate領域へ構築・サイズ検証してからstdoutへ公開し、サイズ超過／serialization失敗で途中のJSONを送らない。Utf8JsonWriterのworst-case escape予約を別の最大6×ReplyBytes＋4096 bytes内に限定し、GPU返信でもそのprivate領域を使い回す。Disposeで領域を解放する。書込みI/O失敗で既に送られたbytesの巻き戻しは行わずRunnerを失敗終了させるが、writerの内部状態は例外時もResetする。

commit-before-ackは従来どおりjournal側で維持し、UTF-8 writerの前にcommitをflushする。公開Snapshot APIと固定W20のTraversal＋記録＋Snapshot exportのベンチ作業量は変更しない。

## 旧Diagnostics Runnerのlive履歴

`live-prefix.ndjson`へepoch header、全観測State、typed telemetryの試行、commitを追記する。typed内部値はInt64で保持し、journalの64bit Rawは非.NET側の精度損失を避けるため10進文字列で出力する。初期の数値形式journalも読み取れる。各Stateを独立行へ分けるため、最大601 Stateの復元prefixへ新しいaggregateサイズ上限を追加しない。Stateは既存のexact referenceとの一致とhashを検証する。全履歴を1行に入れない。各返信前にcommitとFileStreamのmanaged bufferをflushする。Process.Kill後のOS-visible bytesからの復元が対象で、停電時のディスクdurabilityは認証しない。

`live-prefix.json`と`telemetry.json`の既存完全schemaは初期状態、Capture/Checkpoint/Reset/Restore/Exit、terminal、正常stdin EOFで保存する。通常Stepのたびには全履歴を書き換えない。最新状態の読み手は`LivePrefixJournal.Read`を使う。`Materialize`またはRunner `--recover <child-run directory>`は最後の完全commitを従来の完全JSONへ保存する。完結していない末尾の行・未commit suffixは採用せず、`IncompleteTail`を返す。完全行の破損や未知action、gap/hash/binding不一致は拒否する。

epochはReset/Restore時に分け、初回RunIdを全epochで固定する。Reset前の履歴は従来の`live-0001.json`等にも保持する。Restoreは`verified-reconstructed-prefix-plus-observed-suffix`の分類を保持し、complete reference replayと実観測prefixを混同しない。Kill/取得後のConsoleはjournalから従来の完全取得物を構成する。

## 確認

`eng/verify-log-output.ps1`は両Runtimeのcanonical境界/typed記録/コピー隔離/UTF-8同値/journal中断・binding拒否、実別processのStep・strict・Restore拒否・Reset・Kill復元・正常EOFを確認する。直接返信は公開sourcegenの全byte対照、Frame/Checkpointの入れ子と拒否返信、Int64端点、連続LF/毎返信Flush、ちょうど1MiBと1 byte超過、serialization/I/O失敗後の再利用、identity配列隔離とDisposeをCPUで確認する。GPU/可視UIは別の主要経路確認として扱う。

既存W20の固定log負荷測定は3 warmup、7交互ON/OFF sample、各20 complete replayと5%目標を保持する。測定はTraversal＋bounded event recording＋public Snapshot exportであり、JSON出力・ディスクI/Oは含まない。component allocationは同一固定Stateの32 replayの記録中のみで、context/ring構築と公開Snapshot exportは別区間。改善を全engineのzero allocationや5%達成と読み替えない。修正がperf対象を変更しない場合、先の性能原本を参照して再測定しない。
