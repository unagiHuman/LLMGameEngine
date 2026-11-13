# 作業指示書：skeleton の Reload と Build 失敗の診断を engine へ統合する（2026-11-12）

ユーザーの選択「3 差 #1 を Codex で実装」「2 Build 失敗の診断」の統合。engine の変更は `engine` へ入れて SDK を公開するというユーザーの規則（`spec/engine-sdk-publication-v1.md`）に従う。**Codex は 1 区切りずつ行い、報告を書いて止まる。**

## 統合するもの

| 順 | branch と commit | 主な内容 | 先に読む報告 |
|---|---|---|---|
| 1 | `codex/skeleton-reload` の **`83c92ec` まで** | 既定 `game-skeleton` の process 交換（Save／Load）、`dev-skeleton.ps1`、SDK session の read lock と receipt、`GAME_DEV_STATE_INCOMPATIBLE`／`GAME_DEV_AUTHORING_UNSUPPORTED` | `artifacts/engine-skeleton-reload/stage1b/report.md` |
| 2 | `codex/build-failure-hints` の **`2e8356f` まで** | CS1061／CS0117 の API 候補、Shader cache の上限超過の 1 回の通知、作者診断の直し方、exporter の依存不足の案内 | `artifacts/engine-build-failure-hints/stage1/report.md` |

## 守ること

- 型・所有権・保存・資源寿命・History の契約、診断コード、baseline、性能予算を緩めない。既定の絵を変えない。Shader cache の既定の上限（1,048,576 byte）は**この区切りでは変えない**（ユーザーの判断待ち）。
- 共有の `artifacts/worktrees/engine` には書かない。`games/cmp-A-1`、`cmp-B-1`、`sdk-cmp`、`sdk-cmp-2`、`rp-b1-*` にも書かない。2 つの branch の worktree（`engine-iteration`、`engine-integration`）には書かない。git は権限を上げて `-c safe.directory=*` を付ける。
- GPU を開く処理（Cook、起動、撮影、検証、SDK の export）は、すべて `artifacts/breaker-swash-r4/gpu.lock` を持つ。他の lock があるときは 30 秒ごとに待つ（消さない）。
- dotnet の全 process に `DOTNET_NOLOGO=1`、`DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`、`DOTNET_GENERATE_ASPNET_CERTIFICATE=false`。Windows、証明書、電源の設定は変えない。
- commit の題は日本語、末尾に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。branch の削除はしない。既存の run の出力を上書きしない。

## 区切り S1：統合し、診断の再実行をなくし、engine へ入れて公開する

1. **統合の準備：** `origin/engine` を fetch し、先端を記録する（2026-11-12 時点で `9cdd7c6`）。隔離した worktree（`artifacts/worktrees/engine-round4` が clean なら再利用）で、`origin/engine` から短命の branch `codex/round5-integration` を作る。上の順に `--no-ff` で merge する。両方の変更を保つ。特に `build-game.ps1`、SDK の入口文書（QUICKSTART、目的別の入口、`getting-started.md` の大きさの上限）、診断の索引、`export-binary-sdk.ps1` の同梱一覧を確かめる。
2. **診断の Build の再実行をなくす：** 今の `build-game.ps1` は、CS1061／CS0117 で失敗したときに候補を集めるため、Build をもう 1 回走らせる（追加時間とカスタム target の再実行が起きる）。これを、**1 回目の Build の中で**機械可読の診断を得る形に直す。第一候補は Roslyn の `ErrorLog`（MSBuild の `-p:ErrorLog=<path>,version=2.1`。SARIF に code・位置・message の引数が入る）を、ゲームの project の compile にだけ付けること。成功した Build の出力は変えない（余計な行を出さない）。採れない場合は理由を書き、代わりの単一実行の方法を選ぶ。再実行は残さない。確認：同じ小例で候補が今までどおり出ること、Build が 1 回だけ走ること、成功時の出力が統合前と同じであること。
3. **確認（統合に直結する範囲）：**
   - 両 branch の報告が使った確認のうち、衝突に関わるもの（`eng/verify-build-failure-hints.ps1`、`eng/verify-sdk-entry-doc-codes.ps1`、入口の文書の大きさの検査、`eng/verify-game-skeleton.ps1`）。
   - tidal-cove の既定画像の hash `d66bb2fad2d688008248d3f673b8d79d7db9184abb561bd257377b4a26dec053`。
   - 統合した source から隔離した場所へ SDK を出力する（公開しない）。その SDK で短いパスに新しい skeleton のゲームを作り：Build と起動、既定の画像 `0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a`、`dev-game.ps1` で C# を 1 回変えて交換（時間を記録）、compile の失敗で旧 process が残ること、CS1061 の候補が出ること。browser-surface の Shader の Reload を 1 回。
   - 既知の失敗の `verify-burden-v4-published.ps1` を統合後に 1 回流し、失敗の内容が統合前と同じかを書く（検査は緩めない）。足した公開 API は別に一覧にする。
