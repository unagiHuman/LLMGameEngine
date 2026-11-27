# 骨組みの場面保持 W2

標準の `GameShell` の `Describe` と `Declare` を通して、静的メッシュを `RetainedForwardMesh` として再宣言できる。スナップショットは頂点と添字を所有する。登録と置換には対象 builder の既存の検査・予算を適用する。毎フレーム同じ私有データを宣言したときは byte 比較を省く。呼び出し側が編集できる `ForwardMesh` は従来どおり byte 比較する。

宣言で同じ要素を再登録する場合の作業領域と、インスタンス診断・ID 生成の一時割り当ても削減する。候補の重複、変換、参照、上限、予算の検査を維持する。

渓流の写しの内訳、既存の画像と保存物の比較、開発 session の証拠、積み残し、統合と公開の結果は、共通 root の `artifacts/skeleton-scene-loop/w2/report.md` に記録する。
