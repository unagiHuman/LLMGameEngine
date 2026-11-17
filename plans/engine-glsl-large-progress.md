# 大きな GLSL shader の診断と作例

2026-11-17。大きな post GLSL に対して、Standard の node 上限と DeviceBudget の入力 byte を診断し、`ShaderGlslCompiler.LastCost` と `SHADER_GLSL_COST` で関数・ループの lowering コストを確認できるようにした。関数の数値は呼び先を含む。失敗した candidate は破棄する。検索語と DeviceBudget を使う 96 回 raymarch 作例を追加した。

単一 accumulator の既存 FoldRange を保持し、複数 accumulator と GLSL 実関数化は今回実装しない。入力予算・node 上限・保存形式は変更していない。Fold の CPU evaluator は公開動作を従来の拒否に保ち、比較用の内部入口に分けた。

Standard／DeviceBudget の B-2 コピーの計測、既存 shader の IR 比較、CPU／GPU の Fold と強制展開の比較、CoreCLR／NativeAOT の描画 authoring 検査と SDK 作例を実行した。詳細、失敗原本、未確認、統合・公開の結果は共通 root の `artifacts/engine-glsl-large/report.md` を参照する。画質・全 Target・長時間安定性は受理していない。

B-2 の実体コピーは DeviceBudget で GLSL compile まで成功するが、標準 Cook では固定 Slang compiler が `0xC00000FD` で停止した。C# に固定カメラ・uniform 値を与えた撮影版も同じ失敗で、B-2 の GPU 実行・性能は未確認。原因の切り分けと標準 Cook 対応は残る。

Backlog: 4 float を超える持ち回りや入れ子 loop を扱う一般化、GLSL 関数の実関数化は別途設計と互換性評価が必要。既存上限を上げる代替としない。

## 第3回：標準 Cook と大きな生成関数

固定 Slang の単独比較で、B-2 は O2 の `0xC00000FD` を再現。有限値検査のインラインを抑制し、4,096 node を超える program の連続した式を bounded な関数に分割した。既に Compute の検査を関数化済みで制御フローを持たない program は従来 source を維持する。小さい program の生成経路、IR・保存形式・上限・通常 O2 と有限性検査を保持する。stack overflow の診断と空の展開 loop 表示も修正した。

B-2 の実体コピーは DeviceBudget で通常 Cook 成功。固定 uniform の初回値では非有限値で描画拒否されたため、別コピーで `uSim.y=0.7`、`uWave.y=0` とし、GLSL を変えず 1920×1080 の描画と30秒計測を実行。GPU user-post は7 frame 平均 4,798.598 ms、p95 4,847.164 msで、実用速度は未達。CoreCLR／NativeAOT の合成 GLSL 分割前後と Fold／強制展開は実 GPU で完全一致した。詳細、失敗原本、残る検証・統合・公開は共通 root の `artifacts/engine-glsl-large/report.md` を参照。画質・長期速度は受理していない。
