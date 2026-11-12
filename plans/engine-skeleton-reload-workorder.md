# 作業指示書：既定の template（game-skeleton）で Reload を使えるようにし、ロジックの変更を短くする（2026-11-12）

ユーザーの選択「3 差 #1 を Codex で実装」（`plans/threejs-gap-handoff-2026-11-12.md` の「残っている差」1）。**Codex は区切り 1 を行い、報告を書いて止まる。** merge、push、公開はしない（Claude が報告を読んでから、統合の区切りを別に出す）。

## 背景

- `new-game.ps1` の既定は `game-skeleton`。常駐の `dev-game.ps1` とゲーム所有の Reload は、ビルド高速化の区切り 3 で `browser-surface` にだけ入れた（`artifacts/engine-build-speed/stage3/report.md`、`GAME_DEV_PROFILE`）。LLM はふつう既定の template から作るので、毎回作り直している。
- 区切り 3 の実測：Shader の変更 → 画面 11.85 秒、Material／Scene 6.6 秒、**ロジック（C#）の変更 34.06 秒**。内訳は SDK の全量検査 4.657、Cook の wrapper 8.570（receipt 照合 1.185、exporter Build 2.772、export 2.628、surface Cook 1.941）、restore 0.695、compile 10.789、残りは process の停止・起動・撮影。Three.js は保存して約 1 秒。
- 同時に別の Codex が `C:\Users\tiger\UnityProj\games\rp-b1-*` で B-1 の操作の再生（測るだけ）を行う。

## 守ること

- 検査を弱めない。省いてよいのは、同じ入力に同じ結果がすでに出ていることを内容の hash で確かめられる場合だけ。Release／NativeAOT／ZIP の入口、`GAME_RUN_PRODUCT_STALE`、`GAME_SHADER_ITERATION_NOT_RELEASABLE` の拒否は今のまま。
- 候補が失敗したら、受理済みの世代と状態を保つ。安全に分類できない変更は、今のとおり変更 file を示す `GAME_DEV_REBUILD_REQUIRED` で作り直しにする（黙って古いものを動かし続けない）。
- 権威ある Simulation の状態の扱いを明示する。ロジックを差し替える方式を採るなら、何を引き継ぎ何を捨てるかを公開の契約にし、引き継げない場合は具体的な診断で再起動にする。GPU の結果を Simulation へ戻さない。
- 既存の `browser-surface` の dev loop と、その測定結果を壊さない。test、baseline、予算は緩めない。
- 共有の `artifacts/worktrees/engine` と `artifacts/worktrees/engine-integration` には書かない。`games/cmp-A-1`、`cmp-B-1`、`sdk-cmp`、`sdk-cmp-2`、`rp-b1-*` には書かない。GPU を開く処理は `artifacts/breaker-swash-r4/gpu.lock` を持つ。他の lock があれば 30 秒ごとに待ち、消さない。
- dotnet の全 process に `DOTNET_NOLOGO=1`、`DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`、`DOTNET_GENERATE_ASPNET_CERTIFICATE=false`。Windows・証明書・電源の設定は変えない。commit の題は日本語、末尾に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。branch は消さない。
- 時間には CPU 負荷、GPU lock の状態、別の Build との重なりを書く。各値は単回なら単回と書く。

## 区切り 1

1. **作業場所：** `artifacts/worktrees/engine-iteration` で、`origin/engine`（`9cdd7c6`）から `codex/skeleton-reload` を作る（今の `codex/release-verify-speed` の未 commit の変更がないことを先に確かめる）。
2. **既定 template へ：** `game-skeleton` で作った新しいゲームで、`dev-game.ps1` の Shader／Material／Scene の Reload が `browser-surface` と同じように使えるようにする。`-Physics` 付きの場合も扱うか、扱えないなら具体的な診断を返す。template の README・AGENTS 系の入口文書と SDK の入口文書（目的別の入口）で、作り直しより先に `dev-game.ps1` を案内する。
3. **ロジックの変更を短く：** 目安は「ロジックの変更 → 画面」**15 秒以下**（理想は 10 秒）。候補（効く順に試し、採らなかった案と理由も書く）：
   - Shader の入力の hash が変わっていなければ、Cook の wrapper（exporter の Build・export・surface Cook）を丸ごと飛ばす。
   - SDK の全量検査を dev の常駐 session で 1 回にし、以後は receipt と hash の照合だけにする。
   - compile を速くする（常駐の compiler server、増分 Build、ゲームのロジックの assembly だけを Build する分割など）。
   - process を再起動せず、ゲームのロジックの assembly を差し替える（CoreCLR の開発時だけ。NativeAOT の製品には入れない）。採る場合は上の状態の契約が要る。
