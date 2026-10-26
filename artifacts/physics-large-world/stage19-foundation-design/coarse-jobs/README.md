# 粗いworker：確認済み・通常採用見送り

作成時の `manifest.json`／`design.md` は未Build時点の凍結記録。実行結果は `../../stage19-coarse-jobs-v1/` のcompletion／原本／identity／reviewへ保存した。178sourceの両Runtimeで全Save・全focused verify bytesと失敗回収は一致したが、密集箱の時間利益が不足し、productionを19.2b受理済み177sourceへ復元した。

重複するengine／probe全文コピーは削除した。`tracked.patch` が二つのsource差分を保持し、`wiring.patch` がProgram／focused helperの接続を保持する。現在の受理済みsourceから再構成する場合は、mixed CRLF contextを考慮して以下を用いる。

```powershell
git apply --ignore-space-change --check artifacts/physics-large-world/stage19-foundation-design/coarse-jobs/tracked.patch artifacts/physics-large-world/stage19-foundation-design/coarse-jobs/wiring.patch
git apply --ignore-space-change artifacts/physics-large-world/stage19-foundation-design/coarse-jobs/tracked.patch artifacts/physics-large-world/stage19-foundation-design/coarse-jobs/wiring.patch
```

dry runのみ実施済み。CLIは `coarse-jobs-verify`／`coarse-jobs-cost`、helperは `-Probe CoarseJobs`。再実験には新しいOutputDirectoryを使い、凍結した原本を上書きしない。通常経路への接続済み・安定64Hzの認証と読み替えない。
