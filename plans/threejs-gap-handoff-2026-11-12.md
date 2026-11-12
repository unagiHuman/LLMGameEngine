# 引継ぎ：Three.js との差を縮める作業（2026-11-12）

前のセッション（Claude）からの引継ぎ。次のセッションはこの文書を最初に読む。

## 目的と経緯

- **目的：** 同じ課題で、LLM がこのエンジンで作るゲームと Three.js で作るゲームの差を縮める。
- **前回の比較：** 結論は [artifacts/threejs-comparison/report.md](../artifacts/threejs-comparison/report.md)。
  - 見た目：目隠しの判定で、A（Three.js）が 10 視点中 8 で最上位。
  - 速さ：60 FPS は A だけ。B（このエンジン）は約 30〜40 FPS。
  - 作業時間：B は道具の待ちが 3 時間 25 分（Build、Cook 139 回、最終検証の繰返し）。
  - B-1 の最初の 1 時間：最初の Build 成功まで 5.9 分、最初の画像まで 8.5 分。Build 12 回のうち 7 回失敗。
- **その後に入れたもの：** 下の 4 回の統合で入れ、すべて `engine` に統合して公開済み。

| 内容 | 主な結果 | 報告 |
|---|---|---|
| CPU／GPU を重ねる（GPU2）、毎フレームの検査を軽く | 重い場面の 1 frame は B が 25.4〜26.2 → 18.6〜19.3 ms、tidal が 40.4〜42.7 → 23.8〜24.8 ms。入力の遅れが GPU1 より +18 ms あるため、template の既定は GPU1／FIFO のまま、`--gpu2` で選ぶ | `artifacts/engine-gpu2-default/stage5/report.md` |
| ビルドの高速化 | Shader の変更 → 画面：37.6 → 11.85 秒。Material／Scene の変更：6.6 秒。ロジックの変更は 34 秒のまま（内訳：compile 10.8、Cook の wrapper 8.6、SDK の全量検査 4.7）。常駐の `dev-game.ps1` と Reload を追加。ただし既定の game-skeleton は対象外（`GAME_DEV_PROFILE`） | `artifacts/engine-build-speed/stage3/report.md` |
| 見た目の部品 | `CoastalWaterPreset`、FXAA、`DeclareWorldPosition`、`DirectionalSpread`、泡の入力の丸めによる黒化の修正。画質は未受理（水が灰色、泡が見えにくい、雲がぼやける、砂がくすむ） | `artifacts/engine-visual-parts/stage1d/report.md` |
| SDK の入口の文書 | 目的別の入口、template ごとの適用範囲、描画を速くする頁、配布前のチェックリスト。診断コードの索引は 35 → 68 件 | `artifacts/engine-sdk-entry-docs/stage1c/report.md` |
| 最終検証の短縮 | B の変更なし 2 回目の Build が 83.6 → 43.9 秒、Cook が 30.7 → 1.4 秒（`-ShaderCacheFileBytes 2097152` を明示した場合だけ）。B の最終検証の大半は、B が自作した 20,886 frame の監査（約 1,000 秒） | `artifacts/engine-release-verify-speed/stage1/report.md` |

## 今の状態

- **`origin/engine`：** `9cdd7c682751df94430efbf42d98fde43f94e3d5`
- **公開 SDK：** `artifacts/engine-sdk/current.json` が `20261112-032343-9cdd7c6` を指す。
- **統合の記録：** [plans/engine-round2-integration-workorder.md](engine-round2-integration-workorder.md)（区切り R1〜R4）、`artifacts/engine-round2-integration/R1〜R4/report.md`。
- **画像の基準：**
  - tidal-cove の既定：`d66bb2fad2d688008248d3f673b8d79d7db9184abb561bd257377b4a26dec053`
  - 新しいゲームの既定：`0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a`
- **既知の失敗（統合前から。検査は緩めていない）：**
  - `verify-burden-v4-published.ps1` が、2026-10-25 の SDK との `UiCanvas` の署名の完全一致で失敗する。
  - formal の負例の準備で、ゲームの生成が 180 秒の制限に近く、時間切れになることがある。
- **B-2（統合後の SDK で B をもう一度作る測定）：** 準備は済み、**未実行**。ユーザーの指示「制作は一旦とめて」で止めた。
  - 計画：[plans/threejs-comparison-round2-plan.md](threejs-comparison-round2-plan.md)
  - 準備したもの：`artifacts/threejs-comparison/launch-B-2.ps1` など。`games/sdk-cmp-2` は SDK `20261111-075813-0fbcaa8` の写しで、今の公開版より 1 つ古い。

## ユーザーの関心と未決のこと

- **週の利用上限：** ユーザーは Claude の週の利用上限を気にしている。前回の観測は週 56%、リセットは 2026-11-13 16:00 JST。
- **Opus の比較の試行：** **ユーザーの明示の許可なしに始めない。** B-2 も、短い試行も同じ。
  - B-1 は約 100 ドル相当で、5 時間枠の約 1.5〜2 個分を使った。
  - 速さの目安は B が約 20 ドル／時、A が約 14 ドル／時。
