# GPU2 を既定ゲームへ：進捗

2026-11-11：第2回統合 R2。区切り5の判断どおり template は GPU1 既定、GPU2 は `--gpu2` 明示。FXAA／overlay と統合し、代表確認と engine 反映・公開 SDK の証拠は共通 root の `artifacts/engine-round2-integration/R2/report.md` を参照。実 device loss、present-wait 非対応 device、長時間の入力・tail 性能は継続。

## 2026-11-11：区切り1、調査・設計

`origin/engine` `e4fba5d` から `codex/gpu2-default` を作成。既定 skeleton は同期 Forward で非空の文字 overlay を持ち、現行 GPU2 は fused Deferred shared presentation のみ、overlay も明示拒否する。Forward の描画意味を保った GPU2 と frame 別 overlay を推奨し、FIFO／mailbox／immediate の明示選択、失敗時の旧版保持、既定化に必要な画像・資源・性能確認を設計した。方向光 shadow は光方向が既存 layout に固定され、移動方向への拡張は別作業。詳細・選択肢・既存の単回測定の制限は共通 root の `artifacts/engine-gpu2-default/stage1/report.md`。

今回は静的調査のみで production／template／画像 baseline の変更・Build・GPU 実行・新規時間計測はない。GPU2 既定化・60 FPS・画質は未受理。engine merge／push／SDK 公開なし。
## 2026-11-11：区切り2、明示 opt-in

Default Forward を frame slot／shared publication に接続し、画像 UI は frame 別頂点と immutable texture descriptor で合成、texture 集合の変更時は先行 frame を drain する。default shader paths の `RenderThreadWindowPresenter.CreateDefault` と FIFO／Mailbox／Immediate の明示選択を追加し、未対応は診断で拒否する。既定 template は同期のまま。package 型 local presenter は画像 overlay shader の入力口がなく、非空画像 UI では従来の `UI_OVERLAY_SHADERS_REQUIRED` が残る。

公開 SDK から生成し隔離 SDK に接続したゲームでは CoreCLR／NativeAOT とも GPU1／GPU2 の HUD 初期・変更・なし・Resize 4画像が一致、native 候補失敗後の旧 owner と回収を確認。tidal-cove 既定 hash と B の2視点も一致。新ゲームの Profile なし各30秒・FIFO の caller loop 平均／p95 は GPU1 17.12／25.07 ms、GPU2 16.85／24.58 ms。Mailbox／Immediate は scanout ではない caller loop が約0.79〜1.02 ms。測定条件・CPU・lock・失敗原本・未確認は共通 root の `artifacts/engine-gpu2-default/stage2/report.md`。画質・物理 scanout・全 frame 60 FPS・template 既定化は未受理。作業 branch のみ、merge／push／SDK 公開なし。

## 2026-11-11：区切り3、template の GPU2 既定

新しい skeleton の local window を FIFO／capacity 2 の `RenderThreadWindowPresenter.CreateDefault` に変更し、第3引数 `--gpu1` で従来の同期経路を明示できる。window 破棄前に先行 frame を drain する。既存の同期 API と既存 template で生成した game は維持。package 型 presenter は既存 package／保存 schema を変えず image-overlay shader を options で受け取り、shader 未指定の非空 overlay は従来の診断を維持する。同期経路にも明示 shader の overload を追加した。

実 GPU で Forward と package HUD の代表画像・不正候補保持と資源退役を確認。Live GPU2 の既存 full-candidate Reload は invalid source 後の旧画像保持・2回の成功・全 owner 退役を確認。異なる最適化経路の fixture 失敗、device failure の未確認、条件と詳細は共通 root の `artifacts/engine-gpu2-default/stage3/report.md`。既存画像・画質・全 frame 60 FPS・物理 scanout や他 Target の認証を意味しない。作業 branch のみ、merge／push／SDK 公開なし。

新規 template の決定的 camera 移動は GPU1／GPU2 40 frame で一致。CoreCLR／NativeAOT の既定 smoke 各16 Present、`--gpu1`、先行2 frame の Close と回収を確認。各30秒の caller loop 平均／p95 は template GPU1 16.67／19.18 ms・GPU2 16.68／50.29 ms、B HUDあり GPU1 26.91／36.05 ms・GPU2 19.22／22.78 ms、tidal GPU1 44.91／68.45 ms・GPU2 25.97／34.02 ms。入力受付から Present 完了は GPU1 平均15.04 ms・p95 1 frame、GPU2 28.73 ms・p95 3 frame。並行 track の worker を一部で観測した単回計測であり、物理 scanout ではない。

