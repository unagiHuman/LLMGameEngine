# 第3回統合：区切り S1

2026-11-12。`codex/skeleton-reload` の `83c92ec` と `codex/build-failure-hints` の `2e8356f` を `origin/engine` から隔離統合。競合した Build 入口は skeleton session の検査と診断を両立した。診断のための二重 Build は廃止し、一回目の標準出力の CS1061／CS0117 行から SDK 索引を引く。stdout と stderr はそれぞれ従来の流れで渡す。標準エラーのみの独自 logger、言語や形式が解析対象外の診断は候補化しない。ErrorLog のグローバル指定は参照 project にも伝播するため採用しなかった。

対象の GPU1／CPU 確認、SDK と標準 game の主要経路、成功・失敗それぞれの単一 Compile と元の終了状態、SDK 文書の byte 制限・索引を確認。既知の burden v4 は旧 SDK との署名照合で統合前と同じ失敗。作成した SDK、結果・失敗原本、engine 統合と公開の証拠は共通 root の `artifacts/engine-round3-integration/S1/report.md` を参照。cache の既定 1,048,576 byte、検査・予算は変更していない。

skeleton 区切り 1b の実 GPU 20 回回収・画像一致と private SDK の C# 編集 11.699／11.959 秒は、[skeleton の進捗](engine-skeleton-reload-progress.md)を参照する。

## 区切り S2

`codex/cache-budget-default` の `4f89a9e` までを統合。旧形式の 1 MiB、明示 C#／flow 予算の優先、既存の entry／総量・件数と hash 照合を保ち、DeviceBudget の製品は製品予算に合わせる。S1 の単一 Build 診断と skeleton Reload も維持する。統合・確認・公開の結果と未確認は共通 root の `artifacts/engine-round3-integration/S2/report.md` を参照。

## 区切り S3

`codex/api-discovery` の `89fd6c3` までを隔離統合。完全な API 索引を残した分割検索、診断の棚卸し・案内、屋外と既存作例への入口が対象。統合・確認・公開の実行結果は共通 root の `artifacts/engine-round3-integration/S3/report.md` を参照する。

## 区切り S5

`codex/release-verify-standard` の `f7da8d5` までを隔離統合。宣言による標準検証、製品 hash を結び付けた receipt、ZIP の展開後照合と任意 hook を追加し、旧 adapter と Shader guard を維持する。統合・実行・公開の結果は共通 root の `artifacts/engine-round3-integration/S5/report.md` を参照。

## 区切り S6

Claudeの受理判断により `codex/frame-cost` の `37cebf3` までを隔離統合。私有入力の完全一致時だけの再利用と、回転・非一様scaleを含む保守的頂点境界の証明を維持し、証明できない場合は元の全頂点検査・診断へ戻す。`codex/60fps-default` と区切り5の計測専用presenterは含めず、GPU1／FIFO既定、128登録上限、画像基準と既存予算は維持する。

統合sourceの実GPU確認はmoving-camera 290、scene-frame 136、CPU/GPU 80条件成功、極値と無効入力の同じ診断・旧owner保持・資源回収を確認。隔離SDKの索引・入口診断・文書上限、既定／tidal／球100／Bの画像hash、dev-gameのC#交換、標準releaseとNativeAOT実行を確認した。最初のreleaseは既存 `vswhere.exe` が子processのPATHになく失敗し、原本を残して子processのPATHだけを補った新出力で成功。詳細と統合・公開結果は共通rootの `artifacts/engine-round3-integration/S6/report.md`。

参考の単回測定は動く共有400が平均16.69／p95 19.02 ms（直前CPU 25.87%）、動くBが31.87／38.76 ms（23.49%）。どちらもGPU lock保持で、測定時に自分のBuildを重ねていない。値は参考であり、基点との比較や性能判定には使わない。

## 区切り S7

`codex/cache-oversize-diagnostic` の `62c276b` までを S6 公開後の engine へ隔離統合。自作 Cook の既存 process 一回の cache 超過通知を authoring 結果でも受け取れるようにし、配布時の明示 `-Dotnet` を後続検証へ伝える。cache・Shader guard・receipt・文書容量の既存上限を維持する。統合・検証・公開の結果と残件は共通 root の `artifacts/engine-round3-integration/S7/report.md` を参照。

## 区切り S8

`codex/dev-shader-reload` の `771c2f3`、`codex/dev-hot-reload` の `2aefe627` を順に統合。Shader の pipeline 交換・退役と C# の段1〜3、pipeline cache の保存・再利用を保持し、実GPUの同時確認では cache 117,592 byte の保存・再読込と全回収を確認。既存GPU suite 119／46／88 条件、post・Material交換、3種の失敗時保持、既定／tidal画像、隔離SDKとNativeAOT製品を代表確認した。統合・公開結果と条件は共通 root の `artifacts/engine-round3-integration/S8/report.md` を参照。Shader の dev-game・skeleton・独自 host への接続と開発sessionの既定化は後続の別指示。正式受入・他Target・長期安定は未確認。

## Backlog

- skeleton のプロセス交換中に届く入力は失われる。
- skeleton の作者検出は保守的で、コメントでも拒否し得る。
- B 独自 host の Reload 接続と、既定 cache での B Cook 26.5 秒を扱う。
- DeviceBudget の製品は、明示 cache 予算がなければ製品の入力予算を既存 entry 上限と 32 MiB の範囲で使う。旧形式と明示予算の優先は維持する。
- 32 MiB を超える実製品の Cook は未確認。現行 API の製品入力予算は最大 2 MiB。
- 旧 SDK 比較の `UiCanvas` 署名差、formal 負例の既知失敗と、B 独自 host の実製品確認を別途扱う。
- 単一実行のコンパイラ候補は対象コード・標準出力の形式に限定。独自 logger／別 locale の対象範囲や、MSBuild に project 単位の構造化診断を安全に接続する方法は継続検討。

- named shadow の方向を光・影・依存値の一括候補として値更新する方式は未実装。
- 作者向け未登録の静的診断候補 5,264 件を継続。
- 屋外作例の画質は未受理。

- 標準の配布検証はゲームの遊びの正しさ、画質、長時間の 60 FPS を保証しない。
- 標準検証の資源証拠は起動した process の engine Forward renderer／presenter に限る。
- 静止共有400・静止回転400の表示時刻は欠測が多く、取りこぼしは未確認。静止共有400の基点1回は計測開始前に失敗した。
- copy fenceの長い待ちの原因は未確定。全frameの60 FPSと画質は未受理。
- cache 超過の通知は process で一度のため、最初の通知の後の別製品・別上限は通知されない。
- `VulkanRenderAuthoring.Compile` の超過を独立に起こす確認と、別 AssemblyLoadContext を跨ぐ確認は未実施。