- **短い試行の案：**
  - `claude -p --max-budget-usd` で上限を付ける。上限は 1 turn 分超えることがある（$0.05 の上限で $0.315 だった）。
  - 時間の上限も併用する。
  - 未回答の質問：上限を費用と時間のどちらで揃えるか。
- **Claude をあまり使わない選択肢（前回の提示。ユーザーの選択は未回答）：**
  1. B-1 の操作の列（Build、Cook、検証の command）を新しい SDK で再生し、道具の待ち時間の減りを LLM なしで測る。B-1 の command の抽出は `plans/engine-release-verify-speed-stage1/evidence/transcript-commands.json` に一部ある。
  2. B-1 の最初の 1 時間の Build の失敗 7 回を記録から読み、直し方を返す診断を足す（Codex）。
  3. 実装を Codex で進める。Claude は短い指示書を書き、最後の報告だけを読む。
  4. 絵の判定は、ユーザー本人か Codex が行う。
  5. 比較を Codex で作り直す（Claude は消費しないが、前回とは比べられない）。
  6. 費用の上限を付けた短い Opus の試行（1 回 3〜5 ドル）。
  7. Opus より軽いモデルで試行する。
  8. 長い会話を避ける。

  推奨は 1 と 3 を先に進め、6 は 1 の結果で必要なときだけ行うこと。

## 残っている差（効きそうな順）

1. **既定の template に Reload がない：** B もこのため毎回作り直していた。ロジックの変更は 34 秒かかる（Three.js は保存して約 1 秒）。
2. **60 FPS が既定でない：** GPU2 の入力の遅れを解決して既定にする。GPU の時間（B で 12〜18 ms）も削る。
3. **見た目の標準部品：**
   - 足りない部品：TAA、動く太陽の影、自動露出、波と泡の部品の公開、コースティクス（弱い）。
   - 何もしなくても見栄えのする既定。
4. **LLM が API を知らない：**
   - そのまま写せる作例を増やす。
   - 診断の索引の未登録の候補を登録していく（約 5,000 件。内部用を含む）。
   - コンパイルの間違いに、直し方を返す。
5. **標準の配布前の検証がない：** LLM が重い監査を自作する。
6. **自作の Cook で cache の上限超過に気づけない：** 診断の案は R4 の報告にある。所有する host が 1 回だけ、ファイル名・必要な byte 数・既定の上限・明示予算の経路を出す。未実装。

### その他の Backlog

- 実 device の喪失と、present-wait に対応しない device
- B の Reload の接続と、一般の C# Shader の Reload
- WebGPU の沿岸作例
- tidal-cove の黒化：泡の入力の丸めが原因という仮説（未確認）
- burden の比較の契約を「消えた API は拒否、足した API は別に報告」にする案
- NativeAOT の製品が同じ source から作っても 11 byte 違う（検証結果を再利用できない）

## 作業のやり方（このセッションで守ってきたこと）

- **Codex の使い方：**
  - 実装は Codex（`gpt-6.1-terra`、`model_reasoning_effort="xhigh"`）。
  - Claude が `plans/*-workorder.md` に指示を書き、`artifacts/codex-*.ps1` の launcher を作る。
  - 起動は `codex exec resume <session> ... -o artifacts/<name>-last-message-<stage>.md "<ASCII の prompt>"`。terminal tab から起動する。
  - 完了は、`-o` の file ができるのを background の待機で検出する。
  - Codex の session：統合・文書用 `01a1c578-8216-7331-817c-87b4f6a747ad`、ビルド・最終検証用 `01a1c578-88ee-7f03-b5c9-0907417c3b0b`、見た目用 `01a1c578-8f2c-7ed3-b123-21da50d850cf`。
  - 並行して動かすのは 2 系統まで。
- **engine の規則（CLAUDE.md）：**
  - `engine` から短命の branch を作り、`--no-ff` で戻して push する（push するのは `engine` だけ）。
  - 隔離した detached worktree から `eng/publish-engine-sdk.ps1` で公開する。
  - ゲームは `current.json` の SDK で、浅いパスに作る。
- **GPU：** GPU を開く処理（Cook と SDK の export を含む）は、すべて `artifacts/breaker-swash-r4/gpu.lock` を持つ。他の lock があれば 30 秒ごとに待ち、消さない。
- **書き込まない場所：**
  - `codex/tidal-foam-texture` は push しない。
  - 共有の `artifacts/worktrees/engine`、MLRagdollTest、`games/cmp-A-1`・`cmp-B-1`・`sdk-cmp`・`sdk-cmp-2`（読むのは可）。
- **git：** `-c safe.directory=*` を付ける。commit の題は日本語で、末尾に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。
- **dotnet：** すべての process に `DOTNET_NOLOGO=1`、`DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`、`DOTNET_GENERATE_ASPNET_CERTIFICATE=false`。新しい dotnet home には `DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=0`。
- **変えないもの：** test、baseline、予算は緩めない。Windows、証明書、電源の設定は変えない。
- **残さないもの：** GIF、連番画像、ndjson は commit しない。
- **承認が要るもの：** branch の削除と、永久の削除は、ユーザーの承認が要る。
- **報告：** 日本語で書き、人は they/them で指す。ユーザーは Remote Control で見ていることがあるので、最後のメッセージは単独で読めるように書く。
