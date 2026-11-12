# 第3回統合：区切り S1

2026-11-12。`codex/skeleton-reload` の `83c92ec` と `codex/build-failure-hints` の `2e8356f` を `origin/engine` から隔離統合。競合した Build 入口は skeleton session の検査と診断を両立した。診断のための二重 Build は廃止し、一回目の標準出力の CS1061／CS0117 行から SDK 索引を引く。stdout と stderr はそれぞれ従来の流れで渡す。標準エラーのみの独自 logger、言語や形式が解析対象外の診断は候補化しない。ErrorLog のグローバル指定は参照 project にも伝播するため採用しなかった。

対象の GPU1／CPU 確認、SDK と標準 game の主要経路、成功・失敗それぞれの単一 Compile と元の終了状態、SDK 文書の byte 制限・索引を確認。既知の burden v4 は旧 SDK との署名照合で統合前と同じ失敗。作成した SDK、結果・失敗原本、engine 統合と公開の証拠は共通 root の `artifacts/engine-round3-integration/S1/report.md` を参照。cache の既定 1,048,576 byte、検査・予算は変更していない。

skeleton 区切り 1b の実 GPU 20 回回収・画像一致と private SDK の C# 編集 11.699／11.959 秒は、[skeleton の進捗](engine-skeleton-reload-progress.md)を参照する。

## Backlog

- skeleton のプロセス交換中に届く入力は失われる。
- skeleton の作者検出は保守的で、コメントでも拒否し得る。
- B 独自 host の Reload 接続と、既定 cache での B Cook 26.5 秒を扱う。
- Shader cache の既定ファイル上限を変えるかはユーザーの判断待ち。
- 旧 SDK 比較の `UiCanvas` 署名差、formal 負例の既知失敗と、B 独自 host の実製品確認を別途扱う。
- 単一実行のコンパイラ候補は対象コード・標準出力の形式に限定。独自 logger／別 locale の対象範囲や、MSBuild に project 単位の構造化診断を安全に接続する方法は継続検討。
