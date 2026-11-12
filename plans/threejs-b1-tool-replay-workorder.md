# 作業指示書：B-1 の道具の操作を新しい SDK で再生する（2026-11-12）

ユーザーの選択「1 B-1 の操作を再生」（`plans/threejs-gap-handoff-2026-11-12.md` の「Claude をあまり使わない選択肢」1）。LLM を使わずに、B-1 の道具の待ち時間が今の SDK でどれだけ減ったかを測る。**Codex は区切り 1 を行い、報告を書いて止まる。** エンジンの source は変えない（測るだけ）。

## 背景

- 11/10 の比較で B-1 の道具の時間は約 3 時間 25 分。うち Build・Cook の試行 139 回で約 1 時間 34 分（失敗 19 回）、最後の検証と ZIP で約 1 時間 21 分（`artifacts/threejs-comparison/report.md` の「手間」）。
- その後、GPU2、ビルド高速化、見た目の部品、SDK 文書、最終検証の短縮を `engine` に統合し、SDK `20261112-032343-9cdd7c6` として公開した。
- 前回の `artifacts/engine-release-verify-speed/stage1/report.md` は、B の「変更なしの 2 回目の Build」と「最終検証 1 回」だけを測った。今回は試行 139 回の**種類ごとの内訳**と、B-1 の**最初の 1 時間**を再生する。

## 守ること

- `games/cmp-B-1`、`games/sdk-cmp`、`games/sdk-cmp-2`、`artifacts/threejs-comparison/runs/B-1` は読むだけ。測るときは浅い場所へ写す（例 `C:\Users\tiger\UnityProj\games\rp-b1-old`、`rp-b1-new`）。写しの中の SDK の参照先だけ変えてよい。旧 SDK が Build 中に SDK の folder へ書くなら、旧 SDK も写してから使う。
- engine の source、test、baseline、予算は変えない。commit も merge も push も公開もしない（成果は `artifacts/threejs-b1-replay/` に置くだけ）。
- 共有の `artifacts/worktrees/engine` には書かない。GPU を開く処理（Cook、起動、撮影、検証、SDK の export）は `artifacts/breaker-swash-r4/gpu.lock` を持つ。他の lock があれば 30 秒ごとに待ち、消さない。並行して別の Codex（`artifacts/worktrees/engine-iteration` の Reload の実装）が動くので、その worktree には触れず、時間には重なりを記録する。
- dotnet の全 process に `DOTNET_NOLOGO=1`、`DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`、`DOTNET_GENERATE_ASPNET_CERTIFICATE=false`。新しい dotnet home には `DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=0`。Windows・証明書・電源の設定は変えない。
- 時間には CPU 負荷、GPU lock の状態、別の Build との重なりを書く。lock 待ちの時間は処理時間に含めず、別に書く。
- GIF、連番画像、ndjson、Build 出力は残さない（要約 JSON と代表の数枚だけ）。
- 全体の上限は約 3 時間。超えそうなら、測れた所までで報告する。

## 区切り 1

1. **分類：** `artifacts/threejs-comparison/analyze-b-transcript.cjs` と `transcript.jsonl`／`transcript-2.jsonl` から、試行 139 回を種類に分ける。少なくとも「C# だけの変更」「Shader だけの変更」「両方」「変更なしの再実行」「撮影だけ」「最終検証・ZIP」。各種類の回数・合計時間・失敗数を `classes.json` に。分類の規則も書く。
2. **最初の 1 時間：** B-1 の開始から 60 分までの道具の呼び出しを時刻順に並べ、Build・Cook・起動・撮影の各回の時間と結果を `first-hour.json` に。最初の Build 成功（5.9 分）と最初の画像（8.5 分）の時点を確かめる。
3. **再生：** B-1 の最終 source（C# 17 file。原本との一致を hash で確認）を 2 つに写し、旧 SDK（`games/sdk-cmp/20261107-015646-ac8107c`、B-1 が使った版）と今の公開 SDK（`artifacts/engine-sdk/current.json`）で、種類ごとの代表を同じ手順で測る。
   - B-1 の command（B 自作の `scripts/*.ps1`、`work/cook.sh` 等）をそのまま使う場合と、今の SDK の標準の入口（`build-game.ps1`、`-ShaderCacheFileBytes` の明示、`dev-game.ps1` が使えるか）を使う場合を分ける。使えない入口は、その診断コードを書く（例 `GAME_DEV_HOST_UNSUPPORTED`）。
   - C# の変更・Shader の変更は、B-1 が実際にした変更に近い小さな編集（1 行の定数など）を写しに入れて再現する。
   - 種類ごとに 1 回目と、続けての 2 回目を測る。
   - 今の SDK で B-1 の source が compile できない場合は、最小の移植を別に記録し（どの API が変わったか）、移植前の失敗の出力も残す。
4. **見積もり：** 種類ごとの「回数 × 新しい時間」で、B-1 の 3 時間 25 分が今の SDK ならどうなるかを、旧 SDK の実測と並べる。B 自作の部分（20,886 frame の監査など）とエンジンの工程を分ける。実測ではなく見積もりであることを明記する。
5. **残る大きな待ち：** 今の SDK でもまだ長い工程を上位 5 つ、秒と原因の仮説つきで。特に、ロジックの変更（34 秒）と、B 独自 host が標準の Reload を使えないことの影響。
6. **報告：** `artifacts/threejs-b1-replay/stage1/report.md`（日本語、人は they/them）。要約 JSON は同じ folder。最後のメッセージは `artifacts/threejs-b1-replay-last-message-1.md` に、日本語で、最後にだけ書く。**ここで止まる。**
