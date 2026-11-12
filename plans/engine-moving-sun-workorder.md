# 作業指示書：動く太陽の影を値の更新だけで（2026-11-13）

ユーザー指示「時間のかかる作業を選んで進めておいて」（`plans/threejs-gap-handoff-2026-11-12.md` の夜間の作業キュー系統 B、「残っている差」3 の「動く太陽の影」）。**Codex は区切り 1 を行い、報告を書いて止まる。** merge、push、公開はしない（統合は別の区切りで出す）。

## 背景

- B-1 は「光の向きが動く影」を自作した（`artifacts/threejs-comparison/report.md` の「手間」）。Three.js では light の向きを毎 frame 変えるだけで影が付いてくる。
- API の作業の区切り 2 の調査（`artifacts/engine-llm-api-discovery/stage2/shadow-investigation.md`）：
  - `RenderDirectionalShadow` の layout に方向が含まれる。
  - 既存の `SetDirectionalShadowValues` は影の値を変えるが、照明の `RenderLighting` の方向は同時に変えない。material・GBuffer lighting は光と影の方向一致を必須にする。
  - そのため光と影を別々に変えると、間の状態が整合性の検査で拒否される。雲の地面影は cloud medium の太陽の方向とも照合する。
  - map の数・寸法・filter を変えない方向の変更が、画像の再確保を必要とする証拠はない。
- 今の SDK（`20261112-173134-64918d2`）には direct Forward の動く影の作例（`examples/moving-forward-shadow`）があるが、named shadow を値だけで動かす作例はない。

## 方針

**明示の一括の値の候補**を足す。作者が「太陽の方向（と、それに伴う影の射影・cascade）」を 1 つの候補として渡すと、エンジンは次の順で処理する。

1. 影響する先の閉包を求める：対応する shadow、それを使う light binding（material・GBuffer lighting・color pass）、cloud medium の太陽の方向、作者が明示した依存の uniform。
2. 全部を先に検証する：所有者と資源の形が同じであること、全 cascade の新しい射影、方向の一致。
3. 旧 GPU byte を保持したまま、1 回の fence の後にまとめて適用する。
4. 失敗したら元に戻し、owner・revision・History を保つ。

閉包に入らない依存（作者が独自の graph に方向を写したもの）を黙って見逃さない。作者が明示しないなら、拒否するか、少なくとも診断で知らせる。

- layout が変わる変更（map の数・寸法・filter・cascade 数）は、今のとおり完全な候補を作り直す経路に回す。理由を診断で返す。
- 毎 frame 呼ぶことを前提に、warmup の後は 1 回の更新で GPU 資源の確保・Cook・Pipeline の作り直しが 0 であること。
- cascade の射影を camera と光の方向から求める補助（よく使う fit）が要るなら、最小の公開 API で足す。既存の `WithProjection`／`WithCascades` と同じ検査を通す。
- 公開 API は最小にし、一覧にする。新しい診断 code は作者向けの索引に登録する（区切り 1 で足した未登録 code を拒否する検査を通す）。

## 守ること

- 方向一致・所有権・寿命・候補失敗時の旧版保持・資源回収の検査を緩めない。既存の setter の方向一致の検査を外して実現しない。
- 既存の画像を変えない：新しいゲームの既定 `0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a`、tidal-cove `d66bb2fad2d688008248d3f673b8d79d7db9184abb561bd257377b4a26dec053`、既存の影の作例の before `bfc5eebe…`／after `b33def40…`。
- 作業場所は `artifacts/worktrees/engine-iteration`。今の `codex/api-discovery` に未 commit の変更がないことを先に確かめ、`origin/engine`（`64918d2`）から `codex/moving-sun` を作る。
- 同時に別の Codex が `artifacts/worktrees/engine-frame-overlap` で frame の時間を**測定**している。GPU を開く処理、Shader の Cook、SDK の export、重い Build、テストの一括実行は `artifacts/breaker-swash-r4/gpu.lock` を取ってから行う。他の lock があれば 30 秒ごとに待ち、消さない。
- 共有の `artifacts/worktrees/engine`、`engine-frame-overlap`、`engine-integration`、`engine-round4*`、公開 SDK には書かない。`games/cmp-A-1`、`cmp-B-1`、`sdk-cmp`、`sdk-cmp-2`、`rp-b1-*` には書かない。
- dotnet の全 process に `DOTNET_NOLOGO=1`、`DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`、`DOTNET_GENERATE_ASPNET_CERTIFICATE=false`。Windows・証明書・電源の設定は変えない。commit の題は日本語、末尾に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。branch は消さない。

## 区切り 1

