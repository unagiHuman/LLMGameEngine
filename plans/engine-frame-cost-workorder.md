# 作業指示書：1 frame の費用を減らす（毎 frame の検査と GPU の時間）（2026-11-13）

ユーザー指示「時間のかかる作業を選んで進めておいて」（`plans/threejs-gap-handoff-2026-11-12.md` の「夜間の作業キュー」系統 A の 3 番目）。**Codex は区切り 1 を行い、報告を書いて止まる。** merge、push、公開はしない（統合は別の区切りで出す）。

## 背景

- 60 FPS の既定の区切り 1（`artifacts/engine-60fps-default/stage1/report.md`）は、案 A（開始を遅らせる）も案 B（自動切替）も不採用だった。既定は GPU1／FIFO のまま。
- その測定で、**新しい template に球を 100 個足した重い Scene は GPU1 21.1〜21.4 ms、GPU2 20.8〜21.7 ms で、重ねても速くならなかった。** CPU か GPU のどちらか一方がほぼ全部を占めていると考えられる（未確認）。球 100 個で 5 ms 近く増えるのは、Three.js との差として大きい。
- 比較の調査（`artifacts/threejs-comparison/report.md` の「速さ」）では、B の 1 frame の CPU 側に次の毎 frame の検査があった：`pipeline-frame-contract-validation` 4.2 ms、`pipeline-frame-isolation` 2.0 ms、`draw-submit-and-fence` 1.9 ms。C では `validate-assets-scene-uniforms` 7.1 ms、`pipeline-frame-isolation` 5.0 ms 等。GPU は B 12〜18 ms（最大の pass は全画面の `user-composite` 6.6 ms）。
- 1 frame そのものが軽くなれば、GPU2 や pacing に頼らず GPU1 のまま 60 FPS に近づく。

## 守ること

- **検査を弱めない。** 毎 frame の検査を減らすときは、「入力が前の frame と同じことを、版の番号・fingerprint 等で確かめられたときだけ、前の結果を使う」形にする。入力が変われば今と同じ検査を行う。所有権・寿命・候補失敗時の旧版保持・資源回収の契約は変えない。どの検査をどの条件で省くかを一覧にし、変更した入力で検査が走ることを負例で確かめる。
- 画像を変えない：新しいゲームの既定 `0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a`、tidal-cove `d66bb2fad2d688008248d3f673b8d79d7db9184abb561bd257377b4a26dec053`、HUD 4 条件と Camera 移動 40 frame（60fps 区切り 1 の基準）。GPU の pass を変えて画像が変わるなら、その変更はこの区切りでは採らず、差と理由を書く。
- baseline・性能予算・上限を緩めない。成功するまで測り直して結果を置き換えない。
- 作業場所は `artifacts/worktrees/engine-frame-overlap`。`origin/engine`（`c094604`）から `codex/frame-cost` を作る（今の `codex/60fps-default` に未 commit の変更がないことを先に確かめる）。60fps の区切り 1 の測定 fixture（重い template、`artifacts/f60/b` の B の写し）は再利用してよい。
- 同時に別の Codex が `artifacts/worktrees/engine-iteration` で API の作業をしている。GPU を開く処理・測定・重い Build は `artifacts/breaker-swash-r4/gpu.lock` を持つ。他の lock があれば 30 秒ごとに待ち、消さない。測定中は自分の Build を走らせない。各測定の直前の CPU 負荷・重い process・lock を記録する。
- Nsight は `.agents/skills/llmgameengine-gpu-profiling/SKILL.md` に従う（clock は unaltered、管理者権限が要るなら止めて報告に書く。driver・counter 権限・Windows の設定は変えない）。
- 共有の `artifacts/worktrees/engine`、`engine-iteration`、`engine-integration`、`engine-round4*`、公開 SDK には書かない。`games/cmp-A-1`、`cmp-B-1`、`sdk-cmp`、`sdk-cmp-2`、`rp-b1-*` には書かない。
- dotnet の全 process に `DOTNET_NOLOGO=1`、`DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`、`DOTNET_GENERATE_ASPNET_CERTIFICATE=false`。Windows・証明書・電源の設定は変えない。commit の題は日本語、末尾に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。branch は消さない。

## 区切り 1

