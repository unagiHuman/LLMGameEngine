# 作業指示書：LLM が API と直し方を見つけやすくする（2026-11-12）

ユーザー指示「時間のかかる作業を選んで進めておいて」（`plans/threejs-gap-handoff-2026-11-12.md` の「夜間の作業キュー」系統 B、「残っている差」4）。**Codex は区切り 1 を行い、報告を書いて止まる。** merge、push、公開はしない（統合は別の区切りで出す）。

## 背景

- B-1 は SDK の文書・API を 117 回読み（約 9 分）、それでも API の取り違えや未対応の式で Build に失敗した。光の向きが動く影、トーンマップ、文字の重ね描き、Shader の式の小さなコンパイラを自作した（`artifacts/threejs-comparison/report.md` の「手間」）。
- 今の SDK には `find-api.ps1`、`docs/api-index.json`、診断コードの索引、`examples/` に 9 例（coastal-water、device-budget、gpu2-local-window、offscreen-capture、physics-preview、shader-expression、small-text、state-checkpoint、tonemap）がある。
- 診断コードの索引には、未登録の候補が約 5,000 件ある（内部用を含む。R4 の報告の Backlog）。
- Build 失敗の直し方は `codex/build-failure-hints` で足した（`artifacts/engine-build-failure-hints/stage1/report.md`）。

## 守ること

- 文書や索引を手で写さない。source の定義（例外の code、公開 API）から生成するか、source と照合する検査を付ける。存在しない API や code を書かない。
- 既存の検査・上限（文書の大きさの上限を含む）を緩めない。上限に当たるなら、内容を目的別の頁へ移す。
- 作業場所は `artifacts/worktrees/engine-iteration`。`origin/engine`（`c094604`）から `codex/api-discovery` を作る（今の `codex/cache-budget-default` に未 commit の変更がないことを先に確かめる）。
- 同時に別の Codex が `artifacts/worktrees/engine-frame-overlap` で 60 FPS の既定の**測定**を行う。測定を乱さないよう、dotnet の Build・SDK の export・テストの一括実行など重い処理は、`artifacts/breaker-swash-r4/gpu.lock` を取ってから行う（GPU を開く処理は当然取る）。他の lock があれば 30 秒ごとに待ち、消さない。
- 共有の `artifacts/worktrees/engine`、`engine-frame-overlap`、`engine-integration`、`engine-round4*`、公開 SDK には書かない。`games/cmp-A-1`、`cmp-B-1`、`sdk-cmp`、`sdk-cmp-2`、`rp-b1-*` には書かない（読むのは可）。
- dotnet の全 process に `DOTNET_NOLOGO=1`、`DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`、`DOTNET_GENERATE_ASPNET_CERTIFICATE=false`。Windows・証明書・電源の設定は変えない。commit の題は日本語、末尾に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。branch は消さない。

## 区切り 1

1. **診断コードの棚卸し：** source の中の診断コード（`RenderContractException` 等の例外の code、SDK の script が出す code）を機械的に集め、次に分ける。
   - 作者が SDK の公開 API・template・script を使って実際に出会いうるもの
   - 内部だけのもの（理由を書く）
   分け方の規則と一覧を `artifacts/engine-llm-api-discovery/stage1/codes.json` に。
