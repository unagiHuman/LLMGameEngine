# 作業指示：自作 Cook の cache 上限超過の案内と、release-game の .NET 指定の伝播

作成：2026-11-13（Claude）。実行：Codex（系統 B）。区切り 1 だけを行い、止まる。

## 背景

- Three.js との差の 6 番目：B のような自作 host の Shader Cook では、cache への書込みが file の上限（既定 1 MiB）を超えても何も表示されない。B では 1,177,884 byte の `post.comp.spv` が毎回 cache に入らず、Cook が毎回 30 秒かかった。調査と案は `artifacts/engine-round2-integration/R4/report.md` の「cache 超過の案内調査」。
  - B の build log は `cooked: 1 products, 0 cache hits, 30714 ms` とだけ出す。`result.CacheHits` は in-process memory の hit で、disk の hit ではない。
  - SDK の browser-surface の `SurfaceGameCook` は、超過と必要な byte 数と `cook-game.ps1 -ShaderCacheFileBytes` を案内する。しかし自作 host には届かない。
- S5 で見つかった不具合：`release-game.ps1 -Dotnet <path>` の指定は Build には使われるが、後の full verification が .NET host を別に探す。そのため、PATH などに固定版がない環境では `No .NET SDK 10.0.401 host found`、`DISTRIBUTION_FULL_CHECK_FAILED` になる（`artifacts/engine-round3-integration/S5/report.md` の「公開と公開後の確認」）。`DOTNET_ROOT` を設定すれば通る。

## 基点と場所

- `origin/engine` の `bde5913696c0b077eb45bb581e615063d683eeb5` から、短い branch `codex/cache-oversize-diagnostic` を作る。
- worktree は `artifacts/worktrees/engine-iteration` を使う。clean で未使用の場合に限る。そうでなければ新しい隔離 worktree を作る。
- engine への merge、push、SDK の公開はしない（統合は別の区切りで行う）。

## 区切り 1

1. **cache の超過を、所有する host に 1 回だけ知らせる。**
   - 成功した Cook の persistent cache への書込みが file の上限を超えて書けなかったとき、その Cook を持つ host（公開 C# API の `ShaderBuildResult` など、自作 host が普通に受け取る結果）で次の 4 つを読めるようにする：file 名（または product の識別）、必要な byte 数、有効だった上限、明示の予算を渡す経路。経路は C# の constructor の予算、`invoke-verified-sdk.ps1 -ShaderCacheFileBytes`、`cook-game.ps1 -ShaderCacheFileBytes` のうち、その host に当てはまるもの。
   - 診断コードを 1 つ決め、診断の索引（docs と登録の検査）へ登録する。
   - 同じ product・同じ上限なら、process の中では 1 回だけ出す（毎 frame・毎 Cook で繰り返さない）。
   - SDK の wrapper（`build-game.ps1` など）が自作 host の Cook の出力を表示する経路があれば、そこでも 1 行で見えるようにする。無い場合は、自作 host の作例と docs で受け取り方を示す。
   - 既定の上限（1,048,576 byte）、opt-in の 2,097,152 byte、総量の枠、明示の C# 予算が優先する順は**変えない**。上限を上げて解決しない。超過は失敗にしない（今と同じく Cook は成功し、cache に入らないだけ）。ただし黙らない。
   - `result.CacheHits` が memory の hit だけを数えることを docs に明記する。disk の hit の数を公開結果で読めるなら、それも示す（新しい集計を作る場合は小さく）。
2. **`release-game.ps1 -Dotnet` の指定を、子の検証すべてへ伝える。**
   - Build、標準検証、full verification、package、ZIP 展開後の再撮影のすべてで、同じ .NET host を使う。`DOTNET_ROOT` を外から設定しなくても通るようにする。
   - 指定した path に指定版の host が無いときは、最初に具体的な診断で止める（後の段で分かりにくく失敗しない）。
   - `-Dotnet` を省略したときの今の探索の順は変えない。
3. **確認（主要な経路に絞る）。**
   - 隔離した SDK を export する（`gpu.lock` を取る）。inventory の新しい未登録 0、SDK 入口の診断コードの検査、QUICKSTART・getting-started の byte 上限内。
   - 1,177,884 byte 程度の合成 compute Shader（R4 の `cache-oversize.json` の fixture を流用してよい）を、自作 host の形で Cook する。超過の診断が 1 回だけ出て、4 つの項目が正しいこと。明示の予算 2,097,152 byte を渡すと、2 回目の Cook で disk の hit になること（時間も記録）。
   - B-1 の写し（`C:/Users/tiger/UnityProj/games/release-b1-standard` は前の区切りで作った写し。書き込んでよい。B-1 の原本と `cmp-B-1` には書かない）を隔離 SDK に付け替えて Build し、超過の案内が build の出力から見えるか。見えないなら、何を足せば見えるかを報告する（B の C# は変えない）。
   - `release-game.ps1 -Dotnet` を、PATH と `DOTNET_ROOT` に固定版が無い process 環境で、新しい skeleton に対して 1 回実行して成功。誤った path を渡した負例で、最初に具体的な診断で止まること。
   - skeleton の既定画像 `0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a` と tidal-cove の `d66bb2fad2d688008248d3f673b8d79d7db9184abb561bd257377b4a26dec053` が変わらないこと。
4. **報告。** `artifacts/engine-cache-oversize-diagnostic/stage1/report.md`（日本語）。実装、確認の結果と時間、CPU 負荷と lock の状態、未確認のもの、統合で確かめること。最後の message は `artifacts/engine-cache-oversize-diagnostic-last-message-1.md`。

## 守ること

- 検査、baseline、上限、予算を緩めない。画像の基準を変えない。
- 別の系統が `artifacts/worktrees/engine-frame-overlap` で frame の時間を測っている。GPU の process、Shader Cook、SDK の export、重い Build、一括の検査はすべて `artifacts/breaker-swash-r4/gpu.lock` を取ってから行う。他の lock があれば 30 秒ごとに待つ。消さない。
- 書き込まない場所：`games/cmp-A-1`、`cmp-B-1`、`sdk-cmp`、`sdk-cmp-2`、`rp-b1-*`、`artifacts/worktrees/engine`、`engine-frame-overlap`、`engine-integration`、`engine-round4*`。
- branch を消さない。push しない。Windows・証明書・電源の設定を変えない。

## 追記（13:13、Claude）：既にあるものとの重複を避ける

- 超過を owner が process ごとに 1 回知らせる仕組み（ファイル名、必要 byte、選択値、既定 1,048,576 byte、明示予算の候補）は、`artifacts/engine-build-failure-hints/stage1/report.md` の区切りで実装・統合済み。作り直さない。
- この区切りで足すのは、その通知が自作 host の普通の結果（例：`RenderAuthoringBuildResult.Diagnostics`）と build の出力から見えるようにすること、`CacheHits` が memory の hit だけを数えることの docs、`-Dotnet` の伝播（手順 2）。
- 中断前の未 commit の変更は捨てずに続ける。
