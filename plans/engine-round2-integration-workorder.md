# 作業指示書：GPU2・ビルド高速化・見た目の部品を engine へ統合する（2026-11-11）

ユーザー指示「GPUは使えるようにして、ビルド高速化、検討。」「1よろ」「足して実装へ」の統合。engine の変更は `engine` へ入れて SDK を公開するというユーザーの規則（`spec/engine-sdk-publication-v1.md`）に従う。**Codex は 1 区切りずつ行い、報告を書いて止まる。**

## 統合するもの

| 順 | branch と commit | 主な内容 | 先に読む報告 |
|---|---|---|---|
| 1 | `codex/build-speed` `8abdd63` | SDK 検査 receipt、試行用 Shader と配布の拒否、常駐 `dev-game.ps1`、cache の予算 | `artifacts/engine-build-speed/stage3/report.md`、`stage2b/report.md` |
| 2 | `codex/gpu2-default` `970ec63` | Forward と画像 UI の GPU2、`WaitForFrameSlot`、present-wait、template は GPU1 既定＋`--gpu2` | `artifacts/engine-gpu2-default/stage5/report.md` |
| 3 | `codex/visual-parts` の **`c73d257` まで** | 意味型の宣言、`CoastalWaterPreset`、Forward の opt-in FXAA、SDK 固定 Shader 契約 v2 | `artifacts/engine-visual-parts/stage1c/report.md` |

`codex/visual-parts` は区切り 1d の作業が同時に進んでいる。`c73d257` より先の commit は入れない。その worktree には触らない。

## 守ること

- 型・所有権・保存・資源寿命・History の契約、診断コード、baseline、性能予算を緩めない。既定の絵を変えない。
- 共有の `artifacts/worktrees/engine` には書かない。`games/cmp-A-1`、`cmp-B-1`、`sdk-cmp` にも書かない。git は権限を上げて `-c safe.directory=*` を付ける。
- GPU を開く処理（Shader の Cook、起動、撮影、検証）は、すべて `artifacts/breaker-swash-r4/gpu.lock` を持って行う。他の lock があるときは 30 秒ごとに待つ（消さない）。
- dotnet の全 process に `DOTNET_NOLOGO=1`、`DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`、`DOTNET_GENERATE_ASPNET_CERTIFICATE=false` を設定する。Windows、証明書、電源の設定は変えない。
- commit の題は日本語、末尾に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。branch の削除はしない。
- 既存の run の出力を上書きしない。各実行は新しい出力先へ。

## 区切り R1：手元で統合して確かめる（push しない）

1. `origin/engine` を fetch し、先端を記録する（2026-11-11 時点で `e4fba5d`）。進んでいれば、その上で行う。
2. 隔離 worktree で（`artifacts/worktrees/engine-integration` が clean なら再利用）、`origin/engine` から短命の branch `codex/round2-integration` を作り、上の順に `--no-ff` で merge する。
3. **衝突と境界：** 両方の変更を保つ。特に次を確かめる。
   - `ForwardFrame.cs`／`UiOverlayGpu.cs`／`PipelineProbe`：GPU2 の画像 overlay と Forward の FXAA の順序（FXAA の後に明示 overlay）。GPU2 で FXAA を使ったときの同期と資源寿命。
   - `export-binary-sdk.ps1`／`BinarySdkBinding.cs`：SDK の receipt に固定 Shader 契約 v2 の file が正しく含まれ、欠落を拒否すること。
   - `SpirvAsset.cs`：iteration の目印の走査と、固定 Shader の検査が両方働くこと。
   - `getting-started.md`、`AGENTS.md`：両方の内容を残す。
4. **確認（変更と統合に直結する範囲）：**
   - 対象の `eng/verify-*.ps1`（各 branch の報告が使った確認のうち、衝突に関わるもの）。
   - tidal-cove の既定画像の hash が `d66bb2fad2d688008248d3f673b8d79d7db9184abb561bd257377b4a26dec053` と一致。
   - 統合した source から隔離した場所へ SDK を出力する（公開しない）。その SDK で短いパスに新しいゲームを作り：Build・Cook・起動が既定（GPU1）と `--gpu2` で通る。既定の画像が区切り前の template の基準と一致する。
   - `dev-game.ps1` で Shader を 1 回変更して Reload し、壊れた変更で旧世代が保たれる。試行用の世代を Release の入口が拒否する。
   - `examples/coastal-water` を SDK から作り、Build・撮影が通って資源が回収される（`geometry-validate.comp.spv` を使う経路）。
   - `--gpu2` と FXAA を同時に使う組合せを 1 回（画像と資源回収）。
   - NativeAOT を短いパスで 1 回（`--gpu2` を含む）。
5. **報告：** `artifacts/engine-round2-integration/R1/report.md`（日本語）。衝突の解き方、確認の結果、未確認のもの。最後のメッセージは `artifacts/engine-round2-integration-last-message-R1.md` に、日本語で、最後にだけ書く。**ここで止まる。** push・公開はしない。

## 区切り R2：初回起動を直して engine へ入れ、公開する（2026-11-11、Claude の指示）

