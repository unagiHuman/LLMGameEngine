# インスタンスを描く GPU 費用 G1

基点は `origin/engine` の `9e365c08`。渓流 A の WebGL 実行と B の Windows Vulkan Forward 実行を、ビューごとに提出した draw、instance、三角形、GPU 時間で比較する。別の試験台では同じ四角形を 64 または 600 三角形に分け、投影面積を固定して頂点仕事量を変える。

主カメラの `RenderViews.WithMainLayers` と `RenderViews.ForMainLayers` を追加。未指定時は従来どおり全 instance を主に渡す。追加ビューはそれぞれ既存の `Layers` を使い、カスケード影は色用マスクと独立した caster とマスクを使う。主マスクがある保存 scene だけ schema 21 を使用する。 [代理メッシュ作例](../eng/binary-sdk/examples/shadow-proxy-lod/README.md)

通常は従来のインスタンスバッファ配置を使う。比較試験で一貫した短縮を確認できなかったデバイスローカル配置は、`ENGINE_GPU_PROFILE_DIRECTORY` と `ENGINE_GPU_PROFILE_LOCAL_INSTANCE_ROWS=1` を指定した GPU1 Forward の計測に限る。明示予算で 4,096 行を超えてバッファを増やす場合に、CPU から書き込めるデバイスローカルメモリを優先する。対応型が無い場合、対応 heap の予算不足、またはデバイスメモリ不足の場合は通常の配置を使う。

GPU1 の profile には `ENGINE_GPU_PROFILE_WORK=1` の指定時に、インデックス付き三角形の提出数と、影で切り抜きフラグメントを使った draw 数を出す。主・反射・透過・影の比較条件と検証結果は共通 root の `artifacts/gpu-instance-cost/g1/report.md` に記録する。 [GPU profile 仕様](../spec/gpu-profile-output-v2.md)
