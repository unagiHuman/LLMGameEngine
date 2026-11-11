# 作業指示書：GPU2 をふだんのゲームで使えるようにする（2026-11-11）

ユーザー指示「GPU は使えるようにして、ビルド高速化、検討。」の前半。区切り方式で進める。**Codex は 1 区切りずつ行い、報告を書いて止まる。** Claude が報告を読んで、次の区切りを指示する。

## 背景（根拠）

- 速度と標準部品の統合（engine `e4fba5d`、SDK `20261110-195252-e4fba5d`）で、SDK の local window に GPU2（CPU と GPU を重ねる）の明示 opt-in が入った。B の写しは GPU2 で平均 22.9→17.6 ms（View 1）、28.0→17.8 ms（View 7）、p95 は 23 ms 前後（[I2 報告](../artifacts/engine-speed-parts-integration/I2/report.md)）。
- ただし、GPU2 は **fused Deferred の shared presentation だけ**が対象。新しいゲームの既定 template（`assets/templates/game-skeleton`、`ForwardRenderer.CreateDefault` と同期の `CreateWindowPresenter`）は `GPU_FRAMES_FUSED_DEFERRED_REQUIRED` で拒否され、GPU1 のまま（[区切り 3a](../artifacts/engine-frame-overlap/stage3a/report.md)）。何も指定しない LLM 制作では効果が出ない。
- GPU2 で未対応のもの：UI の文字の重ね描き（`UI_OVERLAY_SYNCHRONOUS_FRAME_REQUIRED`）、動く方向光の影。B はどちらも自作した（[比較の報告](../artifacts/threejs-comparison/report.md)）。
- 表示は FIFO 固定で、非 vsync（mailbox／immediate）を選べない（同上「速度」の条件の差）。
- 先に読む：[CPU と GPU の重なりの作業指示](engine-frame-overlap-workorder.md) と各区切りの報告（`artifacts/engine-frame-overlap/stage1|stage2|stage3a/`）、[レンダースレッド・Frame 別 GPU 所有](render-thread-inflight-progress.md)、[Temporal を含む GPU2](render-temporal-inflight-progress.md)、[公開 thread 契約](../spec/render-thread-v1.md)。一から作り直さない。

## 目標

LLM が SDK の既定 template から作ったゲームが、**何も追加で指定しなくても** CPU と GPU を重ねて動くこと。文字の重ね描きと present の方式の選択も同じ経路で使えること。既定を GPU2 にするかどうかは、安全性と互換の確認の結果で決める（暗黙の代替はしない）。

## 作業の場所

- 既存の worktree `artifacts/worktrees/engine-frame-overlap`（branch `codex/frame-overlap` は engine に merge 済み）で、`origin/engine`（`e4fba5d`）から新しい branch `codex/gpu2-default` を作る（`git switch -c`）。共有の `artifacts/worktrees/engine` には書かない。
- 代表 workload：B の写し（I2 で使ったもの、または `games/cmp-B-1/deliverables/source` を作業フォルダへ写す。`cmp-B-1` には書かない）、tidal-cove の既定 Scene、公開 SDK の `new-game.ps1` で短いパスに作った新しいゲーム。
- 結果は `artifacts/engine-gpu2-default/stageN/`。

## 守ること

- 型・所有権・保存・資源寿命・History の契約、診断コード、baseline、性能予算を緩めない。既定の絵（tidal-cove の既定画像 `d66bb2fa…dec053`、既存 baseline）を変えない。
- GPU を使う間は `artifacts/breaker-swash-r4/gpu.lock` を持つ。他の lock があるときは 30 秒ごとに待つ（消さない）。もう 1 系統（Build の高速化の検討）が同時に動くので、時間の測定ではその時点の CPU 負荷と lock の状態を記録する。
- dotnet の全 process に `DOTNET_NOLOGO=1`、`DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`、`DOTNET_GENERATE_ASPNET_CERTIFICATE=false`。Windows・証明書・電源の設定は変えない。
- commit は `codex/gpu2-default` へ。engine への merge・push・SDK の公開は Claude の指示のあと。commit の題は日本語、末尾に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。

## 区切り 1：調べて設計する（本体の変更なし）