R1 の報告（`artifacts/engine-round2-integration/R1/report.md`）を読んだ。統合は受け入れる。ただし、新しいゲームで `dev-game.ps1` の最初の起動が失敗する問題は、公開の前に直す。新しいゲームを作って最初に打つ command が失敗するのは、普段の入口として成り立たないため。統合後に測る B-2 にも直接影響する。

1. **`dev-game.ps1` の初回起動：** restore が作る `packages.binary-coreclr.lock.json` を入力変更と判定して `GAME_DEV_INPUT_CHANGED` になる。入力の基準を restore の**後**に取るか、最初の session で生成された lock file だけを基準に取り込む形にする。lock file の照合そのものは外さない。確立した lock file を後から変えたら、従来どおり入力変更として扱う。確認：公開する形の SDK から短いパスに新しいゲームを作り、`dev-game.ps1` が 1 回目で起動する。そのまま Shader を変更して Reload が通る。確立後に lock file を変更すると検出される。
2. **報告の訂正：** R1 報告の gpu2-default の完全 hash が崩れている（`970ec63a9fab96bb07aec2fb79fa8fe2fc02`）。実際の `git` の値に直す。
3. **engine へ入れる：** `origin/engine` を fetch し、進んでいればその上で行う。`codex/round2-integration` を隔離した worktree で `engine` へ `--no-ff` で merge し、push する。`engine` 以外の branch は push しない。`codex/tidal-foam-texture` は push しない。共有の `artifacts/worktrees/engine` には書かない。
4. **公開：** 隔離した detached worktree から `pwsh -NoProfile -File eng/publish-engine-sdk.ps1`。`artifacts/engine-sdk/current.json`、SDK の manifest、`origin/engine` の commit の一致を確かめる。
5. **公開した SDK で確認：** `current.json` の `sdk` の `new-game.ps1`／`build-game.ps1` で短いパスに新しいゲームを作り、次を 1 回ずつ。Build と起動（既定、`--gpu2`）、`dev-game.ps1` の初回起動と Shader の Reload、NativeAOT の Build。これは確認であり、正式受入ではない。
6. **文書：** `plans/` の進捗（GPU2、ビルド高速化、見た目の部品）と `plans/history/`、`AGENTS.md` の「現在地」を 1 行ずつ更新する。AGENTS.md の衝突で 2 行になった所を整理する。作業指示書の未 commit の分（`plans/engine-gpu2-default-workorder.md`、`plans/engine-build-speed-workorder.md`、`plans/engine-visual-parts-workorder.md`、この文書、`plans/threejs-comparison-round2-plan.md`）を main checkout から写して commit してよい。他のセッションの未追跡の `plans/engine-*-workorder*.md` は入れない。
7. **報告：** `artifacts/engine-round2-integration/R2/report.md`（日本語）、最後のメッセージは `artifacts/engine-round2-integration-last-message-R2.md` に、日本語で、最後にだけ書く。Backlog：実 device loss、present-wait 非対応の device、B の Reload 接続、一般の C# Shader の Reload、ロジック変更の再起動の時間、コースティクスの弱さ、WebGPU の沿岸作例。**ここで止まる。**

## 区切り R3：見た目の 1d を入れて公開し直す（2026-11-11、Claude の指示）

見た目の区切り 1d（`artifacts/engine-visual-parts/stage1d/report.md`、`codex/visual-parts` の `04c0ae0`）を読んだ。画質は未受理のままだが、前進している。R2 で公開した SDK の `examples/coastal-water` は、約 10 秒で画面が黒くなる不具合を持っている（泡の入力が float の丸めで 1 を超える）。B-2 の測定の前に、この修正を公開版へ入れる。

1. `origin/engine` を fetch する。短命の branch `codex/round3-integration` を隔離 worktree で作り、`codex/visual-parts` の `04c0ae0` を `--no-ff` で merge する。それより先の commit は入れない。
2. **泡の範囲外入力の案内：** `CoastalWaterPreset` を通さず泡の部品を直接使う作者は、同じ黒化に当たる。作者向けの文書（泡の API の doc comment と SDK の文書のどちらか、探しやすい方）に、入力を `Saturate` すること、範囲外だと History を通じて画面全体が壊れることを 1 文書く。泡の入力検査そのものは変えない。
3. **確認（直結する範囲）：** tidal-cove の既定画像の hash `d66bb2fad2d688008248d3f673b8d79d7db9184abb561bd257377b4a26dec053`、新しいゲームの既定画像の hash `0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a`、SDK から作った `examples/coastal-water` を 10 秒以上進めて非有限 0・資源回収。
4. `engine` へ `--no-ff` で merge し、push する（`engine` だけ）。隔離した detached worktree から `eng/publish-engine-sdk.ps1` で公開し、`current.json`・manifest・commit の一致を確かめる。公開した SDK で短いパスに新しいゲームを作って Build と起動を 1 回。
5. **報告：** `artifacts/engine-round2-integration/R3/report.md`（日本語）、最後のメッセージは `artifacts/engine-round2-integration-last-message-R3.md` に、日本語で、最後にだけ書く。Backlog に足すもの：tidal-cove で「無効な画素を作る処理は未特定」としていた黒化（`artifacts/wave-v1/nan/adopt/report.md`）が、同じ泡の入力の丸めで起きている可能性（仮説。未確認）。**ここで止まる。**