1. **実装：** 上の方針の一括の値の候補と、必要なら cascade の fit の補助。shared／standalone owner、Forward と deferred（GBuffer lighting）、雲の地面影のある構成の対応を source で確かめ、対応しない構成は具体的な診断で拒否する（黙って代えない）。
2. **作例：** SDK から作ったゲームで、太陽が毎 frame 動き（時刻の変化）、named shadow と照明が一緒に動く例。`find-api.ps1` と `examples-by-purpose.md` から辿れること。既存の `moving-forward-shadow` の README から、どちらを使うかの案内を付ける。
3. **確認：**
   - 太陽の角度 3 つ（高い・中くらい・低い）で、近景（等倍）と全景の画像。影の向き・長さが太陽に合うことを目で確かめる。`spec/render-distance-quality-review-v1.md` に従い、短い camera 移動も 1 回。画質の受理は主張しない。
   - 連続 120 frame で太陽を動かし、warmup の後の 1 frame あたりの確保・Cook・Pipeline 作成が 0、更新の CPU 時間と GPU 時間。
   - 負例：光だけ・影だけの変更が今と同じ code で拒否されること。layout の変わる変更が作り直しの診断になること。候補の検証失敗と適用中の失敗で旧状態（画像・owner・revision・History）が残ること。依存の閉包に入らない複製の扱い。
   - 資源回収（live／allocation 0）、NativeAOT は新しい経路で 1 回。
   - 上の既存画像の hash。棚卸しの検査（`node eng/api-discovery-inventory.cjs verify`）、`eng/verify-sdk-entry-doc-codes.ps1`、文書の大きさの検査。隔離した場所への SDK の export（公開しない）と、その SDK から作ったゲームでの作例の Build と撮影。
4. **報告：** `artifacts/engine-moving-sun/stage1/report.md`（日本語、人は they/them）。足した公開 API の一覧、対応する構成と拒否する構成、測定値。最後のメッセージは `artifacts/engine-moving-sun-last-message-1.md` に、日本語で、最後にだけ書く。**ここで止まる。**

## 区切り 2（2026-11-13、区切り 1 の報告を受けて）

区切り 1 を受け入れる（`codex/moving-sun` の `d481018`／`35931af`）。

**区切り 1 で入ったもの**
- Forward の material が持つ named shadow と照明を、一括で更新できるようにした。
- 公開型：`RenderDirectionalSunValues`、`RenderDirectionalSunUpdateResult`。公開操作：`SetDirectionalSunValues` の 3 つ。
- 診断 code 12 件を足した。
- 作例 `moving-named-sun` を足した。
- warmup の後の 120 frame で、資源の作成と Cook はともに 0 だった。

**区切り 1 で残ったこと**
- Deferred／GBuffer、雲の地面影、独立 owner は拒否のまま。
- 複数 cascade の一括更新は、実 GPU で確かめていない。

屋外の Scene（雲・GBuffer・cascade）では、ここが要る。同じ branch で続ける。

1. **Deferred／GBuffer lighting：** `SetDeferredSceneLights`／`SetDeferredLightingBatch` の今の検査が、現行の shadow binding を前提にしているので、光と影を同時に変えられない。一括の候補を Deferred にも広げる。対象は、GBuffer lighting の光、named shadow、それを読む pass、明示の uniform。区切り 1 と同じ順序で行う：閉包を求める → 先に全部を検証する → 旧 byte を保持する → 1 回の fence の後に適用する → 失敗したら元に戻す。
2. **雲の地面影：** cloud medium の太陽の方向と幾何の影を、同じ候補に入れる（`CloudGroundShadowAuthoring.cs` の照合を満たすように）。雲の構成で実 GPU の試験を行う。
3. **複数 cascade：** cascade を使う shadow で、`RenderShadowCascadeFitting.Fit` で毎 frame fit し直して一括更新する経路を、実 GPU で確かめる。
4. **独立 owner：** source で確かめて、対応できるなら対応する。できなければ拒否の理由を報告に書く。
5. **作例：** 既存の `moving-named-sun` を広げるか、屋外の作例（区切り 2 の API 作業の `outdoor`）に動く太陽を足す。対象は、Deferred と cascade と雲（使えるもの）のある屋外の例。画質の受理は主張しない。
6. **確認：** 区切り 1 と同じ範囲に、次を加える。
   - Deferred・雲・cascade の負例と失敗注入
   - 太陽の 3 角度の近景・全景
   - 短い camera 移動
   - warmup 後の 120 frame で確保・Cook が 0
   - NativeAOT 1 回
   - 隔離した SDK からの作例
   - 既存の画像 hash（skeleton、tidal-cove、影の作例、区切り 1 の `moving-named-sun` の代表画像）
7. **報告：** `artifacts/engine-moving-sun/stage2/report.md`（日本語）。最後のメッセージは `artifacts/engine-moving-sun-last-message-2.md` に、日本語で、最後にだけ書く。**ここで止まる。**

守ることは区切り 1 と同じ。系統 A が `engine-frame-overlap` で測定しているので、GPU・重い Build・export は `gpu.lock` を取る。