1. **内訳を測る：** 軽い template、重い template（球 100 個）、B の写しで、エンジンの profile（`ENGINE_GPU_PROFILE_DIRECTORY` と `summarize-engine-profile.cjs`）で CPU の phase と GPU の pass の時間を取る。重い template は「CPU と GPU のどちらが占めるか」と「球 1 個あたりの CPU・GPU の費用」をはっきりさせる（球の数を 0／25／100／400 で変える等）。必要なら Nsight で GPU の上位の pass を 1 回。
2. **大きい順に直す：** 上の測定で大きい順に、上の「検査を弱めない」の形で毎 frame の CPU 費用を減らす。物体ごとに増える費用（per-object の検査、確保、uniform の詰め替え、draw の提出）を優先する。GPU 側は、画像を変えずにできるもの（無駄な pass・clear・copy、barrier の過剰、解像度の取り違え）だけ。
3. **前後を測る：** 同じ fixture・同じ条件で、変更前後を交互に各 3 回（軽い template、重い template、B）。GPU1 の平均・p95、CPU の phase、GPU の pass。60 FPS（16.67 ms）に届いたかを書く。前の区切りの値は置き換えず並べる。
4. **確認：** 上の画像の hash、検査の負例（入力を変えた frame で検査が走る、壊れた入力が今と同じ code で拒否される）、候補失敗時の旧 owner 保持、資源回収、`dev-game.ps1` の C# 交換、NativeAOT は触った経路で 1 回、隔離した SDK の export（公開しない）。
5. **報告：** `artifacts/engine-frame-cost/stage1/report.md`（日本語、人は they/them）。省いた検査の一覧と条件、直したものと効果、残る大きい費用と次の案。最後のメッセージは `artifacts/engine-frame-cost-last-message-1.md` に、日本語で、最後にだけ書く。**ここで止まる。**

## 区切り 2（2026-11-13、区切り 1 の報告を受けて）

区切り 1 は受け入れる（`codex/frame-cost` `6bd30a5`）。球 100 個の caller loop の平均は 22.1〜23.6 ms から 17.0〜17.4 ms になった。B の frame 契約検査は 3.9〜4.6 ms から 1.4〜1.6 ms になった。まだ 16.67 ms には届いていない。同じ branch で続ける。始めに `origin/engine`（今は `64918d2`）を merge し、`AGENTS.md` の重なりを解く（両方の行を保つ）。

1. **Scene の構築の費用：** 球 100 個で、caller の中の Scene の構築に平均約 7.5 ms 残っている（1 個あたり約 75 µs）。renderer の準備 phase にも約 2.7〜3.7 ms 残っている。次の 4 つに分けて測る。
   - builder の作成
   - mesh／material の登録と検査
   - 資源の準備
   - snapshot の作成

   大きい順に、区切り 1 と同じ形で直す。前の結果を使うのは、入力が前と同じと証明できたときだけ。入力が変われば同じ検査を行う。省いた検査とその条件を一覧にする。
2. **物体の数の上限：** 400 個は、個別の mesh／material が既存の登録上限 128 件に当たり、`SCENE_BUILDER_CAPACITY` で止まった。上限は変えない。次を確かめる。
   - (a) 同じ mesh と material を共有した 400 個（作者が普通に書く形）が通るか。その時間。
   - (b) 個別の 400 個が明示の DeviceBudget で通るか。その時間。
   - (c) `SCENE_BUILDER_CAPACITY` の診断が、共有の書き方と DeviceBudget の宣言の仕方を具体的に案内するか。案内しなければ、直し方を足して索引に登録する。新しい未登録の code を拒否する検査を通す。
3. **B の GPU：** `user-composite`（作者の Shader）と GPU fence の待ちが大きい。`.agents/skills/llmgameengine-gpu-profiling/SKILL.md` に従い、Nsight で 1 回、B の 1 frame の GPU の時間の内訳を取る。調べるのは、エンジン側の pass（copy、consumer、clear、barrier）の空き・重複・解像度の取り違えがあるかどうか。作者の Shader の中身は変えない。直せるのは、画像を変えないエンジン側のものだけ。Nsight に管理者の権限が要るなら、止めて報告に書く（権限・driver・clock・Windows の設定は変えない）。
4. **前後を測る：** 区切り 1 と同じ fixture・同じ条件で、交互に各 3 回。対象は軽い template、球 25／100、共有 400 個、B。区切り 1 の値は置き換えずに並べる。16.67 ms に届いたかを書く。
5. **確認：** 区切り 1 と同じ範囲。
   - 指定画像の hash、球 100 個の画像 `b54919da…`、B の view1 `0f5f6961…`
   - 変更した入力の再検査、失敗時の旧状態の保持、資源回収
   - `dev-game.ps1` の C# 交換、NativeAOT は触った経路で 1 回
   - 隔離した SDK の export（公開しない）
