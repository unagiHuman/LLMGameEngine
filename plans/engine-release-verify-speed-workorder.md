# 作業指示書：最後の検証と ZIP の時間を短くする（2026-11-11）

ユーザー指示「先にやる」（Three.js に近づける方策のうち、B-2 の再開前に最後の検証を短くする）。**Codex は 1 区切りずつ行い、報告を書いて止まる。**

## 背景

11/10 の比較（`artifacts/threejs-comparison/report.md` の「手間」）で、B-1 は最後の検証（NativeAOT の発行、内蔵の監査、ZIP）を 1 回 7〜10 分で繰り返し、合計約 1 時間 21 分を使って時間切れになった。ビルド高速化の区切り 1〜3 は、日常の試行（Build・Cook・Reload）を縮めたが、この最後の検証は手を付けていない。

## 守ること

- 検査を弱めない。省いてよいのは「同じ入力に対して同じ結果がすでに出ている」ことを内容の hash で確かめられる場合だけ。hash の対象・診断コード・配布の拒否（試行用 Shader の拒否を含む）を緩めない。
- B の時間のうち、B が自作した監査の時間とエンジンの工程の時間を分ける。B の自作部分は直さない（エンジンで直せる原因があれば書く）。
- `games/cmp-B-1` と `sdk-cmp`、`sdk-cmp-2` には書かない。B-1 は読むだけ。測るときは別の場所へ写す（例 `artifacts/worktrees/engine-iteration/artifacts/rv-b1`、パスは短く）。B-1 の写しは、写しの中の SDK の参照先だけ現在の SDK に変えてよい。
- 共有の `artifacts/worktrees/engine` には書かない。GPU を開く処理（Cook、起動、撮影、検証）は `artifacts/breaker-swash-r4/gpu.lock` を持つ。他の lock があれば 30 秒ごとに待ち、消さない。dotnet の全 process に `DOTNET_NOLOGO=1`、`DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`、`DOTNET_GENERATE_ASPNET_CERTIFICATE=false`。Windows・証明書・電源の設定は変えない。commit の題は日本語、末尾に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。
- 時間には CPU 負荷、GPU lock の状態、別の Build との重なりを書く。

## 区切り 1：内訳を測って、はっきり効く所を直す

1. 作業場所：`artifacts/worktrees/engine-iteration` で、`origin/engine` から `codex/release-verify-speed` を作る。
2. **B-1 が何をしていたか：** `artifacts/threejs-comparison/runs/B-1/transcript.jsonl`、`transcript-2.jsonl` から、最後の検証の 1 回分の command 列（SDK の `build-game.ps1 -Runtime NativeAOT`、`verify-game.ps1`、`package-game.ps1`、ZIP の展開と再検証、B 自作の監査）を取り出す。
3. **内訳を測る：** 現在の公開 SDK（`artifacts/engine-sdk/current.json`）で、B-1 の写しと新しいゲームの両方について、その 1 回分を工程ごとに時間を測る。少なくとも：SDK の全量検査の回数と秒、NativeAOT の compile と link、製品の一覧と hash、`verify-game.ps1` の各段、ZIP の作成、展開後の検証。2 回目（何も変えずに続けて実行）も測り、再利用されていない工程を示す。
4. **直す（はっきり効くものから、検査を弱めずに）：** 候補の例。
   - 同じ製品の hash を 1 回の流れの中で何度も計算している所を、同じ実行の中で共有する（区切り 2b の SDK receipt と同じ考え方）。
   - ZIP の展開後の検証で、ZIP を作ったときの一覧と hash を照合に使う（展開した中身の hash は取り直す）。
   - NativeAOT の中間生成物を世代間で再利用する（入力の hash が同じときだけ）。
   - 何も変わっていない製品に対する 2 回目の検証を、内容の hash で前回の結果に一致させる。
   採らなかった案と理由も書く。
5. **確認：** 直す前と後で、同じ 1 回分の時間（1 回目と、変更なしの 2 回目）。壊れた製品・試行用 Shader・ZIP の中身の改変が、今までどおり拒否されること。
6. **報告：** `artifacts/engine-release-verify-speed/stage1/report.md`（日本語）。最後のメッセージは `artifacts/engine-release-verify-speed-last-message-1.md` に、日本語で、最後にだけ書く。**ここで止まる。** merge、push、公開はしない。
