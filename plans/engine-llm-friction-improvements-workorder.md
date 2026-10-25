# 作業指示：初回評価で見つかったエンジンの詰まりの改善（2026-10-25）

根拠：[初回評価 r2 の分析](../artifacts/llm-minigame-eval/round1/report.md)の「優先する改善候補」1〜7。ユーザー指示「順番によろしく」。

## 進め方（ルール）

- [エンジンビルドの公開・参照](../spec/engine-sdk-publication-v1.md)と[ブランチ運用](../spec/git-branch-workflow-v1.md)に従う。`engine` の先端から短命ブランチ `codex/llm-friction-fixes`（新 worktree `artifacts/worktrees/llm-friction`）を切り、候補ごとに別 commit。終わったら `engine` へ `--no-ff` でマージ・push し、`engine` の作業フォルダで `eng/publish-engine-sdk.ps1` を実行して SDK を再公開する（engine の作業フォルダに他セッションの未commit tracked 変更がある場合はマージせず報告）。
- 評価の公平性：課題（`eval/minigames/**`：task.md・replay・判定器・manifest）は変更しない。SDK に追加する説明・例・索引は汎用のものとし、5 課題の解答や参照解答（`eval/minigame-references`）の内容・構造を持ち込まない（例：コイン・ピン・足場・Wave・肉の実装例を入れない）。
- 既存の検査・上限・保存契約・性能予算は緩めない（例：`RIGID_ANGULAR_SPEED` の上限値は変えない）。診断を具体化し、間違えにくい API を追加する方向で直す。既存 API の互換は保つ。
- 各候補で、変更に関係する Build と代表確認（既存の関連テスト／小さな確認）を行う。最後に通常 SDK Build（publish スクリプト経由）が通ること、生成ゲームの Build が通ることを確認する。

## 1. source-free SDK の公開 API 索引と導線（影響 5/5）

- SDK export 時に、公開アセンブリから「名前空間・型・公開メンバー署名・XML doc 要約」の機械可読索引（例：`EngineSdk/docs/api-index.json`）と、人が読める要約（`docs/api-index.md`、カテゴリ別：Scene／Camera／Input／UI・Text／Physics／Save・Inspect／Capture・Renderer）を生成して同梱する。
- SDK の README に「最初に読む」導線を追加：ゲームの基本構成（Step→表示→Inspect→Save/Load の流れ）、主要 API の入口、診断コードの調べ方、起動・Build の方法。
- source（`sources/`）や参照解答を配布物へ戻さない。

## 2. 共通の起動入口（影響 5/5）

- SDK に `run-game.ps1`（例：`-Project <csproj> [-Runtime CoreCLR] [-Smoke -Frames N] [-Keys ...]`）を追加。固定 dotnet host・shaders・製品パスを SDK から解決し、PATH の dotnet に依存しない。`-Smoke` は N フレーム実行して正常終了と exit code を返す（入力キー列を任意で与えられる）。
- `new-game.ps1` で生成したゲームの README に起動方法を記載。PATH の古い dotnet で起動した場合は、固定 host を案内する明確なエラーにする。

## 3. UI・入力の診断（影響 UI 3/5・入力 2/5）

- Text：`TEXT_LAYOUT_OVERFLOW`／`TEXT_OPTIONS` の診断に、違反した field 名・値・上限（必要寸法と与えられた寸法など）を含める。必要寸法を事前に測る公開 API（measure）と、作者が fit／wrap／明示 clip を選べる選択肢を用意（既定で黙って切り捨てない）。
- Input：`InputActionState` の Active／Pressed／Released と Held の対応を XML doc と API 索引に明記。よくある誤り（存在しない `Held` など）を API 索引から引けるようにする。
- UI 型の名前空間をドキュメントの入口から辿れるようにする。

## 4. 物理 profile の事前検査と診断（影響 1/5＋参照でも再現）

- `RIGID_ANGULAR_SPEED`、`STABILIZATION_V19_*`、`BODY_STATE_WORLD_PROFILE_UNSUPPORTED` などの診断に、実値・上限・該当 body・対応 profile／組合せを含める。
- World／body 作成時に profile と body 設定の組合せを事前検査する公開 API（例：validate）を追加し、profile 別の上限・組合せ表を API 索引／README に載せる。上限値自体は変更しない。

## 5. Renderer 構築 API（直接 1/5）

- `ForwardRenderer` の settings／pipelinePaths を対で渡さないと作れない点を、間違えにくい形にする（例：既定 Renderer 用と明示 Pipeline 用の factory／オーバーロード、または両方を持つ型）。既存コンストラクタは互換のまま残す。
- `PIPELINE_ARGUMENTS` の診断に、どちらが null か・必要な対・最小構築例への案内を含める。

## 6. Scene instance／transform の診断（直接 m5）

- `SCENE_BUILDER_OBJECT_ID`、`INSTANCE_INVALID` 等の診断に、instance 名・objectId・違反理由（重複／0／非有限／逆行列不能など）を含める。自動 objectId を使う既存の typed API を API 索引から案内する。

## 7. 共通の状態・保存の例（5 本に共通）

- SDK に汎用の最小例（ゲーム内容に依存しない、例えば「動く箱と得点」程度）を追加し、同一 Step から表示・Inspect・Save/Load を作る構成、前フレームの入力（押下端）や phase の保存の仕方を示す。既存の Spawn／Character／Wave／Camera 例への索引を API 索引に入れる。5 課題に似た題材は使わない。

## 成果物

- `artifacts/engine-llm-friction/report.md`：候補ごとの変更・確認結果・未対応点、公開した SDK の id。
- 公開 SDK の `current.json` 更新（publish スクリプト）。
- commit message 末尾は `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。force push・main 更新・削除・root checkout の変更はしない。
