# 作業指示書：標準の配布前の検証（2026-11-13）

ユーザー指示「明日の16時リセットまでに、時間のかかる作業を選んで進めておいて」（`plans/threejs-gap-handoff-2026-11-12.md` の夜間の作業キュー系統 B、「残っている差」5）。**Codex は区切り 1 を行い、報告を書いて止まる。** merge、push、公開はしない（統合は別の区切りで出す）。

## 背景

- 今の SDK（`20261112-215510-1788f3f`）の `docs/distribution-checklist.md` では、配布前の検証の中身をゲームが全部用意する：
  - full validation の adapter（`verify-game.ps1 -FullValidationScript`）
  - `distribution-validation` の receipt の JSON
  - package の adapter（ZIP の作成・展開・展開後の検証）
- そのため B-1 は、自作の `scripts/verify.ps1`・`scripts/package-zip.ps1` と、20,886 frame の監査（約 570 秒）を書いた。最終検証の 1 回は約 1,000 秒かかった（`artifacts/engine-release-verify-speed/stage1/report.md`）。
- Three.js では、ここに当たる手間はほぼない（静的な file を置くだけ）。
- B の検証が見ていたもの（同じ報告の 80 行目付近）：
  - integrity 21 件
  - 10 視点の撮影と引数
  - ゲーム独自の監査
  - 30 秒の frame stats
  - UI 9/9
  - 予期しない fatal／Vulkan／device lost／Shader error が 0
  - ZIP の file の照合と、展開前後の 6 視点の比較

## 方針

SDK に**標準の検証**を足す。ゲームが adapter を書かなくても、宣言だけで配布前の検証が通るようにする。

- **宣言：** ゲームの project に置く小さな宣言の file。中身は視点の一覧（camera か、起動引数か）、stats の秒数、入力の script（任意）、許す警告。形式は既存の manifest／profile の流儀に合わせる。宣言がないときは template の既定で動く。
- **標準の full adapter：** 宣言を読んで次を行い、失敗を 0 以外の終了 code と結果 JSON の両方で返す。
  - 製品の file 一覧と hash
  - 視点ごとの撮影
  - 短い stats（平均・p95）
  - log の fatal・Vulkan・device lost・Shader error の検査
  - 資源回収
- **receipt：** 標準の adapter が成功したときに、既存の `distribution-validation` の receipt を作る。
  - 既存の契約は緩めない：`receiptKind`、`distributionValidated`、`status`、製品の絶対 path の一致。
  - 製品の hash も receipt に入れ、package の時に一致を確かめる。
- **標準の package adapter：**
  - ZIP を作り、読み戻し、新しい場所へ展開し、file の一覧と hash を照合する。
  - 展開した製品で、宣言の視点の一部（既定は代表 1〜2 視点）を撮り直し、展開前の画像と比べる。
- **ゲーム独自の検査：** 任意の hook として残す。標準の検査の後に呼び、その結果も receipt に入れる。既存の `-FullValidationScript`／`-PackageVerificationScript` の経路は変えずに残す（旧ゲームが壊れないこと）。
- **入口：** 1 つの command で「NativeAOT Build → 標準検証 → receipt → package」まで行えるようにする（例：`release-game.ps1`。名前は既存の命名に合わせて決めてよい）。途中で失敗したら、前に受け入れた製品と ZIP を残す。
- **文書：** `docs/distribution-checklist.md` を、標準の経路を先頭にして書き直す。独自 adapter の経路は「追加の検査が要るとき」として残す。新しい診断 code は作者向けの索引に登録する（未登録を拒否する検査を通す）。

## 守ること

- 既存の検査・receipt の契約・Shader の guard を緩めない。標準の検査が見ないもの（ゲームの遊びの正しさ、画質、長時間の 60 FPS）を、見たと書かない。receipt と文書にも、見た範囲を書く。
- 製品の hash が違えば、前の検証結果を再利用しない（NativeAOT の製品は同じ source でも 11 byte 違うことがある。同じ hash の時だけ再利用してよい）。
- 既存の画像を変えない：新しいゲームの既定 `0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a`、tidal-cove `d66bb2fad2d688008248d3f673b8d79d7db9184abb561bd257377b4a26dec053`。
- 作業場所は `artifacts/worktrees/engine-iteration`。今の branch に未 commit の変更がないことを先に確かめ、`origin/engine`（`1788f3f`）から `codex/release-verify-standard` を作る。
- 同時に別の Codex が `artifacts/worktrees/engine-frame-overlap` で frame の時間を**測定**している。GPU を開く処理、Shader の Cook、SDK の export、NativeAOT の Build、重い Build、テストの一括実行は `artifacts/breaker-swash-r4/gpu.lock` を取ってから行う。他の lock があれば 30 秒ごとに待ち、消さない。
- 共有の `artifacts/worktrees/engine`、`engine-frame-overlap`、`engine-integration`、`engine-round4*`、公開 SDK には書かない。`games/cmp-A-1`、`cmp-B-1`、`sdk-cmp`、`sdk-cmp-2`、`rp-b1-*` には書かない（B-1 の写しが要るなら、新しい浅い場所へ写す。読むのは可）。
- dotnet の全 process に `DOTNET_NOLOGO=1`、`DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`、`DOTNET_GENERATE_ASPNET_CERTIFICATE=false`、`DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=0`。Windows・証明書・電源の設定は変えない。commit の題は日本語、末尾に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。branch は消さない。

## 区切り 1

1. **調べる：** 今の `verify-game.ps1`・`package-game.ps1`・`game-product.ps1`・receipt の検査と、B-1 の `scripts/verify.ps1`・`scripts/package-zip.ps1`（`games/cmp-B-1` を読むだけ）を読む。B の検査のうち、どれが汎用で標準にできるか、どれがゲーム独自かを表にする。
2. **実装：** 上の方針の宣言・標準の full adapter・receipt・標準の package adapter・1 command の入口・文書。
3. **確認：**
   - 隔離した場所へ SDK を export する（公開しない）。その SDK から新しいゲームを浅い path に作る。adapter を 1 行も書かずに、1 command で NativeAOT の製品・receipt・ZIP までできること。所要時間と内訳。
   - 屋外の作例（`moving-outdoor-sun`）か tidal-cove の写しでも 1 回。視点を 3 つ以上宣言する。
   - B-1 の写し（新しい浅い場所、SDK 参照だけを変更）で、標準の検査と B 独自の検査の所要時間を比べる。B の監査を標準に置き換えることは主張しない（何を見なくなるかを書く）。
   - 負例：
     - 撮影の失敗、log の fatal、stats の失敗、製品の file の改変、receipt と製品の hash の不一致、ZIP の展開後の不一致で、それぞれ失敗すること。
     - 失敗のとき、前の製品と ZIP が残ること。
     - 宣言の形式の間違いが、具体的な診断になること。
   - 既存の独自 adapter の経路（`-FullValidationScript`／`-PackageVerificationScript`）が今と同じに動くこと。
   - 上の既存画像の hash。`node eng/api-discovery-inventory.cjs verify`、`eng/verify-sdk-entry-doc-codes.ps1`、文書の大きさの検査。
4. **報告：** `artifacts/engine-standard-release-verify/stage1/report.md`（日本語、人は they/them）。足した command・宣言の形式・標準が見るものと見ないもの・測定値。最後のメッセージは `artifacts/engine-standard-release-verify-last-message-1.md` に、日本語で、最後にだけ書く。**ここで止まる。**
