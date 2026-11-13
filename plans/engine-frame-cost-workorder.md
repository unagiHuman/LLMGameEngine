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

## 区切り 4（2026-11-13、区切り 3 の報告を受けて）

区切り 3（`e2c4389`）を受け入れる。統合はまだしない。

**区切り 3 の結果**
- 動く camera で良くなった：
  - 球 100 個の頂点の検査が 3.1〜3.4 → 1.8 ms。
  - B は平均 28.3〜28.9 → 23.2〜24.4 ms、p95 は 35.6〜37.1 → 30.4〜32.5 ms。
- 悪くなった（各 3 組すべて）：
  - 共有 400 個の動く camera の p95：18.4〜19.1 → 19.5〜21.1 ms。
  - 静止 B の平均：23.1〜23.6 → 23.9〜24.5 ms。p95 は 29.5〜30.5 → 31.6〜32.4 ms。
- 静止 B は、基点も候補も頂点の検査が 0 ms だった。証明の処理そのもので遅くなったとは考えにくい。
- 動く共有 400 個は、候補でも頂点の検査が 5.2〜5.5 ms 残る。法線行列が単位行列でない instance（回転・拡大）は、全頂点の検査に戻るため（と推測）。
- 球 25・100・400 の平均は約 16.67 ms で、FIFO の 60 Hz に張り付いている。差が出るのは p95 だけ。

同じ branch で続ける。始める前に `origin/engine`（`1788f3f`）を取り込む（rebase でなく merge）。衝突は `AGENTS.md` の現在地だけのはず。双方を残す。

1. **悪化の原因：**
   - 静止 B と動く共有 400 個について、基点（`8ec495b`）と候補を**交互に 6 組**測る。順番の偏りを消すため、組ごとに先後を入れ替える。
   - phase ごとの差を並べる。悪化したのが profiler の phase の中か外か（記録・receipt・比較の処理か、GPU 待ちか）を切り分ける。
   - 区切り 3 で足した処理のうち、証明の外で毎 frame 動くもの（境界の metadata、receipt の再取得、比較）を数え、時間を測る。
   - 候補の code が原因なら直す。測定の揺れなら、その根拠を書く。区切り 3 の値は置き換えずに並べる。
2. **回転・拡大の instance も証明する：**
   - 法線行列が単位行列でない場合（回転・一様／非一様の拡大）にも、保守的な証明を広げる。
   - 法線の変換の上限は、行列の成分の絶対値から求める。逆転置が要るなら、その誤差も上限に入れる。
   - 区切り 3 と同じ負例の考え方で確かめる：境界の直前・直後、極端な行列、特異に近い行列、NaN／Inf。証明が成り立つ例は、すべて今の全頂点の検査と一致すること。
   - 式は `spec/render-60fps-priority-v1.md` に足す。
   - fixture に、回転する instance（共有 400 個の各 instance が回る場面）を足す。
3. **残る CPU の費用の内訳：** 共有 400 個で `validate-assets-scene-uniforms` が約 6 ms 残る。頂点の検査を除いた中身を phase に分けて測り、上位 3 つを書く。安全に減らせるもので、検査を緩めないものがあれば実装する（例：変わっていない入力の再検査を、hash や revision で省く。省けるのは入力が変わっていないと証明できるときだけ）。
4. **前後を測る：** 静止と動く camera で、球 100、共有 400（静止・回転あり）、B を、`8ec495b` と交互に各 3 組。区切り 3 の値も並べる。
5. **確認：** 区切り 3 と同じ範囲（画像の hash、極値の負例、失敗時の旧状態の保持、資源回収、`dev-game.ps1`、NativeAOT は 1 回、隔離した SDK）。
6. **報告：** `artifacts/engine-frame-cost/stage4/report.md`（日本語）。最後に、統合を勧める commit を書く。統合しない方が良いなら、その理由を書く。最後のメッセージは `artifacts/engine-frame-cost-last-message-4.md` に、日本語で、最後にだけ書く。**ここで止まる。**