4. **engine へ入れて公開：** `engine` へ `--no-ff` で merge し、push する（`engine` だけ。`codex/tidal-foam-texture` は push しない）。隔離した detached worktree から `pwsh -NoProfile -File eng/publish-engine-sdk.ps1` で公開する。`current.json`・manifest・`origin/engine` の commit の一致を確かめる。公開した SDK で短いパスに新しい skeleton のゲームを作り、Build と起動、`dev-game.ps1` の C# 交換を 1 回ずつ。
5. **文書：** `plans/` の進捗と `plans/history/build-sdk.md`、`AGENTS.md` の「現在地」の Build／SDK の行を更新する。作業指示書の未 commit の分（`plans/threejs-gap-handoff-2026-11-12.md`、`plans/threejs-b1-tool-replay-workorder.md`、`plans/engine-skeleton-reload-workorder.md`、`plans/engine-build-failure-hints-workorder.md`、この文書）は main checkout から写して commit してよい。他のセッションの未追跡の `plans/engine-*-workorder*.md` は入れない。
6. **報告：** `artifacts/engine-round3-integration/S1/report.md`（日本語、人は they/them）。最後のメッセージは `artifacts/engine-round3-integration-last-message-S1.md` に、日本語で、最後にだけ書く。Backlog に足すもの：
   - skeleton の交換で、交換中の入力が失われる
   - skeleton の authoring 検出が保守的（コメントでも拒否し得る）
   - B 独自 host の Reload の接続と、B の Cook の 26.5 秒（cache 上限）
   - Shader cache の既定の上限をどうするか（ユーザーの判断待ち）

   **ここで止まる。**

## 区切り S2：cache の既定の上限を予算に合わせる変更を入れて公開し直す（2026-11-12、Claude の指示）

S1 の報告（`artifacts/engine-round3-integration/S1/report.md`、`origin/engine` `2458bfc`、SDK `20261112-112400-2458bfc`）を受け入れた。ユーザーは cache の既定の上限について「予算に合わせる案」を選んだ（`plans/engine-cache-budget-default-workorder.md`）。その区切り 1（`codex/cache-budget-default` の `4f89a9e` まで。基点は `2e8356f`）の報告 `artifacts/engine-cache-budget-default/stage1/report.md` を読み、受け入れる。