1. **Forward が対象外の理由：** GPU2 が fused Deferred を要求する理由を code と進捗文書から具体的に書く（frame ごとの資源の所有、History、readback、候補交換、shared presentation のどれが Deferred 前提か）。Forward の template の経路で GPU2 にするために足りないものを列挙する。
2. **文字の重ね描き：** `UI_OVERLAY_SYNCHRONOUS_FRAME_REQUIRED` の理由と、GPU2 で overlay を frame ごとに所有させる方法。
3. **present の方式：** FIFO 以外（mailbox／immediate）を公開 option として選べるようにする方法と、選べない device での診断。
4. **動く方向光の影：** GPU2 で使えない理由があるか（無ければ「別の作業」と書く）。
5. **設計：** 次を 2〜3 案。効果の見込み（新しいゲームと B の写しで ms）、変更範囲、危険、確認方法。推す案を 1 つ選ぶ。template の既定を GPU2 にする条件（どの確認が通れば安全と言えるか）も書く。
6. 報告：`artifacts/engine-gpu2-default/stage1/report.md`（日本語）。最後のメッセージは `artifacts/engine-gpu2-default-last-message-1.md` に、最後にだけ書く。**ここで止まる。**

## 区切り 2：案 1 を実装する（2026-11-11、Claude の指示）

区切り 1 の報告（`artifacts/engine-gpu2-default/stage1/report.md`、commit `0df2db4`）の**案 1**で進める。

1. Forward（`ForwardRenderer.CreateDefault` の経路）を既存 GPU2 owner の shared presentation へ拡張する。slot ごとの upload・query・Fence と、共有の color／depth／shadow の frame 境界の依存を、報告の設計どおりに接続する。架空の History は足さない。
2. 文字・画像の overlay を slot の提出に組み込む（slot 別の頂点・動的 descriptor、texture は参照する全 frame の Fence まで退役させない）。`UI_OVERLAY_SYNCHRONOUS_FRAME_REQUIRED` は、対応した経路では出さず、対応外の経路では今の診断を保つ。
3. present の方式を公開 option（FIFO 既定、Mailbox、Immediate）として選べるようにする。未対応 device は `GPU_PRESENT_MODE_UNSUPPORTED` などの具体的な診断で拒否し、FIFO に黙って代えない。
4. default の shader paths から GPU2 の owner／presenter を作る公開の入口を足す（明示 opt-in）。**template の既定はまだ変えない。**
5. 確認：報告の「template を GPU2 既定にする条件」の 1〜4 のうち、明示 opt-in で確かめられるもの。新しいゲーム（公開 SDK の `new-game.ps1` で短いパスに作り、統合した source から隔離した場所へ出力した SDK にbindし直す）で GPU1／GPU2 の画像一致（HUD の文字の変化・文字無し・resize を含む）、候補失敗時の旧 owner 保持、資源回収。tidal-cove の既定画像が `d66bb2fa…dec053` と一致。NativeAOT は触った経路で 1 回。
6. 時間：新しいゲームの GPU1／GPU2、FIFO と Mailbox／Immediate（対応していれば）を、Profile なしの 30 秒で 1 回ずつ。測る直前の CPU 負荷・重い process・lock を記録する。もう 1 系統（見た目の部品）が同時に動くので、Build と重なった値には印を付ける。
7. 報告：`artifacts/engine-gpu2-default/stage2/report.md`。最後のメッセージは `artifacts/engine-gpu2-default-last-message-2.md` に、最後にだけ書く。**ここで止まる。** 既定化は、この報告を読んで Claude が判断する。

## 区切り 3：template の既定を GPU2 にする（2026-11-11、Claude の指示）

区切り 2 の報告（`artifacts/engine-gpu2-default/stage2/report.md`、commit `3743ade`）を読んだ。Forward の GPU1／GPU2 の画像一致（CoreCLR・NativeAOT 各 4 条件）、候補失敗時の旧 owner 保持、資源の回収、tidal-cove の既定画像と B の 2 視点の一致を確認した。既定化へ進む。区切り 1 の「template を GPU2 既定にする条件」のうち、まだ確かめていないものを埋める。