Backlog：FIFO の GPU2 入力遅延は p95 が GPU1 より2 frame長い。frame tail と合わせ改善・再評価を残す。実 device loss の注入、他 GPU／Target、画質・長期60 FPSは未確認。CPU の模擬終端 failure は25項目成功、実 device loss の証拠ではない。

## 2026-11-11：区切り4、入力受付前の空き待ち

`RenderThreadWindowPresenter.WaitForFrameSlot()` を追加し、queueが2件で満杯のときだけ最古の完了・Present・exact Releaseを待つ。新 template と SDK 例は event pump／入力受付・simulation の前に呼ぶ。容量2・FIFO・受理済み snapshot は維持。公開 API の実GPU fixture で snapshot 不変・再受付・回収、template で HUD 4条件と camera移動40 frame の GPU1／GPU2 画像一致、NativeAOT smoke、tidal既定 hash を確認。

各30秒×3組の変更前では GPU2 入力→Present p95 が48.29〜49.49 ms／3 frame、変更後は39.21〜48.31 ms／2 frame。同組 GPU1との差の平均は8.60〜10.21 ms。ただし変更後 GPU2 caller loop p95 は52.88〜59.81 msで GPU1 と同程度には届かず、重い Scene の GPU2 も B 28.41 ms・tidal 31.60 msと区切り3より遅い。別track buildと高CPUがあり単回の因果は未確定、性能維持は未確認。各系列の負荷・lock・失敗と検証は共通 root の `artifacts/engine-gpu2-default/stage4/report.md`。作業 branch のみ、merge／push／SDK公開なし。

Backlog：adaptive pacing／`VK_KHR_present_wait` の capability・未対応診断・lifetime設計と、軽重 Scene の再評価。consumer copy Fence 観測待ちが長いが GPU実時間やscanoutの単独原因とは断定できない。実 device loss、全Target・長期60FPS・画質も未確認。区切り3の probe-build-v1 の一部ログを今回の出力先誤りで上書きしたため、来歴と復元できない範囲を区切り4報告に保持。

## 2026-11-11：区切り5、frame回収の偏りと既定判断

軽いSceneの長いloopは、入力後の無制限回収で同じloopにPresentが最大3回入り、各consumer copy Fenceを待つことを実時刻で確認。`WaitForFrameSlot` は入力前に完了済み最古frameも回収し、1呼出し1件に制限。FIFOのpresent ID／present wait対応deviceでは直近IDに有限timeoutを指定し、非対応とtimeoutは観測値に出す。順序・capacity 2・snapshot・exact Releaseを維持し、OUT_OF_DATE時の再作成と再作成失敗時の終端を追加。注入したOUT_OF_DATEからの実GPU再作成・次画像一致・回収を確認したが、実device lossと実再作成失敗は未確認。

最終コードの新ゲーム各30秒×3組ではGPU2のcaller loop p95は同組GPU1の0.863〜1.086倍、入力p95は2 frame。ただし入力平均差18.08〜18.74 msはGPU1＋1 frameを超えたため、skeletonの既定をGPU1／FIFOへ戻し、`--gpu2`を明示optionとする。GPU1／GPU2のHUD 4条件・camera移動40 frame画像一致、両Runtimeの既定・opt-in smoke、海の既定hashと資源回収を確認。B・tidal各2組は修正前binaryでGPU2平均が速いが、tidalの1組目GPU2は別track buildと重なった。全track確認の見落としと訂正、CPU・lock・raw・未確認の詳細は共通rootの `artifacts/engine-gpu2-default/stage5/report.md`。正式性能受入・画質・物理scanout・全frame60 FPSは未認証。今回の指示により作業branchのみ、engine merge／push／SDK公開なし。

Backlog：軽いSceneの入力平均をGPU1＋1 frame以内に抑えるpacing、FIFOでpresent-wait非対応の実device、実際のWSI OUT_OF_DATE・再作成失敗・device loss、重いSceneの新loop使用時と別buildのない比較。Vulkanのpresent-wait timeoutは実装依存で指定時間を超えて復帰し得る。実FIFO queue長と物理scanout時刻は未観測。