1. `origin/engine` を fetch し、先端を記録する（`2458bfc` のはず）。隔離した worktree で `origin/engine` から短命の branch `codex/round6-integration` を作り、`codex/cache-budget-default` の `4f89a9e` を `--no-ff` で merge する。それより先の commit は入れない。`engine-iteration` の worktree には書かない。
2. **衝突と境界：** S1 で入れた単一実行の診断（`build-game.ps1`）と、cache の上限超過の通知・SDK の文書・診断の索引の両方を保つ。S1 の Backlog の「Shader cache の既定の上限（ユーザーの判断待ち）」は「DeviceBudget の製品は製品の予算に合わせた」に直す。
3. **確認（直結する範囲）：** `eng/verify-build-failure-hints.ps1`、`eng/verify-engine-limits-phase1c.ps1 -Runtime CoreCLR`、`eng/verify-sdk-entry-doc-codes.ps1`。tidal-cove の既定画像 `d66bb2fa…`。統合した source から隔離した SDK を出し、新しい skeleton のゲームの既定画像 `0f9dafa5…` と `dev-game.ps1` の C# 交換を 1 回。B の写し（`games/rp-b1-cache`。他の写しには書かない）で、明示の予算なしの変更なし 2 回目の Cook の時間と persistent hit を 1 回。
4. **engine へ入れて公開：** `engine` へ `--no-ff` で merge し、push する（`engine` だけ）。隔離した detached worktree から `pwsh -NoProfile -File eng/publish-engine-sdk.ps1` で公開する。`current.json`・manifest・`origin/engine` の commit の一致を確かめる。公開した SDK で短いパスに新しいゲームを作り、Build と起動を 1 回。
5. **文書：** `plans/` の進捗と `plans/history/build-sdk.md`、`AGENTS.md` の「現在地」の Build／SDK の行。未 commit の作業指示書（`plans/engine-cache-budget-default-workorder.md`、この文書の追記）を main checkout から写して commit してよい。
6. **報告：** `artifacts/engine-round3-integration/S2/report.md`（日本語）。最後のメッセージは `artifacts/engine-round3-integration-last-message-S2.md` に、日本語で、最後にだけ書く。Backlog に足すもの：32 MiB を超える実製品の Cook は未確認（今の API では製品の入力予算が最大 2 MiB）。**ここで止まる。**

## 区切り S3：API を見つけやすくする作業を入れて公開する（2026-11-13、Claude の指示）

`plans/engine-llm-api-discovery-workorder.md` の区切り 1・2 の報告（`artifacts/engine-llm-api-discovery/stage1/report.md`、`stage2/report.md`）を受け入れた。`codex/api-discovery` の **`89fd6c3` まで**を入れる（基点は `origin/engine` `c094604`）。

1. `origin/engine` を fetch し、先端を記録する（`c094604` のはず。違えば報告に書いて、その先端の上で続ける）。隔離した worktree（`artifacts/worktrees/engine-round4` が clean なら再利用。別の作業が使っていないことを確かめる）で、`origin/engine` から短命の branch `codex/round7-integration` を作り、`codex/api-discovery` の `89fd6c3` を `--no-ff` で merge する。`codex/60fps-default` と `codex/frame-cost` は入れない。
2. **確認（直結する範囲）：** 棚卸しの検査（`node eng/api-discovery-inventory.cjs verify`）、`eng/verify-sdk-entry-doc-codes.ps1`、文書の大きさの検査。統合した source から隔離した SDK を出し、索引の全行照合と `find-api.ps1` の代表の 4 検索（型、code、自由語、member）の結果が完全索引と一致すること、屋外と影の作例の Build、新しいゲームの既定画像 `0f9dafa5…` と `dev-game.ps1` の C# 交換を 1 回、tidal-cove の既定画像 `d66bb2fa…`。SDK の大きさ（前の公開 SDK との差）を書く。
3. **engine へ入れて公開：** `engine` へ `--no-ff` で merge し、push する（`engine` だけ）。隔離した detached worktree（`artifacts/worktrees/engine-round4-publish` が clean なら再利用）から `pwsh -NoProfile -File eng/publish-engine-sdk.ps1` で公開する。`current.json`・manifest・`origin/engine` の commit の一致を確かめる。公開した SDK で短いパスに新しいゲームを作り、Build と起動、`find-api.ps1 -Type Engine.Rendering.ForwardCamera` を 1 回ずつ。
4. **文書：** `plans/` の進捗と `plans/history/build-sdk.md`、`AGENTS.md` の「現在地」の Build／SDK の行。未 commit の作業指示書（`plans/engine-llm-api-discovery-workorder.md`、この文書の追記）を main checkout から写して commit してよい。他の未追跡の `plans/engine-*-workorder*.md`（`engine-60fps-default`、`engine-frame-cost`）は入れない。
5. **報告：** `artifacts/engine-round3-integration/S3/report.md`（日本語）。最後のメッセージは `artifacts/engine-round3-integration-last-message-S3.md` に、日本語で、最後にだけ書く。Backlog に足すもの：named shadow の向きを値だけで変える（光・影・依存値の一括候補）、作者向け未登録 code 5,264 件、屋外の作例の画質は未受理。**ここで止まる。**

