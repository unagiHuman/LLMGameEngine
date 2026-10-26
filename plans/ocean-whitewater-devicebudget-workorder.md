# 作業指示書：海の泡ブランチを最新 engine へ追従させ、新方式（DeviceBudget）で白波に泡テクスチャを使う

2026-10-26 作成（Claude）。実行は Codex（reasoning effort high）。ユーザー指示：「課題を順次解決していって」「先に進めてよいよ」。

前提の記録：[洗い波の泡の進捗](tidal-foam-texture-lighting-progress.md)、[砕波の白波の進捗](breaker-whitewater-texture-progress.md)、[roller の進捗](breaker-roller-progress.md)、[エンジン上限の調査](engine-limits-unity-parity.md)（engine 側）。

## 状況

- 海の作業ブランチは repository root の `codex/tidal-foam-texture`（`be7ab46`、未 push）。基点は古い engine（`a701ed0`）。採用版の Source は `assets/showcase/tidal-cove/`（洗い波 tex6＋砕波 v3）。
- engine はその後、エンジン上限の見直し（第1段階 A〜D、第2段階 a）と lock の修正などで大きく進んだ（origin/engine `8cafabe` 以降。第2段階 b を別の Codex が実装中で、終わると origin/engine がさらに進む）。
- 白波 v1（泡テクスチャを水面の描画で使う方式）は、旧 engine では Graph の資源 129／128 で拒否された。第1段階の `DeviceBudget` で、資源数の固定上限は外れている（白波 v1 相当の構成が 4 frame 描画できることを確認済み）。
- **別セッションの容量整理で、海の作業の artifacts が消えた**：`artifacts/tidal-foam-shape-flow-20261015`（run.ps1・候補 Source・26 製品）、`tidal-foam-texture-20261025`、`breaker-whitewater-texture-20261025`、`engine-adopted-integration-20261015`、`shoreline-quality-20261012`（実写写真）。git に commit 済みの Source・計画・代表画像（`plans/images/tidal-foam-texture/`、`plans/images/breaker-whitewater/`）は残っている。`artifacts/breaker-roller-20261025` は残っている。

## GPU の排他

第2段階 b の Codex が GPU を使う確認をしている。**GPU を使う実行（撮影・Live の起動）は、`artifacts/engine-limits-phase2b-last-message.md` が存在するまで始めない**（存在を確認するまで、Compile・Source の作業だけを進め、数分おきに確認して待つ）。

## やること

git コマンドは権限を切り替えて `-c safe.directory=*` を付ける。共有の `artifacts/worktrees/engine`、`.tools`、`.cache` に書き込まない・削除しない。

### 1. 最新 engine への追従

- `git fetch origin engine` して、`codex/tidal-foam-texture` に origin/engine を merge する（第2段階 b が先に push されていたら、その後の origin/engine を使う。まだなら 8cafabe 以降の現在の先端でよい）。
- 衝突の解き方：
  - `AGENTS.md`：engine 側の新しい簡潔な構成を採り、engine 側の規則（「作業の結果は専用の進捗文書と plans/history/ に書き、AGENTS.md には現在地の1行だけを更新する」）に従って、海の現在地の 1 行を更新する。海の詳細な記録は `plans/history/ocean.md` と進捗文書へ移す。
  - `assets/showcase/tidal-cove/` など Source の衝突：engine 側の変更の意図を確認し、両方を保つ。判断できない衝突は止めて報告する。
- merge 後、tidal-cove が Compile できることを確認する。

### 2. 実行の入口を作り直す

- 消えた `artifacts/tidal-foam-shape-flow-20261015/run.ps1` の代わりに、最新 engine の Live／showcase の入口で、`assets/showcase/tidal-cove/` を実行・撮影する方法を探して整える（`eng/` の既存の play／showcase script、`spec/` の Live の契約を参照）。必要なら、追跡する script として `eng/play-tidal-cove-foam.ps1` などを追加する（固定 Camera：Close／Overview／Breaker／Scene、`-Frames`／`-CaptureEvery`／`-AnimationStep .04`、`DeviceBudget` の明示）。
- 撮影物は `artifacts/` の新しいフォルダに置く。手順を進捗に書く。

### 3. 基準の撮り直し

- 現在の採用版（洗い波 tex6＋砕波 v3）を、最新 engine で Breaker と Scene（375 frame、時刻 40／65／90／120／180）、Close（166／365）で撮る。以前の代表画像（`plans/images/`）と見た目が同等かを確認する（engine の更新で絵が変わっていないか）。変わっていたら原因を調べて記録する。

### 4. 白波に泡テクスチャを使う（DeviceBudget）

- tidal-cove の Pipeline で `DeviceBudget` を明示し、予算を明示する（白波 v1 の確認では native 4GiB／入力 64MiB を指定した）。
- 砕波 v3 の Shader 内の 3D Worley の網を、洗い波と同じ所有泡テクスチャ（R／B／A の多段 Worley）に置き換える。座標は v3 で縦縞を解消した表面上で等方な 3D 座標を引き継ぐ（3D で引けない場合は三面投影）。
- v3 の残務を直す：
  - 暗い丸い孔が規則的に並ぶ（牛柄）→ 大小が混ざった不規則な網、孔は半透明（下の水が明るく透ける。真っ黒にしない）。
  - Scene での白さ不足（芯 RGB 約 201〜206）→ 220〜235。
- 範囲（lip と前縁に限定）、無彩色の泡専用照明、Emission なしは v3 のまま維持する。
- 比較：時刻 40／65／90／120／180 で **砕波 v3（最新 engine で撮り直したもの）｜新版 の 2 列**（Breaker 全景、波頭の native 等倍 crop、Scene 全景）。洗い波（Close 166）が変わっていないことも 1 枚で確認する。
- 数値：芯の RGB と彩度、黒画素、白飛び、資源数／Pass 数、GPU stage 時間（目安）。
- 自分で画像を見て、模様（牛柄の解消）、孔の透け、白さ、範囲、遠目の見え方を「改善／変化なし／悪化」で正直に判定する。中間撮影は 3 回まで。

## commit

- `codex/tidal-foam-texture` に commit する（merge commit と、白波の変更の commit）。代表の比較画像 3〜4 枚を `plans/images/breaker-whitewater-v4/` へ縮小して入れる（各 1MB 以下）。
- **push はしない**（海のブランチはまだ push していない。push はユーザーが判断する）。
- commit message は日本語、末尾に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。

## 成果物

- `plans/breaker-whitewater-texture-progress.md` に「v4 工程（DeviceBudget と泡テクスチャ）」を追記。実行の入口の手順も書く。
- 最終報告（`-o` の last-message、最後に 1 回だけ書く）：merge の結果と衝突の解き方、実行の入口、基準の撮り直しの結果、白波の変更、比較画像のパス、判定、数値、commit hash。