Nsight は使わない。守ることは区切り 1 と同じ。系統 B が `engine-iteration` で配布前の検証（NativeAOT の Build・撮影を含む）をしているので、測定・GPU・重い Build は必ず `gpu.lock` を取る。

## 区切り 5（2026-11-13、区切り 4 の報告を受けて）

区切り 4（`98df829`）を受け入れる。統合はまだしない。

**区切り 4 の結果**
- 動く camera の B：平均 27.2〜27.7 → 22.0〜23.4 ms、p95 32.3〜34.7 → 26.5〜29.5 ms。実際のゲームに近い条件で、はっきり良くなった。
- 悪くなった（各 3 組すべて、p95 だけ）：
  - 動く共有 400：18.0〜18.5 → 19.0〜19.9 ms。
  - 回転 400：静止は 18.5〜19.0 → 21.6〜26.5 ms、動くは 18.1〜18.6 → 19.0〜20.0 ms。
  - 静止 B：26.0〜29.3 → 27.5〜30.1 ms。
- 共有 400 と回転 400 は、平均がどちらも約 16.67 ms（FIFO の 60 Hz）で変わらない。
- 区切り 3 の製品の 40 ms を超える frame は、presenter の copy fence の待ちが長い（中央値 37〜38 ms）。frame の構築は 0.2 ms。なぜ待ちが増えるかは未確定。

**判断に足りないこと**
今の p95 は CPU の loop の間隔である。これが画面に出る frame の遅れ（vsync の取りこぼし）なのかは、わかっていない。CPU が速く終わると、vsync の境目の近くで提出することになり、待ちが 1 回分増えることがある（仮説）。

同じ branch で続ける。

1. **画面に出た時刻を測る：**
   - 実際の present の間隔を記録する。使えるなら present wait／present id、または swapchain の実 present の時刻を使う。使えないなら理由を書き、次に良い代わりを使う。
   - 同じ run で、CPU の loop の間隔と並べる。
   - vsync を取りこぼした frame の数を数える（33.3 ms 以上の present の間隔）。
   - 条件：静止共有 400、回転 400（静止・動く）、動く共有 400、静止 B、動く B。基点 `8ec495b` と候補 `98df829` を、先後を交代して各 3 組。区切り 4 の値は置き換えずに並べる。
2. **copy fence の待ちの原因：**
   - presenter の source を読む：swapchain の image の数、frames in flight、copy の提出と fence の待ちの時点、acquire／present の順。
   - 長い待ちが起きた frame の前後の時系列（提出、acquire、copy の完了、present）を記録する。
   - 仮説を確かめる。仮説が違えば、見つかった原因を書く。
3. **直せるなら直す：**
   - 既定の GPU1／FIFO の意味、入力の遅れ、画像を変えずに直せる場合だけ直す。例：提出の時点の調整、待ちの位置の変更。
   - 入力の遅れを測り（区切り 1 の測り方と同じ）、悪化しないこと。
   - 直せない、または直すと別の悪化がある場合は、原因と案を書く。
4. **確認：** 区切り 4 と同じ範囲（画像の hash、極値の負例、失敗時の旧状態の保持、資源回収、`dev-game.ps1`、NativeAOT は 1 回、隔離した SDK）。presenter を変えた場合は、GPU2 と window の resize／最小化の既存の suite も通す。
5. **報告：** `artifacts/engine-frame-cost/stage5/report.md`（日本語）。最後に、統合を勧める commit か、統合しない理由を書く。判断の基準：画面に出る取りこぼしが増えないこと（CPU の loop の p95 だけの悪化なら、その根拠を示して統合を勧めてよい）。最後のメッセージは `artifacts/engine-frame-cost-last-message-5.md` に、日本語で、最後にだけ書く。**ここで止まる。**

Nsight は使わない。守ることは区切り 1 と同じ。系統 B が engine への統合（SDK の export と公開を含む）をしているので、測定・GPU・重い Build は必ず `gpu.lock` を取る。