同時に別の Codex が `artifacts/worktrees/engine-frame-overlap` で frame の時間を**測定**している。GPU を開く処理・SDK の export・重い Build・一括の確認は `gpu.lock` を取ってから行う。

## 区切り S4：動く太陽を入れて公開する（2026-11-13、Claude の指示）

`plans/engine-moving-sun-workorder.md` の区切り 1・2 の報告（`artifacts/engine-moving-sun/stage1/report.md`、`stage2/report.md`）を受け入れた。`codex/moving-sun` の **`1effdb9` まで**を入れる（基点は `origin/engine` `64918d2`）。

0. **作例の影の格子を直す（統合の前に `codex/moving-sun` の上で）：** `moving-named-sun` と `moving-outdoor-sun` の近景で、箱の表面に格子状の陰影が見える（`artifacts/engine-moving-sun/stage2/sdk-sample-v2/middle-near.png`）。原因を確かめる。shadow acne（bias 不足）なら、作例の中で既存の公開 API の bias／normal offset／PCF の値を直す。テクスチャの縮小（mip なし）なら、作例のテクスチャか sampler を直す。**engine の既定値と既存の参照画像は変えない。** 太陽の高・中・低の近景・全景の画像を撮り直す。直らない場合は、原因と次の案を書く。
1. `origin/engine` を fetch し、先端を記録する（`64918d2` のはず）。隔離した worktree（`artifacts/worktrees/engine-round4` が clean で未使用なら再利用）で、`origin/engine` から短命の branch `codex/round8-integration` を作る。`codex/moving-sun` の 0 の後の先端を `--no-ff` で merge する。`codex/frame-cost` と `codex/60fps-default` は入れない。
2. **確認（直結する範囲）：**
   - 既存の検査：`node eng/api-discovery-inventory.cjs verify`、`eng/verify-sdk-entry-doc-codes.ps1`、文書の大きさの検査
   - 既存の shadow-projection-values と cloud ground の suite
   - 統合した source から隔離した SDK を出す
   - その SDK で：2 つの作例の Build と撮影、新しいゲームの既定画像 `0f9dafa5…` と `dev-game.ps1` の C# 交換を 1 回、tidal-cove の既定画像 `d66bb2fa…`、影の作例の `bfc5eebe…`／`b33def40…`
3. **engine へ入れて公開：** `engine` へ `--no-ff` で merge し、push する（`engine` だけ）。隔離した detached worktree（`engine-round4-publish` が clean なら再利用）から `pwsh -NoProfile -File eng/publish-engine-sdk.ps1` で公開する。`current.json`・manifest・`origin/engine` の commit の一致を確かめる。公開した SDK で短いパスに新しいゲームを作り、Build と起動、`find-api.ps1 -Type Engine.Rendering.RenderDirectionalSunValues` を 1 回ずつ。
4. **文書：** `plans/` の進捗と `plans/history/rendering.md`（または該当する履歴）、`AGENTS.md` の「現在地」の描画の行。未 commit の作業指示書（`plans/engine-moving-sun-workorder.md`、この文書の追記）を main checkout から写して commit してよい。`engine-60fps-default`、`engine-frame-cost` の指示書は入れない。
5. **報告：** `artifacts/engine-round3-integration/S4/report.md`（日本語）。最後のメッセージは `artifacts/engine-round3-integration-last-message-S4.md` に、日本語で、最後にだけ書く。Backlog に足すもの：独立 owner の一括更新、Deferred layer 単独の実 GPU、任意の graph に写した依存の自動検出、作例の画質は未受理。**ここで止まる。**

