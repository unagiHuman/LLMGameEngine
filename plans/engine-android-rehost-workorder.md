# Android 用の固定部品の作り直し（Astra への依頼、2026-12-31）

利用者の依頼：動物の姿勢計算が Android でも C# で動くように、固定部品（NativeAOT の本体）を今のエンジンで作り直す。

**目標**：今の `engine` から作った APK で、人と動物の姿勢計算が C# で動く。そして次にエンジンの C# が変わった時、固定部品が古いままなら、APK を配る前に人が気付ける。

## 事実
- 固定部品は `6c9808ec` の C# で作られ、`eng/modules/android-runtime.json` に固定してある。その後 `engine` に動物の動きの仕上げ（`1082e562`）が入った。違いは `src/Engine.Js.Game` の `JsPoseSolve.cs` と `JsPoses.cs`、同じ組の `js/pose-solve.js` ほか。
- `pose-solve.js` と `JsPoseSolve.cs` は、`eng/make-pose-cs.mjs` が作る同じ印（`MARK`）を持つ。印が違う本体は使わず JavaScript で計算するので、今の APK は正しく動くが遅い。Windows の exe、500 体で更新 8.1 ms が 14.8 ms になる差。
- 結果の値は C# でも JavaScript でも同じになる。値が合うだけでは、どちらで計算したかは分からない。
- JS と C# の組はほかに `__engineBounce`、`__engineCloths`、`__engineRagdolls`、`__engineFractures`、`__engineCollects`、`__engineInstances`、`__engineDescribe` がある。印は無い。`6c9808ec` から C# は変わっていない。
- 見本と検査：`artifacts/js-animal`、`artifacts/js-crowd`（`page/index.js`、`?n=500` と `?n=500&js=1`）、`eng/verify-js-crowd.mjs`。Windows の exe の値は `?n=500` の 202 コマで `8e9fccea`。
- 前回の手順と道具：`artifacts/engine-android/`（`report-resume.md`、`resume/`、`merge/e2e.ps1`、`merge/runtime`）。libnode は変わっていないので作り直さなくてよい。GitHub の保存は 14 日。
- 作業場所：worktree `artifacts/worktrees/engine-motion`、枝 `codex/engine-android`。`engine` の先端 `1082e562` を取り込み済み。push すると固定ホストのビルドが動く。
- Android の実機は無い。エミュレーターは ARM64 の変換実行なので、速さは実機の速さではない。

## 渡してほしいもの
- 新しい固定部品と固定表。通常版と診断版が GitHub で成功した記録。
- APK の中で C# が使われた証拠と、同じ条件で C# と JavaScript を比べた値と時間（エミュレーターの測定と明記）。前の見本の絵、ホームからの復帰、保存が今までどおり動くこと。
- 古い固定部品に気付ける仕組み。どこで何を見るかは任せる。古いことが問題にならない変更まで止めて、Windows のゲーム作りの邪魔をしない形にする。
- コアと追加の ZIP を新しく作り、導入から APK まで通した結果（`merge/e2e.ps1` の道）。
- 設計書と説明書の、変わった所。
- 報告 `artifacts/engine-android/rehost/report.md`（1 ページ以内）。証拠も同じ場所。

## 範囲と、任せてある事
- push してよいのは `codex/engine-android` だけ（force なし）。GitHub Actions は標準の無料の機械、読み取り権限、secret なし。`engine` と `main` への統合、tag、Release、SDK の公開は依頼側が利用者に確かめて行う。
- リポジトリは公開。log、commit、workflow に、この PC のパスや個人の情報、鍵を入れない。
- Windows、Web、Mac、iPhone の動きは変えない。JS の部品を変えたら `eng/mac/core/locks/imports.json` の値も合わせる（`node eng/modules/check.cjs --mac-lock`）。エラー番号を足したら `node eng/verify-js-errors.mjs` を通す。
- 他の worktree、共有の `.tools`、公開済みの SDK は変えない。GPU とエミュレーターは順番待ちの札を取る（`artifacts/gpu-lock/README.md`）。C ドライブの空きが 100 GB を切らないよう、自分の中間物は片付ける（今 119 GB）。
- 通信の許可、実機での確認、ストア用の署名は今回の外。

commit は意味の分かる単位で、末尾は `Co-Authored-By: Codex (gpt-6.3-astra) <noreply@openai.com>`。利用者の判断が要る事が出たら、分かった事と選択肢を示して止まる。