1. **template の既定：** `assets/templates/game-skeleton`（SDK の新しいゲーム）を `RenderThreadWindowPresenter.CreateDefault`（capacity 2、FIFO）に切り替える。同期の GPU1 へ戻す明示の option を残し、生成されたコードと getting-started に戻し方を書く。既存のゲーム、公開 GPU1 の API、旧 template で作ったゲームの Build は変えない。対応外の条件（例：package 型 presenter で非空の画像 UI）は今の具体的な診断を保ち、黙って GPU1 に代えない。
2. **package 型 presenter の画像 overlay：** `DevelopmentPipelinePackage.CreateThreadedWindowPresenter` に image-overlay shader を渡す公開の入口を足し、Deferred／package のゲーム（B の形）でも GPU2 で HUD を描けるようにする。既存の package schema・保存契約を変えずに足せるならこの区切りで行い、変えないと足せない場合は理由と案を書いて Backlog に残す。
3. **残りの確認（区切り 1 の条件 2〜4）：**
   - 短い Camera 移動（例：数十 frame の決まった移動）での GPU1／GPU2 の画像一致。新しいゲームの既定 template で。
   - Reload と Close：明示 Reload の成功・失敗（旧版保持）と、GPU2 で frame が先行しているときの Close。producer／consumer／NT の回収。
   - device failure：既存の fixture で再現できるなら確かめる。できなければ未確認と書く。
   - **入力の遅れ：** GPU2 は frame を 2 つまで先行させるので、入力から表示までが延びうる。FIFO で GPU1／GPU2 の「入力を受けた frame から、その frame の Present までの時間」を測り、ms と frame 数で書く。延びが 1 frame を超えるなら、既定化の判断材料として報告する（既定化は止めずに、結果を並べる）。
4. **時間（Profile なし、30 秒、各 1 回）：** 既定 template の新しいゲーム（GPU2 既定）と GPU1 の option。tidal-cove と B の写しは GPU1／GPU2（B は 2 ができた場合 HUD ありで）。区切り 2 と同じく、直前の CPU 負荷・重い process・lock を記録する。見た目の部品の系統が同時に動くので、Build と重なった値には印を付ける。
5. NativeAOT は template の経路で 1 回。`vswhere.exe` の PATH は区切り 2 と同じく process 内で補う（Windows の設定は変えない）。
6. 報告：`artifacts/engine-gpu2-default/stage3/report.md`。最後のメッセージは `artifacts/engine-gpu2-default-last-message-3.md` に、最後にだけ書く。**ここで止まる。** engine への merge・push・SDK の公開は、この報告を読んで Claude が指示する。

## 区切り 4：軽いゲームの遅れを直してから既定にする（2026-11-11、Claude の指示）

区切り 3 の報告（`artifacts/engine-gpu2-default/stage3/report.md`、commit `b6ce48b`）を読んだ。重い Scene の効果は大きい（tidal-cove 44.9→26.0 ms、B 26.9→19.2 ms）。一方、新しいゲームの既定 template では GPU2 の得は無く、**入力から Present までが平均 15.0→28.7 ms、p95 17.5→48.8 ms（1→3 frame）、caller loop の p95 が 19.2→50.3 ms** に悪化した。新しいゲームのすべてに効く既定なので、engine へ入れる前にここを見る。単回の値なので、まず本当の差かを確かめる。

1. **差の確認：** 新しい template の FIFO、GPU1／GPU2 を交互に 30 秒ずつ各 3 回。区切り 3 の値は置き換えず、並べて書く（直前の CPU 負荷・重い process・lock を記録）。p95 50 ms の frame が何を待っているか（simulation、slot の空き待ち、Present、Fence）を frame ごとの区間で分ける。
2. **入力の受付を遅らせる：** 区切り 3 の報告のとおり、入力の受付のあとで「満杯時に oldest の Present を待つ」ので、その待ちの分だけ入力が古くなる。**slot が空くのを待ってから、event pump と入力の受付と simulation を行う**順序にする（公開の入口、例：frame の開始で slot を待つ API。名前は既存の慣例に合わせる）。template をこの順序にする。先行 frame 数の上限や Fence の契約は変えない。受付済みの frame の snapshot 不変も保つ。
3. **軽い Scene で積み上げない：** GPU の処理が短くて FIFO の待ちが支配的なときに、キューが常に満杯（2 frame 分の遅れ）にならない pacing ができるか試す（例：直近の Present 完了の間隔から、次の frame の開始を遅らせる。`VK_KHR_present_wait` が使える device では、それを使う。使えない device の扱いを診断と文書に書く）。重い Scene の効果を失わないこと（tidal-cove と B の平均を区切り 3 と比べる）。実装が大きくなるなら、案と見込みを書いて、2 までで止めてよい。
4. **目標（目安）：** 新しい template の FIFO で、GPU2 の入力→Present の平均が GPU1 + 1 frame 以内、p95 が 2 frame 以内、caller loop の p95 が GPU1 と同程度。届かなければ数字を書く（基準を緩めない）。
5. **確認：** GPU1／GPU2 の画像一致（HUD 4 条件と Camera 移動 40 frame）、資源回収、tidal-cove の既定画像 `d66bb2fa…dec053`。NativeAOT は触った経路で 1 回。実 Vulkan device loss は未確認のままでよい（Backlog に書く）。
6. 報告：`artifacts/engine-gpu2-default/stage4/report.md`（日本語）。最後のメッセージは `artifacts/engine-gpu2-default-last-message-4.md` に、日本語で、最後にだけ書く。**ここで止まる。** 統合は Claude が指示する。