同時に別の Codex が `artifacts/worktrees/engine-frame-overlap` で frame の時間を**測定**している。GPU を開く処理・SDK の export・重い Build・一括の確認は `gpu.lock` を取ってから行う。

## 区切り S5：標準の配布前の検証を入れて公開する（2026-11-13、Claude の指示）

`plans/engine-standard-release-verify-workorder.md` の区切り 1 の報告（`artifacts/engine-standard-release-verify/stage1/report.md`）を受け入れた。`codex/release-verify-standard` の **`f7da8d5` まで**を入れる（基点は `origin/engine` `1788f3f`）。

1. `origin/engine` を fetch し、先端を記録する（`1788f3f` のはず）。隔離した worktree（`artifacts/worktrees/engine-round4` が clean で未使用なら再利用）で、`origin/engine` から短命の branch `codex/round9-integration` を作る。`codex/release-verify-standard` の `f7da8d5` を `--no-ff` で merge する。`codex/frame-cost` と `codex/60fps-default` は入れない。
2. **確認（直結する範囲）：**
   - 既存の検査：`node eng/api-discovery-inventory.cjs verify`、`eng/verify-sdk-entry-doc-codes.ps1`、文書の大きさの検査
   - 統合した source から隔離した SDK を出す
   - その SDK で：新しいゲームを浅い path に作り、`release-game.ps1` の 1 command で NativeAOT の製品・receipt・ZIP まで成功すること。旧 adapter の経路（`verify-game.ps1 -FullValidationScript`／`package-game.ps1`）を 1 回。負例は代表 2 つ（製品の file の改変、log の fatal）で旧製品と ZIP が残ること。
   - 新しいゲームの既定画像 `0f9dafa5…` と `dev-game.ps1` の C# 交換を 1 回、tidal-cove の既定画像 `d66bb2fa…`
3. **engine へ入れて公開：** `engine` へ `--no-ff` で merge し、push する（`engine` だけ）。隔離した detached worktree（`engine-round4-publish` が clean なら再利用）から `pwsh -NoProfile -File eng/publish-engine-sdk.ps1` で公開する。`current.json`・manifest・`origin/engine` の commit の一致を確かめる。公開した SDK で短いパスに新しいゲームを作り、`release-game.ps1` を 1 回。
4. **文書：** `plans/` の進捗と `plans/history/build-sdk.md`、`AGENTS.md` の「現在地」の Build／SDK の行。未 commit の作業指示書（`plans/engine-standard-release-verify-workorder.md`、この文書の追記）を main checkout から写して commit してよい。`engine-60fps-default`、`engine-frame-cost` の指示書は入れない。
5. **報告：** `artifacts/engine-round3-integration/S5/report.md`（日本語）。最後のメッセージは `artifacts/engine-round3-integration-last-message-S5.md` に、日本語で、最後にだけ書く。Backlog に足すもの：標準の検査はゲームの遊びの正しさ・画質・長時間の 60 FPS を見ない、資源の証拠は engine の Forward renderer／presenter に限る。**ここで止まる。**

同時に別の Codex が `artifacts/worktrees/engine-frame-overlap` で frame の時間を**測定**している。GPU を開く処理・SDK の export・重い Build・NativeAOT の Build・一括の確認は `gpu.lock` を取ってから行う。

## 区切り S6：1 frame の費用の削減を入れて公開する（2026-11-13、Claude の指示）

