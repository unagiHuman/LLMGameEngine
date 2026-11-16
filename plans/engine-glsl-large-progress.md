# 大きな GLSL shader の診断と作例

2026-11-17。大きな post GLSL に対して、Standard の node 上限と DeviceBudget の入力 byte を診断し、`ShaderGlslCompiler.LastCost` と `SHADER_GLSL_COST` で関数・ループの lowering コストを確認できるようにした。関数の数値は呼び先を含む。失敗した candidate は破棄する。検索語と DeviceBudget を使う 96 回 raymarch 作例を追加した。

単一 accumulator の既存 FoldRange を保持し、複数 accumulator と GLSL 実関数化は今回実装しない。入力予算・node 上限・保存形式は変更していない。Fold の CPU evaluator は公開動作を従来の拒否に保ち、比較用の内部入口に分けた。

Standard／DeviceBudget の B-2 コピーの計測、既存 shader の IR 比較、CPU／GPU の Fold と強制展開の比較、CoreCLR／NativeAOT の描画 authoring 検査と SDK 作例を実行した。詳細、失敗原本、未確認、統合・公開の結果は共通 root の `artifacts/engine-glsl-large/report.md` を参照する。画質・全 Target・長時間安定性は受理していない。

B-2 の実体コピーは DeviceBudget で GLSL compile まで成功するが、標準 Cook では固定 Slang compiler が `0xC00000FD` で停止した。C# に固定カメラ・uniform 値を与えた撮影版も同じ失敗で、B-2 の GPU 実行・性能は未確認。原因の切り分けと標準 Cook 対応は残る。

Backlog: 4 float を超える持ち回りや入れ子 loop を扱う一般化、GLSL 関数の実関数化は別途設計と互換性評価が必要。既存上限を上げる代替としない。
