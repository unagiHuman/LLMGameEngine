# シェーダーの非有限値を調べる S4c

基点は `0e6f4eba` と SDK `20261128-053047-0e6f4eb`。渓流の専用コピーを新規に作り、固定 tick 0 の同一セッションで候補を差し替える。 [作業指示](engine-shader-budget-workorder.md) [証拠](../artifacts/shader-budget/s4c/report.md)

## D1 の位置と確認ケース

- D1 は最終出力を検査する場合も水の `water.frag.glsl:190:20` を報告した。保存 IR ではフラグメント出力の起点にあたり、`pow` と除算で同じだった。 [基点ログ](../artifacts/shader-budget/s4c/baseline/mark-session.log) [IR の出所](../artifacts/shader-budget/s4c/baseline/d1-provenance.json)
- W2 の水を戻した版では非有限値が再現しなかった。負の底を使う水の式を小さな関数に置き、非整数の指数で再現する。ゼロ除算は同じ水の出力に足す。成功条件は各演算の位置、`pow` を含む関数だけの詳細検査、同じ tick と camera、同じ PID。
- 診断 Cook の出力先を塞ぐ負例では、直前と直後の受理画像の SHA256 と PID を比較する。厳格モードの拒否、不透明な地形材質の式の特定、CoreCLR と NativeAOT の製品の拒否も確認する。

再撮影の既存上限、関数の戻り値を受けた加算の報告、不透明材質の ObjectId 読み出しと共有フレームの確定順を途中の候補で確認した。修正後の結果と公開 SDK は専用報告に記録する。