## 区切り 5：軽いゲームのまとめ撃ちを直し、既定を決める（2026-11-11、Claude の指示。系統が空いてから）

区切り 4 の報告（`artifacts/engine-gpu2-default/stage4/report.md`、commit `7357cc8`）を読んだ。入力→Present の目安は満たした。しかし caller loop の p95 は GPU2 だけ 50 ms 前後で、変更前の 3 組（CPU が静かな条件を含む）でも再現している（GPU1 は 19 ms 前後）。平均は 16.67 ms のままなので、**軽い Scene で frame をまとめて出して、3 vblank 分止まる形**に見える。私の仮説：Present を「満杯のとき oldest だけ」行うため、swapchain の余裕の枚数を含めて数 frame が一気に進み、その後 acquire／Present で 3 frame 分待つ。既定にする条件（「loop の p95 が GPU1 と同程度」）を満たしていないので、**このままでは既定にしない**。重い Scene の悪化は Windows Update（`wuaucltcore`／`tiworker`）と別 track の Build が重なっていて判定できない。

1. **仮説の確認：** frame ごとの submit・Present 呼出し・Present 戻り・Fence 完了・acquire の時刻を並べ、まとめ撃ちの有無と周期を確かめる。swapchain の image 数と FIFO の実際の queue 長も書く。仮説が違っていたら、実際の原因を書く。
2. **修正：** 待ちが Fence 完了で済む frame は、満杯を待たずに Present する（受け付けた順序・上限 2・snapshot 不変・退役の契約は変えない）。`VK_KHR_present_wait`／present ID が使える device では frame の開始を実際の表示に合わせる。使えない device は有界の FIFO のまま動かし、使えないことを観測値で返す（黙って代えない）。重い Scene では capacity 2 の重なりを保つ。
3. **測定：** 測定中は自分の Build を走らせない。別 track の Build と Windows Update が重なっていない窓を選ぶ（待っても 30 分で窓が無ければ、重なった印を付けて測る）。新しい template は GPU1／GPU2 を交互に各 3 回。B と tidal-cove は GPU1／GPU2 を各 2 回（区切り 4 の値は置き換えず並べる）。
4. **既定の判断：** 新しい template の GPU2 の caller loop p95 が同じ組の GPU1 の 1.25 倍以内、入力→Present の平均が GPU1 + 1 frame 以内、p95 が 2 frame 以内、重い Scene の平均が GPU1 より速い。これを満たせば template の既定を GPU2 のままにする。満たさなければ、**template の既定を GPU1 に戻し**、`--gpu2` の明示 option（getting-started に、重い Scene での効果と遅れの数字を書く）にして commit する。どちらの場合も、engine へ統合できる状態で止まる。
5. 確認：GPU1／GPU2 の画像一致（HUD 4 条件と Camera 移動 40 frame）、資源回収、tidal-cove の既定画像 `d66bb2fa…dec053`、NativeAOT は触った経路で 1 回。証拠の出力先を間違えて既存のログを上書きしない（出力先は stage ごとの新しい directory にする）。
6. 報告：`artifacts/engine-gpu2-default/stage5/report.md`（日本語）。最後のメッセージは `artifacts/engine-gpu2-default-last-message-5.md` に、日本語で、最後にだけ書く。**ここで止まる。**
