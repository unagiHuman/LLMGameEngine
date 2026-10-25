# 作業指示：第2回評価で残ったエンジンの詰まりの改善（2026-10-25）

根拠：[第2回評価 r3 の比較分析](../artifacts/llm-minigame-eval/round2/report.md)の「次のエンジン候補」1〜6。ユーザー指示：順に engine へ実装し SDK を再公開する。

## 進め方（ルール）

- [エンジンビルドの公開・参照](../spec/engine-sdk-publication-v1.md)と[ブランチ運用](../spec/git-branch-workflow-v1.md)に従う。`engine` 先端から短命ブランチ `codex/llm-friction-fixes-v2`（新 worktree `artifacts/worktrees/llm-friction-v2`）、候補ごとに別 commit。終了後 `engine` へ `--no-ff` でマージ・push し、`engine` の作業フォルダ（`C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\worktrees\engine`）で `eng/publish-engine-sdk.ps1` を実行して再公開する。**このSDK公開（`C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\engine-sdk\` への書込み）はユーザーが許可している**。engine の作業フォルダに他セッションの未commit tracked 変更がある場合はマージせず報告。
- 評価の公平性：`eval/minigames/**` は変更しない。追加する例・説明は汎用とし、5課題や参照解答（`eval/minigame-references`）の内容を持ち込まない。
- 既存の検査・上限（解像度上限、Text 1024、InputActionMap 容量、shape 寸法、角速度 16 rad/s など）は緩めない。診断と事前検査、発見性を改善する。既存 API の互換は保つ。
- 各候補で関係する Build と代表確認。最後に公開 SDK からのゲーム生成・Build・GPU smoke を確認。

## 1. Capture・表示寸法と Profile の発見性

- 実 Device／Profile の有効な Render／Output／Capture 寸法の範囲・上限・関係を返す公開の問い合わせ API を追加し、API 索引と getting-started に載せる。
- `PIPELINE_EXTENT` に要求値と有効範囲、`PIPELINE_CAPTURE_REQUIRED` に必要な Capture 構成を含める。
- API 索引に optional 引数・設定の**実際の既定値**（例：RenderPipelineSettings の既定寸法）を出す（reflection で既定値を探さなくて済むように）。factory と Capture 戻り値（PipelineFrameCapture の公開メンバー）の最小例を付ける。

## 2. Window と Capture の分離・smoke 失敗の切分け

- GameWindow／InputActionMap を作らずに同じゲーム状態から画面取得する汎用の最小例と API の案内を用意する。
- `run-game.ps1 -Smoke` の失敗を区別できる診断にする：timeout（到達フレーム数を表示）、Surface 喪失、古い製品の起動、receipt 出力先の親ディレクトリ不在（作成するか明確なエラー）、子プロセスの失敗。
- smoke の `-Keys` で使えるキー名の一覧と、InputActionBinding の `key-*` 表現との対応・非対応を README／索引と診断に明示する。

## 3. 物理 shape の作成前検査・詳細診断

- `SHAPE_DIMENSIONS` に shape 種別・各半寸法の実値・許容範囲・単位を含める。
- shape／Primitive 物理の作成前に寸法を検査できる公開入口を用意し、`ValidateBody`／`ValidateConfiguration` の適用順（作成前／後）を getting-started に明記する。上限は変更しない。

## 4. 索引を狭く読む検索入口と template の実名

- SDK に検索入口（例：`EngineSdk/find-api.ps1 -Type <完全名|部分名> | -Category <...> | -Code <診断コード>`）を追加し、該当する型の署名・既定値・例・関連診断だけを短く返す。巨大な索引の全文読込を不要にする。getting-started の冒頭でこれを案内する。
- template の正確な path 一覧（`.cs.template` 等の実名）を README と索引に載せる。

## 5. Text・Input の制作時 preflight

- Text の 1024 上限、Measure／Fit の使い方と適用順、`UiDocument` の実メンバーを短い例へ繋げる。Text を作る前にサイズを検査できる入口を案内する。
- `InputActionMap` の容量（`ACTION_BINDINGS_LIMIT`）を事前に確認できる API と、診断に現在数・上限を含める。自動 clip や上限の緩和はしない。

## 6. 状態例への導線

- getting-started の冒頭から `examples/state-checkpoint` へ直接辿れるようにし、「Step→表示→Inspect→Save/Load」の最小接続をコード片で示す（ゲーム内容に依存しない）。生成ゲームの README からも案内する。

## 成果物

- `artifacts/engine-llm-friction-v2/report.md`：候補ごとの変更・確認・未対応、公開 SDK の id。
- commit message 末尾は `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。force push・main 更新・削除はしない。root checkout の作業ファイルは変更しない（SDK 公開先 `artifacts/engine-sdk` への書込みのみ許可）。