6. **報告：** `artifacts/engine-frame-cost/stage2/report.md`（日本語）。最後のメッセージは `artifacts/engine-frame-cost-last-message-2.md` に、日本語で、最後にだけ書く。**ここで止まる。**

守ることは区切り 1 と同じ。別の Codex が `engine-iteration` で GPU を使う作業（動く太陽の影）をしているので、測定・GPU・重い Build は必ず `gpu.lock` を取る。

## 区切り 3（2026-11-13、区切り 2 の報告を受けて）

区切り 2（`8ec495b`）は受け入れるが、効果は小さく、統合の前に確かめることがある。

**区切り 2 の結果**
- 球 100 個の平均は 17.10〜17.25 ms から 16.99〜17.07 ms になった。p95 は 2 組で悪化した。
- 共有 400 個と B は、p95 が全 3 組で悪化した。
- 128 件の上限の案内と、DeviceBudget の 400 個は良い。

**統合の前に確かめること**
- **動く camera が遅くなっていないか。** 区切り 2 で camera の headroom の事前走査を外したので、camera が変わる frame では全頂点を毎回検査する。ゲームの camera は普通は毎 frame 動くので、ここが遅くなっていれば統合できない。
- **頂点ごとの検査を毎 frame 行う作りそのもの。** 物体と頂点の数に比例する CPU 費用が残る主な原因と考えられる（未確認）。Three.js との差もここにある。

同じ branch で続ける。

1. **動く camera の測定：** 毎 frame camera が動く fixture（球 100 個と共有 400 個。camera が円を描いて回る等）を作る。次の 3 つを交互に各 3 回測る：基点 `c094604`、区切り 1 の `6bd30a5`、区切り 2 の `8ec495b`。平均・p95 と、頂点の検査にかかる時間を書く。区切り 2 が区切り 1 より遅いなら、その原因を書く。
2. **頂点ごとの毎 frame 検査を、物体ごとの保守的な証明に置き換える：**
   - mesh の登録時に一度だけ、頂点の有限性と境界（AABB や半径）を検査して記録する。
   - 毎 frame は、World／ViewProjection／LightViewProjection と記録した境界から、「全頂点が数値の headroom の内側にある」ことを保守的に証明する。例：境界の 8 隅を変換し、行列の norm から誤差の上限を足す。
   - 証明できない instance だけ、今の全頂点の検査を行う。
   - 証明の式・誤差の扱い・浮動小数の丸めの上限を spec に書く。
   - 「証明が通るのに、実際には headroom を超える頂点がある」入力を作れないことを、境界の上の頂点・極端な行列・NaN／Inf の負例で確かめる。
   - 今の検査が拒否する入力は、同じ code で拒否されること。
3. **前後を測る：** 静止 camera と動く camera のそれぞれで、球 25／100、共有 400、B を、区切り 2 と交互に各 3 回測る。区切り 1・2 の値は置き換えずに並べる。
4. **確認：** 区切り 2 と同じ範囲（画像の hash、変更した入力の再検査、失敗時の旧状態の保持、資源回収、`dev-game.ps1`、NativeAOT は 1 回、隔離した SDK）。新しい証明について、moving-camera と scene-frame の各 suite を通す。
5. **報告：** `artifacts/engine-frame-cost/stage3/report.md`（日本語）。最後に統合を勧める commit を書く。区切り 2 の変更を外した方が良ければ、そう書く。最後のメッセージは `artifacts/engine-frame-cost-last-message-3.md` に、日本語で、最後にだけ書く。**ここで止まる。**

Nsight は区切り 2 で `ErrorOutOfHostMemory` だったので、この区切りでは使わない。守ることは区切り 1 と同じ。
