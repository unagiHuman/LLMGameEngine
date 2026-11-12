# 作業指示書：Build の失敗に直し方を返す（2026-11-12）

ユーザーの選択「2 Build 失敗の診断」（`plans/threejs-gap-handoff-2026-11-12.md` の「Claude をあまり使わない選択肢」2、「残っている差」4）。**Codex は区切り 1 を行い、報告を書いて止まる。** merge、push、公開はしない（Claude が報告を読んでから、統合の区切りを別に出す）。

## 背景

- B-1 の最初の 1 時間：Build 12 回のうち 7 回が失敗。最初の Build 成功まで 5.9 分。試行 139 回のうち 19 回が失敗（`artifacts/threejs-comparison/report.md` の「手間」）。
- 失敗の例：C# の API の取り違え（`ShaderBuildResult.Source` が無い、など）、`SHADER_NATIVE_EXPRESSION`、`SHADER_NATIVE_DECLARATION`（式の文字数 7,163 が上限超過）、`TARGET_COMMON_LAYER_BACKEND_UNIMPLEMENTED`、`MATERIAL_FIELD_BINDING`、`SCENE_BUILDER_CAPACITY`、`SHADER_OUTPUT_EXISTS`。
- 測定の区切り（`artifacts/threejs-b1-replay/stage1/`）の `first-hour.json`、`classes.json` があれば使う。
- SDK には `find-api.ps1` と診断コードの索引（68 件）がある（`artifacts/engine-sdk-entry-docs/stage1c/report.md`）。

## 守ること

- 診断を弱めない・消さない。失敗は失敗のまま返し、**直し方の案を足すだけ**。案が確かでないときは「候補」と書き、確かでない案で自動修正しない。
- 直し方は、実際の公開 API・実際の上限値・実際の明示予算の経路から作る（文書の手書きの写しではなく、SDK の API 一覧や診断の定義から引く）。存在しない API を案に出さない。
- test、baseline、予算は緩めない。上限を上げることで「直す」ことはしない。
- 作業場所は `artifacts/worktrees/engine-integration`。共有の `artifacts/worktrees/engine` と `artifacts/worktrees/engine-iteration` には書かない。`games/cmp-A-1`、`cmp-B-1`、`sdk-cmp`、`sdk-cmp-2`、`rp-b1-*` には書かない。GPU を開く処理は `artifacts/breaker-swash-r4/gpu.lock` を持つ。他の lock があれば 30 秒ごとに待ち、消さない。
- dotnet の全 process に `DOTNET_NOLOGO=1`、`DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`、`DOTNET_GENERATE_ASPNET_CERTIFICATE=false`。Windows・証明書・電源の設定は変えない。commit の題は日本語、末尾に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。branch は消さない。

## 区切り 1

1. **作業場所：** `artifacts/worktrees/engine-integration` で、`origin/engine` から `codex/build-failure-hints` を作る（今の `codex/sdk-entry-docs` に未 commit の変更がないことを先に確かめる）。
2. **失敗の一覧：** `artifacts/threejs-comparison/runs/B-1/transcript.jsonl`、`transcript-2.jsonl` から、Build・Cook の失敗 19 回（最初の 1 時間の 7 回を含む）の出力を取り出し、`failures.json` に「何をしようとしたか」「出た message」「次に B がどう直したか」「直すまでの回数と時間」を並べる。
3. **今の SDK で再現：** 各失敗を最小の例にして、今の公開 SDK（`artifacts/engine-sdk/current.json`）で出る message を記録する。すでに直し方が出るものは、そう書く。
4. **直し方を足す（効く順）：** 候補。
   - C# の compile の失敗のうち、エンジンの型の member が無いもの（CS1061、CS0117 など）に、SDK の API 一覧から近い名前の候補と、その型の作例・文書の頁を返す（`build-game.ps1` の出力の後処理、または analyzer）。
   - エンジンの診断コード（上の 7 種など）に、原因の値（例：式の文字数と上限）、直し方（分割の方法、対応する式の一覧、明示予算の経路）、作例の場所を足す。
   - 診断コードの索引に、上の失敗で出たが未登録のコードを登録する。
   - **Shader の cache の上限超過の診断（優先）：** 再生の結果（`artifacts/threejs-b1-replay/stage1/report.md`）、B 独自の経路では C# だけの変更でも 36.4 秒のうち Cook が 26.5 秒。`-ShaderCacheFileBytes 2097152` を明示すると、変更なしの 2 回目が 13.1 秒（Cook 4.2 秒）になる。既定の上限を超えて cache が使われないことに、作者は気づけない。R4 の報告（`artifacts/engine-round2-integration/R4/report.md`）の案のとおり、cache を所有する host が process ごとに 1 回だけ、file 名・必要な byte 数・既定の上限・明示予算の渡し方を出す。既定の上限は変えない（上げるかどうかは別の判断）。
   - 公開 SDK の `build-game.ps1` が B-1 の source で、authoring exporter の依存不足（`CS0234`、`CS0246`、`CS0103`）で失敗する件（再生の `new-sdkbuild*.err.log`）。原因を調べ、何をすれば標準の入口で Build できるかを返す。
   採らなかった案と理由も書く。
5. **確認：** 3 の最小例のそれぞれで、新しい message が直し方を含むこと、その直し方を写すと実際に通ること。成功する既存の Build の出力が変わらない（余計な message が増えない）こと。変更に関係する `eng/verify-*.ps1`。
6. **報告：** `artifacts/engine-build-failure-hints/stage1/report.md`（日本語、人は they/them）。「B-1 の失敗のうち、新しい message なら 1 回で直せたと見込めるもの」の数を、見込みであると明記して書く。最後のメッセージは `artifacts/engine-build-failure-hints-last-message-1.md` に、日本語で、最後にだけ書く。**ここで止まる。**
