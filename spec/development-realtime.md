# 開発Consoleの固定Tick再生

2026-10-02のユーザー依頼「毎Tickの描画・画像転送・検証待ちを改善」に対応する通常開発の追加範囲。原計画の受入条件や既存保存点は変更しない。

## 実行方式

- ConsoleはStopwatchの経過時間を整数演算で64Hzの必要Tick数へ変換する。描画のfloat値をSimulationへ戻さない。
- 新しい`advance`要求は1〜16 Tick。Runnerの同じ所有スレッドで全Tickを順番に処理し、最後の状態だけを描画・転送・公開する。描画スレッドは追加しない。
- 入力、raw物理、pending、各Tickのcommand journalを保持する。goalや有限入力の終端で短いバッチになった場合は実際の進行数を返す。0 TickならConsoleは自動再生を停止する。
- 遅れたTickを捨てない。最大16 Tickずつ追いつき、遅延の最大値をInspectorに表示する。Playで新しい時間区間を開始し、Pause/再ビルド中は時間を進めない。再生を続ける編集操作では処理中だけ時計を止め、既存の遅れを保持する。
- Pauseは進行中のバッチ完了後に適用する。CaptureとRestartはConsoleが現在保持するAccepted Snapshot/frameの組を使用する。

## 記録と失敗

最終バッチの完全なSnapshot、状態hash、画像・depth・object IDの対応検証は残す。毎Tickの同じ検証やRunnerでのbefore/reply/after全量重複保存を省き、`advance-*.json`には進行数、前後のTick/hash、Build/Source/epoch、FrameKey、timingを保存する。Consoleの最終返信には完全なSnapshot/frameを保存する。旧`tick`/`step`、明示操作の記録は維持する。

バッチの候補検証失敗では全バッチを公開しない。単独Tickを順次Commitする場合と失敗時の保存範囲が異なる。native描画・資源操作後の不確実な失敗は、既存の停止方針に従う。

Runnerの`last-snapshot.json`は最後の明示操作の状態であり、常に最新の再生状態ではない。live復元には最新のConsole Accepted Snapshotまたは明示的な`snapshot`/`capture`要求を使用する。

## 今回の確認

`eng/verify-realtime.ps1`で単独Tickとの完全な状態・履歴一致、Dataの初回適用、goal/入力終端、上限・拒否時保持を両Runtimeで確認する。`-Gpu`では実際の可視Win32 Consoleと別Runnerで再生、Pause、Capture、Texture更新、再ビルドと最新状態復元を確認する。`-SdkV2`は生成ゲームのCoreCLR経路も追加する。

計測は固定Simulation TPSと新しいフレームを描いたWM_PAINT回数を区別する。64HzのSimulation目標と60FPSの表示目標は別。モニターの実Present FPS、長時間の性能、他GPU/CPU/Platformは今回の計測で認証しない。表示は引き続き完全な画像転送を伴うため、60FPS達成をこの変更だけで保証しない。