4. **確認（主要経路だけ）：**
   - `game-skeleton` の新しいゲームで、Shader、Material、Scene、C# ロジックの各変更 → 画面の時間（各 2 回）。
   - 壊れた候補（compile の失敗、無効な Material、壊れた Shader）で、旧世代が残り、次の正しい変更で復帰すること。
   - 20 回程度の連続 Reload で、renderer の live 資源と割当が一定で、旧世代が回収されること。
   - 同じ固定 tick の画像が、通常 Build の画像と一致すること（新しいゲームの既定の基準 `0f9dafa5…` を含む）。
   - `browser-surface` の既存の dev loop の主要な 1 経路が今までどおり動くこと。
   - 生成ゲームの CPU の test と、変更に関係する `eng/verify-*.ps1`。
5. **報告：** `artifacts/engine-skeleton-reload/stage1/report.md`（日本語、人は they/them）。最後のメッセージは `artifacts/engine-skeleton-reload-last-message-1.md` に、日本語で、最後にだけ書く。**ここで止まる。**

## 区切り 1b：設計を決めたので実装する（2026-11-12 追記）

区切り 1 の中間報告（`914566d`）で挙がった未解決の点は、次のように決める。同じ branch `codex/skeleton-reload` で続ける。

**方針：process を単位とする候補の交換（assembly の差し替えはしない）。** skeleton は `GameRules.Describe` が C# から Scene を作り、作者の Shader を持たない。よって skeleton の「変更」はすべて C# の変更として扱い、browser-surface の deferred host／候補は移さない。

1. **流れ：** `dev-game.ps1` が skeleton では次を行う。
   1. C# の変更を受けたら、dev 専用の設定で Build する（compiler server・増分 Build を dev に限って使う。製品・Release・NativeAOT の設定は変えない）。
   2. Build が失敗したら、旧 process をそのまま動かし続け、compile の診断を返す（旧世代の保持）。
   3. 成功したら、旧 process に `GameShell.Save` で状態を書かせ、新 process（候補）を起動して `GameShell.Load` で読ませる。Load は既存の候補検証を通す。
   4. 新 process が最初の Present に成功するまで、旧 process を止めない。成功したら旧 process を終了・回収する。新 process が起動・Load・描画のどれかで失敗したら、新 process を回収し、旧 process を残し、具体的な診断を返す。
2. **状態の契約（公開文書に書く）：** 引き継ぐのは `GameShell.Save` が含むもの（Tick、Rules.State、previous／pending Input、Physics）だけ。GPU History・temporal・Present の状態は捨てる。互換性は既存の Save の形式の検証に任せ、Load が拒否したら **黙って初期状態にしない**。`GAME_DEV_STATE_INCOMPATIBLE`（理由と、初期状態から始める明示の操作）を返し、旧 process を残す。意味の互換（同じ byte 列の意味が変わる場合）は保証しないと明記する。
3. **Cook の省略：** 作者の authoring 入力を持たない skeleton は、cooked package の入力が SDK の固定物だけで、SDK の receipt で内容を確かめられる。この場合だけ Cook を省く。ゲームが authoring の入力（Shader、Material の宣言、外部の plan／scene 等）を 1 つでも持つ場合は、今のとおり Cook する。時刻・size の receipt を内容の同一性の証拠にしない。
4. **SDK の全量検査：** dev の session の開始時に 1 回だけ全量検査し、session の間 SDK の read lock を持つ（既存の `invoke-verified-sdk.ps1` の read lock と nonce 付き receipt を使う）。lock が取れない・SDK の file が増減した等の場合は、その Build で全量検査に戻る。
5. **対象外（この区切りでは作らない）：** skeleton での Shader／Material の Reload（authoring が要るなら `browser-surface` を案内する診断）、assembly の hot swap、B 独自 host の接続。
6. **確認：** 区切り 1 の「確認」の項目のうち、skeleton に当てはまるもの。C# ロジックの変更 → 画面を 2 回（目安 15 秒以下、届かなければ内訳）、compile の失敗・Load の拒否・候補の描画失敗の各場合に旧 process が残り次の正しい変更で復帰すること、連続 20 回程度の交換で process・GPU 資源が回収されること、交換後の固定 tick の画像が通常 Build と一致すること（`0f9dafa5…`）、`-Physics` 版の 1 経路、browser-surface の既存の 1 経路。
7. **報告：** `artifacts/engine-skeleton-reload/stage1b/report.md`。最後のメッセージは `artifacts/engine-skeleton-reload-last-message-1b.md` に、最後にだけ書く。**ここで止まる。** merge、push、公開はしない。