`plans/engine-frame-cost-workorder.md` の区切り 1〜5 の報告（`artifacts/engine-frame-cost/stage1〜5/report.md`）を読み、**Claude の判断で統合する。** `codex/frame-cost` の **`37cebf3` まで**を入れる（製品の変更は `98df829` まで。基点は `origin/engine` `bde5913`）。

判断の理由と、残した未確認：
- 区切り 5 で表示の出力時刻が取れた条件では、候補で 33.3 ms 以上の出力間隔が増えた条件はなかった。動く共有 400 は 108〜139 → 7〜14、動く回転 400 は 94〜286 → 0〜3、動く B は loop 平均 40〜43 → 33〜35 ms（高負荷下）。静止 B はほぼ同じ。区切り 4 の静止系の p95 悪化は、区切り 5 では再現していない。
- 静止共有 400／静止回転 400 は、基点・候補とも表示の出力時刻がほぼ欠測で、表示の取りこぼしは判定できていない。静止共有 400 の基点 1 回は計測前に失敗した。統合後もこの 2 点は**未確認のまま**として記録する。copy fence の待ちの原因も未確定。全 frame の 60 FPS と画質は未受理。

1. `origin/engine` を fetch し、先端を記録する（`bde5913` のはず）。隔離した worktree（`artifacts/worktrees/engine-round4` が clean で未使用なら再利用してよい。この区切りに限り書いてよい）で、`origin/engine` から短命の branch `codex/round10-integration` を作る。`codex/frame-cost` の `37cebf3` を `--no-ff` で merge する。
   - 入るのが frame-cost の commit と、そこへ取り込み済みの engine の commit だけであることを確かめる。`codex/60fps-default` の commit（明示の `--gpu1` など）が含まれていたら、merge せずに止めて報告する。
   - 区切り 5 の測定用の presenter（`VK_EXT_present_timing` を足した隔離コピー）は製品に入れない。
   - 衝突は両方の意図を残して解く。頂点の境界の証明・fallback・診断の部分で判断が要る衝突は、解かずに止めて報告する。
2. **確認（直結する範囲）：**
   - 既存の検査：`node eng/api-discovery-inventory.cjs verify`、`eng/verify-sdk-entry-doc-codes.ps1`、文書の大きさの検査
   - 区切り 5 と同じ moving-camera／scene-frame／CPU-GPU の probe を統合した source で 1 回（極値・fallback・変更入力の再検査・無効入力の同じ診断と旧 owner の保持・GPU 資源の回収）
   - 統合した source から隔離した SDK を出す
   - その SDK で：新しいゲームの既定画像 `0f9dafa5…`、`dev-game.ps1` の C# 交換を 1 回、`release-game.ps1` を 1 回、tidal-cove の既定画像 `d66bb2fa…`、球 100 個 `b54919da…`、B view1 `0f5f6961…`、NativeAOT を 1 回
   - 動く B と動く共有 400 の短い loop 平均／p95 を 1 回ずつ（参考値。基点との比較や判定には使わない。CPU 負荷と lock の状態を記録）
3. **engine へ入れて公開：** `engine` へ `--no-ff` で merge し、push する（`engine` だけ）。隔離した detached worktree（`engine-round4-publish` が clean なら再利用してよい）から `pwsh -NoProfile -File eng/publish-engine-sdk.ps1` で公開する。`current.json`・manifest・`origin/engine` の commit の一致を確かめる。公開した SDK で短いパスに新しいゲームを作り、Build と起動を 1 回。
4. **文書：** `plans/` の進捗と `plans/history/rendering.md`（または該当する履歴）、`AGENTS.md` の「現在地」の行。未 commit の作業指示書（`plans/engine-frame-cost-workorder.md`、この文書の追記）を main checkout から写して commit してよい。`engine-60fps-default`、`engine-cache-oversize-diagnostic` の指示書は入れない。
5. **報告：** `artifacts/engine-round3-integration/S6/report.md`（日本語）。最後のメッセージは `artifacts/engine-round3-integration-last-message-S6.md` に、日本語で、最後にだけ書く。Backlog に足すもの：静止 400 系の表示の取りこぼしは未確認、copy fence の待ちの原因は未確定、全 frame の 60 FPS は未達。**ここで止まる。**

