# 作業指示書：SDK の入口から新しい機能と部品を見つけられるようにする（2026-11-11）

ユーザー指示「先にやる」（Three.js に近づける方策のうち、B-2 の再開前に入口の文書を直す）。**Codex は 1 区切りずつ行い、報告を書いて止まる。**

## 背景

公開 SDK `20261111-075813-0fbcaa8` の `QUICKSTART.md` には、最近入った次の機能への案内がない。LLM は SDK の文書だけを読んで制作するので、書いていない機能は無いのと同じになる。

- `--gpu2`（重い Scene で速い。既定は GPU1）と表示方式（FIFO／Mailbox／Immediate）
- `dev-game.ps1`（起動したまま Shader・材質・Scene を Reload）と `-ShaderIteration`（試行用の速い compile。配布では拒否）
- 標準の部品と作例：`examples/` の `coastal-water`、`tonemap`、`shader-expression`、`gpu2-local-window`、`offscreen-capture` など。`CoastalWaterPreset`、`ToneMapOperator`、`ShaderExpressionCompiler`、Forward の FXAA、露出、大気と雲
- 失敗したときの探し方（`find-api.ps1 -Code`）

## 守ること

- 文書は製品の一部として一般的に書く。特定の評価や比較の依頼文（海岸、視点の番号、撮影の引数など）に合わせた内容にしない。
- 書いた command と API 名は、公開する形の SDK で実際に動くか、`find-api.ps1` で見つかることを確かめる。存在しない option を書かない。
- 既存の文書の検査（byte の上限、索引の検査、`eng/export-binary-sdk.ps1` と `eng/verify-burden-v4-published.ps1` などの検査）を緩めない。上限に当たる場合は、詳細を `docs/` の別の頁へ移して入口から 1 行で案内する。
- 未受理の画質を「良い絵が出る」と書かない（例：海岸の作例は「部品のつなぎ方の例。画質は調整中」）。
- 共有の `artifacts/worktrees/engine` には書かない。`games/cmp-A-1`、`cmp-B-1`、`sdk-cmp`、`sdk-cmp-2` には書かない。GPU を開く処理は `artifacts/breaker-swash-r4/gpu.lock` を持つ。dotnet の全 process に `DOTNET_NOLOGO=1`、`DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`、`DOTNET_GENERATE_ASPNET_CERTIFICATE=false`。commit の題は日本語、末尾に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。

## 区切り 1：入口を直す

1. 作業場所：`artifacts/worktrees/engine-integration`（clean なら再利用）で、`origin/engine` から `codex/sdk-entry-docs` を作る。
2. **今の入口の調査：** QUICKSTART、README、`docs/getting-started.md`、`docs/api-index.md`、`find-api.ps1` で、上の各機能に「何を探せば辿り着くか」を表にする（例：「速くしたい」「Shader をすぐ試したい」「水」「影」「トーン」「アンチエイリアス」「雲」）。辿り着けないもの、辿り着くまでに何頁読むかを書く。
3. **直す：**
   - QUICKSTART に、目的から入口へ飛ぶ短い節を足す（例：「試行を速くする」「描画を速くする」「標準の部品と作例」）。各 1〜3 行と、詳しい頁への link。
   - 作例の一覧（`examples/` の各作例が何を示すか 1 行、使う型、画質の状態）を `docs/` に 1 頁作り、QUICKSTART と README から案内する。
   - `find-api.ps1` で上の言葉から辿れないものがあれば、索引の説明（summary）か一覧頁で辿れるようにする。新しい検索機能は作らなくてよい。
   - B-1 が自作したもの（光の向きが動く影、トーンマップ、文字の重ね描き、Shader の式、水面）について、今の SDK に標準があるかを一覧頁に正直に書く（無いものは「無い」と書く）。
4. **確認：** 統合した source から公開形の SDK を隔離した場所へ出力し、(a) 文書の検査が通る、(b) QUICKSTART と一覧頁に書いた command を 1 回ずつ実行する（新しいゲームの作成、`dev-game.ps1` の起動と Reload、`--gpu2` の起動、作例の Build）、(c) `find-api.ps1` で書いた型が引ける。
5. **報告：** `artifacts/engine-sdk-entry-docs/stage1/report.md`（日本語）。調査の表（前後）、変えた頁、確認の結果。最後のメッセージは `artifacts/engine-sdk-entry-docs-last-message-1.md` に、日本語で、最後にだけ書く。**ここで止まる。** merge、push、公開はしない。

## 区切り 1b：既存検査の失敗が今回の変更によるものかを切り分ける（2026-11-11、Claude の指示）

区切り 1 の報告を読んだ。入口の直し方は良い。公開中の SDK の `getting-started.md` がすでに `verify-burden-v4-published.ps1` の上限を超えていたのを、検査を緩めずに直したのも良い。残る 2 つの失敗が、今回の文書の変更によるものか、前からあるものかを切り分ける。

