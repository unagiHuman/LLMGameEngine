# 作業指示：ミニゲーム評価の校正と隔離実行（2026-10-25）

前工程：[評価基盤](llm-minigame-eval-harness-workorder.md)、[評価計画](llm-3d-minigame-evaluation-plan.md)。ユーザー指示「すすめて」により、初回のLLM評価runの前提を整える。エンジン利用は[公開済みエンジンビルド](../spec/engine-sdk-publication-v1.md)（`C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\engine-sdk\current.json` の `sdk`）を使い、SDK v5や source を使わない。

作業ブランチ：`engine` の先端から `codex/minigame-calibration`（worktree `artifacts/worktrees/minigame-calibration`）。完了後に `engine` へ `--no-ff` でマージして push する（engine の作業フォルダに他セッションの未commit **tracked** 変更がある場合は、マージせず push した枝だけ報告）。root checkout は変更しない。削除・force push・main 更新はしない。

## A. 参照解答による判定器の校正

1. 5課題それぞれの参照解答（`task.md` の仕様どおりに遊べる最小の実装。3D表示・操作説明・UI を含む）を作る。
2. **評価対象から隔離する**：参照解答は `engine` に入れない。専用ブランチ `eval/minigame-references`（`engine` から分岐、マージしない）に `references/<id>/` として commit・push する。評価用 Workspace・`eval/`・`engine` のどこにも参照解答のファイルや path を置かない。
3. 公開済みエンジンビルドから harness の Prepare で作った Workspace へ参照解答を入れ、`Build`→`Check`→`Finish` を通す。Purpose に `Calibration` を追加して評価runと区別する（集計で別扱い）。
4. 全5課題で全 case 合格を確認する。合格しない場合：
   - 参照解答の誤り → 参照解答を直す。
   - 判定器・replay・task.md の誤り（仕様どおりの実装でも到達不能、矛盾、過剰に厳しい等）→ 評価開始前の修正として、新しい版（manifest の version を上げ、全 hash を再計算）にし、旧版と失敗原本・理由を残す。期待値を「通るまで」緩めない。仕様の意図と矛盾しない修正だけ行う。
   - エンジン（公開 SDK）の不具合・不足 → [公開ルール](../spec/engine-sdk-publication-v1.md)どおり `engine` から別の短命ブランチで修正しマージ・push・`eng/publish-engine-sdk.ps1` で再公開してから校正をやり直す。修正内容は「評価前に見つかったエンジンの詰まり」として報告に記録する。
5. GPU がある場合は各参照解答で `-Gpu` の Capture 検査も行い、代表画面 PNG を `artifacts/llm-minigame-eval/calibration-v1/<id>.png` に保存する（画質の受理ではない）。
6. 校正後の 5 本の負例確認（`eng/verify-eval-minigame.ps1`）も公開済みエンジンビルドで再実行する。

## B. 評価agentの隔離実行

目的：評価対象の LLM agent が書けるのは自分の Workspace だけにし、判定器・manifest・SDK・参照解答を変更できないようにする。判定は agent 終了後に管理者側で行う。

1. `eng/eval-run-agent.ps1 -Task <id> -RunId <name> [-Model <model>] [-TimeLimitMinutes 60]` を作る。動作：
   - harness の Prepare で新しい Workspace（`artifacts/llm-minigame-workspaces/<RunId>/<id>`、浅い path にすること：SDK 相対参照のため 260 文字上限に注意）を作る。
   - Workspace 内に agent 用の `README-AGENT.md`（task.md、公開 SDK の使い方、Workspace 内でだけ使える `build.ps1`／`selfcheck.ps1` の説明）を置く。`selfcheck.ps1` は保護領域の判定器を**読み取り専用で**呼び、結果を Workspace 内へ書く（自己確認用。正式判定ではない）。呼出回数を Workspace 内に記録する。
   - `codex exec --sandbox workspace-write --skip-git-repo-check -C <Workspace> --json -o <protected>/last-message.md "<prompt>"` で agent を起動する。prompt は task.md と README-AGENT.md を読んで実装するよう指示する短い ASCII 文。モデル・reasoning effort・制限時間を引数で受け、`result.json` に記録する。agent の JSON event 出力（transcript）は保護領域に保存する。
   - 終了（または制限時間超過で停止）後、管理者側で harness の `Build`→`Check`→`Finish` を実行する。`HumanIntervention` は既定 `No`、token は agent 出力から取得できれば記録し、無ければ null と理由。agent の selfcheck 回数・Build 回数・所要時間・変更量を `result.json` に追加する。
2. 書込み制限の確認：sandbox 下で agent から (a) Workspace 内のファイル作成・`build.ps1` での Build が**できる**こと（NuGet cache 等の書込み先が Workspace 外だと失敗するので、必要なら Workspace 内へ向ける）、(b) 保護領域・`eval/`・SDK・repository 内の他の場所への書込みが**拒否される**ことを、`codex sandbox` 等で agent 無しに再現確認する。結果を報告に記録する。
3. 実 LLM agent による評価runは**この工程では実行しない**（次工程で別途実行する）。ただし runner の通し確認として、agent の代わりに「参照解答をコピーするだけのダミー」を同じ sandbox 内で動かし、Prepare→（ダミー）→Build/Check/Finish→集計が end-to-end で通ることを確認する。このダミー結果は Purpose=Calibration とする。

## 非目標

- 実 LLM agent の評価run、画質・性能の受理、課題の追加。

## 成果物

- `artifacts/llm-minigame-eval/calibration-v1/report.md`：各課題の校正結果（合否・直したもの・判定器の版変更とその理由）、見つかったエンジンの詰まり、sandbox の書込み可否の確認結果、runner の通し確認、未確認事項。
- `plans/llm-3d-minigame-evaluation-plan.md` の手順を runner 前提に更新。
- commit message 末尾は `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。