同時に別の Codex が `artifacts/worktrees/engine-iteration` で `codex/cache-oversize-diagnostic` を作っている。そこへは書かない。GPU を開く処理・SDK の export・重い Build・NativeAOT の Build・一括の確認は `gpu.lock` を取ってから行う。

## 区切り S7：自作 Cook の cache 超過の案内と `-Dotnet` の伝播を入れて公開する（2026-11-13、Claude の指示）

`plans/engine-cache-oversize-diagnostic-workorder.md` の区切り 1 の報告（`artifacts/engine-cache-oversize-diagnostic/stage1/report.md`）を受け入れた。`codex/cache-oversize-diagnostic` の **`62c276b` まで**を入れる。**S6 の公開が終わってから始める**（基点は S6 の後の `origin/engine`）。

1. `origin/engine` を fetch し、先端を記録する（S6 の merge commit のはず。S6 の last message `artifacts/engine-round3-integration-last-message-S6.md` が無い、または S6 が engine に入っていない場合は始めずに止めて報告する）。新しい隔離 worktree（`artifacts/worktrees/engine-round5`）で、`origin/engine` から短命の branch `codex/round11-integration` を作り、`62c276b` を `--no-ff` で merge する。`codex/60fps-default` は入れない。
2. **確認（直結する範囲。報告の「統合時は」の項目）：**
   - `node eng/api-discovery-inventory.cjs verify`、`eng/verify-sdk-entry-doc-codes.ps1`、文書の大きさの検査
   - 統合した source から隔離した SDK を出す
   - その SDK で：B のコピー（`games/release-b1-standard`、書いてよい）で DeviceBudget の予算の選択、明示 1 MiB の warning が 1 回、2 MiB の disk hit。`custom-cook-diagnostics` の作例。host を外部で探せない環境での `release-game.ps1 -Dotnet` の成功と、誤った path の `DISTRIBUTION_DOTNET_INVALID`。
   - 新しいゲームの既定画像 `0f9dafa5…`、`dev-game.ps1` の C# 交換を 1 回、tidal-cove の既定画像 `d66bb2fa…`
3. **engine へ入れて公開：** `engine` へ `--no-ff` で merge し、push する（`engine` だけ）。新しい隔離 detached worktree（`artifacts/worktrees/engine-round5-publish`）から `pwsh -NoProfile -File eng/publish-engine-sdk.ps1` で公開する。`current.json`・manifest・`origin/engine` の commit の一致を確かめる。公開した SDK で短いパスに新しいゲームを作り、`release-game.ps1` を `-Dotnet` 付きで 1 回。
4. **文書：** `plans/` の進捗と `plans/history/build-sdk.md`、`AGENTS.md` の「現在地」の Build／SDK の行。未 commit の作業指示書（`plans/engine-cache-oversize-diagnostic-workorder.md`、この文書の追記）を main checkout から写して commit してよい。
5. **報告：** `artifacts/engine-round3-integration/S7/report.md`（日本語）。最後のメッセージは `artifacts/engine-round3-integration-last-message-S7.md` に、日本語で、最後にだけ書く。Backlog に足すもの：process で 1 回の通知のため、最初の通知の後の別製品・別上限は通知されない、`VulkanRenderAuthoring.Compile` 側の超過の独立確認と別 AssemblyLoadContext は未実施。**ここで止まる。**

同時に別の Codex が B-1 の再生を**測定**している（`games/b1-replay2-*`）。そこへは書かない。GPU を開く処理・SDK の export・重い Build・NativeAOT の Build・一括の確認は `gpu.lock` を取ってから行う。