1. **同じ検査を、変更前の公開 SDK に対して実行する：** `artifacts/engine-sdk/current.json` の SDK（`20261111-075813-0fbcaa8`、公開版は書き換えない。必要なら隔離した写しで）を候補として、区切り 1 と同じ比較設定で `eng/verify-burden-v4-published.ps1` を流す。(a) 既定の 2026-10-25 比較 SDK との `UiCanvas` 署名の不一致、(b) formal 負例の準備でのゲーム生成の失敗、がそれぞれ変更前にも起きるかを記録する。
2. **formal 負例の準備をもう 1 回：** 終了コードと stderr を保存する形で、候補 SDK で 1 回だけ再実行する。180 秒の制限は変えない。開始前の CPU 負荷・GPU lock・別 Build の有無を記録する。失敗した場合は、どの段で時間を使ったか（restore、Build、Cook など）を書く。
3. 検査本体・比較 SDK・閾値は変えない。比較契約の見直しが必要だと判断した場合は、案を書くだけにする。
4. **報告：** `artifacts/engine-sdk-entry-docs/stage1b/report.md`（日本語）。最後のメッセージは `artifacts/engine-sdk-entry-docs-last-message-1b.md` に、日本語で、最後にだけ書く。**ここで止まる。**

## 区切り 1c：初めて読む人の確認で見つかった穴を埋める（2026-11-11、Claude の指示）

区切り 1 の隔離 SDK（`sdk-entry-docs-stage1-sdk2`）を、この SDK を知らない別の agent に QUICKSTART から読ませ、6 つの目的（描画を速く、Shader をすぐ試す、海と泡、トーン・AA・雲・動く太陽の影、診断コードの調べ方、配布）の答えを探させた。答えには 1〜8 頁で辿り着けた。入口の改善は効いている。次の穴が見つかった。1b の後に直す。

1. **診断コードが引けない（最優先）：** `find-api.ps1 -Code` で、`WATER_BACKGROUND_EXCLUSION_REQUIRED`（`examples/coastal-water/README.md` が調べ方として書いている）、`GAME_COOK_REUSE_MISS`、`GAME_SHADER_ITERATION_NOT_RELEASABLE`、`GAME_DEV_REBUILD_REQUIRED`、`GPU_PRESENT_MODE_UNSUPPORTED` が `API_FIND_EMPTY` になった。`TONEMAP_OPERATOR_UNSUPPORTED` は型の説明にだけ当たった。
   - まず、SDK から作者に返りうる診断コード（source の公開 API・SDK の script が出すもの）と、`-Code` で引ける登録済みのコードの数を数え、引けない割合を出す。
   - 引けないコードを索引に登録する（意味、主な原因、直し方、関係する型か文書）。登録の仕組みが source の注釈・一覧・生成のどれかに従い、手書きで重複させない。全部が難しければ、文書・作例・新機能（GPU2、`dev-game.ps1`、試行用 Shader、海の部品、トーン、FXAA、SDK receipt）に関わるものを先にし、残りの数を書く。
   - 文書に書かれた `-Code` の例が全部引けることを、検査に足す。
2. **どの template で使えるかを書く：** QUICKSTART の各入口（試行の Reload は browser-surface、GPU2 は game-skeleton など）に、対象の template を書く。既定の game-skeleton で `dev-game.ps1` が使えないなら、そう書き、代わりの最短の手順（`-ShaderIteration` での rebuild など）を書く。
3. **描画を速くする頁：** GPU 時間の測り方（既存の timing の口）、内部解像度と upscale、LOD、表示方式の選び方を、今ある機能だけで短くまとめる。無いものは無いと書く。
4. **配布の手順を 1 頁に：** NativeAOT の Build → `verify-game.ps1` → `package-game.ps1` の順番、必要な adapter と receipt を、1 頁の checklist にする（日常の cache の説明と分ける）。最後の検証の短縮の作業（`codex/release-verify-speed`）と同じ script に触れる場合は、文書だけにし、script は変えない。
5. **小さな直し：** `coastal-water/README.md` の「getting-started の視覚部品の節」への案内を、実際の詳細頁へ直接向ける。QUICKSTART と README の `./EngineSdk/...` は、SDK の置き場所の変数（例 `$sdk`）で書く。README の冒頭に、目的別の入口への短い案内を置く（milestone の一覧は後ろへ）。
6. **確認：** 区切り 1 と同じ文書の検査、文書に書いた `-Code` と型が全部引けること、書いた command を 1 回ずつ。
7. **報告：** `artifacts/engine-sdk-entry-docs/stage1c/report.md`（日本語）。診断コードの登録の前後の数を必ず書く。最後のメッセージは `artifacts/engine-sdk-entry-docs-last-message-1c.md` に、日本語で、最後にだけ書く。**ここで止まる。**
