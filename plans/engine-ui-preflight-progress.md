# UI 容量と製品通常起動の事前検査（2026-11-17）

固定 UI 容量の拒否に候補数・上限・予算指定と文字 texture の再利用を表示し、`UiCanvas.ValidateCapacity` と残容量を公開した。テキスト canvas の寸法拒否にも対処を追加した。既存の 512 quad／32 texture／1024 pixel は変更していない。

`run-game.ps1`／`check-game.ps1` の `-AsLaunched` は smoke に製品固有引数を渡し、固定 template 引数を付けない。`.exe`／`.cmd` launcher を製品内に限定し、`.cmd` に安全に渡せない特殊文字は `GAME_RUN_LAUNCHER_ARGUMENT` で拒否する。子 process の失敗には最初の例外行を付け、既存ログと receipt を保持する。詳細と検索入口は SDK 文書に記録した。

候補 SDK は全量検査を通過。SpriteScene 70、TextAssets 53、skeleton 標準・物理、従来の check-game、receipt 7 経路を確認した。実 GPU で独自 parser／40 texture の容量拒否と予算付き 120 frame を exe・cmd・既定起動で確認し、cmd の特殊文字 10 種、空白、外部・不存在・拡張子・junction の拒否と check-game を検証した。B-4 は旧製品 binding の拒否を保持したうえでコピーの source を候補 SDK で Build し直し、設定選択を含む cmd 300 frame が成功した。Rendering authoring は CoreCLR／NativeAOT 各186条件、GPU と資源回収が成功。catalog は 32,725 byte。

追加確認で、`check-game` が Run の失敗時に全量検査の成功通知を先に診断として選ぶ問題を修正した。候補 SDK 3 の全量検査後、容量失敗の例外と `textures=33 maximum=32` の表示、予算付き成功、従来 check、cmd と空白入り複数引数の転送を確認した。失敗原本も共通 root の報告に保持する。

途中の失敗と再実行、コピーした B-4 の receipt 対応、統合・公開・公開 SDK のゲーム確認の状態は共通 root の `artifacts/engine-ui-preflight/report.md` を参照する。公開用 detached worktree の既存追跡 GIF 2 件は削除状態であり、公開 script の clean 検査に影響するため維持している。LLM 試行、全 Target・性能認証は実施していない。