2. **登録：** 作者が出会いうる code を、効く順（B-1 と評価の記録に出たもの、公開 API の入口に近いもの）に索引へ登録する。各 code に原因・直し方・関連する型・作例か頁。数が多ければ、この区切りで登録した数と残りの数を書く。**索引に無い作者向けの code を見つける検査**を足す（既存の未登録は許可一覧で明示し、新しい未登録を拒否する）。
3. **写せる作例：** B-1 の記録（`artifacts/threejs-comparison/runs/B-1/transcript*.jsonl`）から、B が API を探した・自作した・取り違えた作業を数え、上位から作例を足す。候補：光の向きが動く影、既定の見栄えの良い屋外の Scene（空・霧・露出・トーンマップの組合せ）、HUD の文字、入力で動く camera、Scene の中の物体を動かす。既存の例と重ならないものだけ。各例は SDK から作ったゲームとして Build が通り（CPU の test と、GPU を使う例は撮影 1 回）、`find-api.ps1` と `examples-by-purpose.md` から辿れること。
4. **確認：** 新しい検査、`eng/verify-sdk-entry-doc-codes.ps1`、文書の大きさの検査、足した作例の Build と撮影（GPU を使うものは lock を取って）、隔離した場所への SDK の export（公開しない）と、その SDK での `find-api.ps1` の代表の検索。tidal-cove と新しいゲームの既定画像が変わらないこと（`d66bb2fa…`、`0f9dafa5…`）。
5. **報告：** `artifacts/engine-llm-api-discovery/stage1/report.md`（日本語、人は they/them）。最後のメッセージは `artifacts/engine-llm-api-discovery-last-message-1.md` に、日本語で、最後にだけ書く。**ここで止まる。**

## 区切り 2（2026-11-13、区切り 1 の報告を受けて）

区切り 1 は受け入れる（`a47a283`／`2f2eb42`／`701e4ff`、22 code 登録、新しい未登録を拒否する検査、動く光と影の作例）。統合は系統 A の統合の後に別の区切りで出す。同じ branch `codex/api-discovery` の上で続ける。

1. **影の向きを値だけで変える：** 区切り 1 で、named `RenderDirectionalShadow` は向きを変えると layout が変わり、完全な候補の再構築が要ると分かった。B-1 が自作したのはまさに「光の向きが動く影」なので、ここを詰める。layout が変わる理由（投影の範囲、cascade の分け方、資源の大きさ等）を source で特定し、向きと投影の範囲だけの変更を values-only の更新（再 Cook・再確保なし）にできるか調べる。できるなら実装し、毎 frame 向きを変える作例に直す（GPU の時間・確保数を 1 frame の更新前後で測る）。できない理由があれば、理由と次の案を書く。旧 owner の保持・候補失敗・資源回収の契約は変えない。
2. **`find-api.ps1` の速さ：** SDK の `docs/api-index.json` が約 212 MB ある。代表の検索（型、診断 code、自由語）の時間とメモリを測り、遅ければ索引を目的別に分ける（公開型だけの小さい索引を先に引く等）。索引は source から生成のまま、内容を落とさない。文書・索引の既存の検査は緩めない。
3. **残りの作例：** 入力で動く camera、Scene の中の物体を動かす、見栄えの良い屋外の既定（空・霧・露出・トーンマップの組合せ）。既存の例と重なるなら、重なる例の README と `examples-by-purpose.md` の案内を直すだけにする。新しい例は区切り 1 と同じく、SDK から作ったゲームの Build・CPU の test・GPU を使う例は撮影 1 回、`find-api.ps1` と `examples-by-purpose.md` から辿れること。
4. **登録の続き：** 未登録の作者向け候補のうち、B-1 と評価の記録（`artifacts/llm-minigame-eval/` の各 round、`artifacts/threejs-comparison/runs/`）の出力に現れた code を数え、多い順に登録する。登録数と残りを書く。
5. **確認：** 区切り 1 と同じ（新しい検査、`eng/verify-sdk-entry-doc-codes.ps1`、文書の大きさ、隔離した SDK の export、作例の Build と撮影、tidal-cove `d66bb2fa…` と新しいゲーム `0f9dafa5…` の既定画像）。影の値更新で既存の影の画像が変わらないこと（変わるなら理由）。
6. **報告：** `artifacts/engine-llm-api-discovery/stage2/report.md`（日本語、人は they/them）。最後のメッセージは `artifacts/engine-llm-api-discovery-last-message-2.md` に、日本語で、最後にだけ書く。**ここで止まる。**

守ることは区切り 1 と同じ。系統 A の測定中は重い処理に `gpu.lock` を取る。
