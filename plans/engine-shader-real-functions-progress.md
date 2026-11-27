# GLSL 関数化と骨組みのシェーダー設定 S2・S3

2026-11-28。C3 の `eb07dbf7` を基点に、GLSL の読み取り専用の数値 uniform を関数の明示引数として渡す経路を追加した。呼出先は既存の型付き graph 関数として保存し、Slang が通常のインライン化を判断する。sampler、書き戻し、集合型と実行時ループ内での初回捕捉は従来の展開を使う。

SDK の `templates/game-skeleton/AuthorShaders` に、DeviceBudget と FinalOutput を使う材質と post のコピー用雛形を置いた。途中の NaN を調べる PerNode の指定を雛形、説明、診断から確認できる。

計測、互換性、残り、統合・公開は[専用報告](../artifacts/shader-budget/s2/report.md)を参照。
