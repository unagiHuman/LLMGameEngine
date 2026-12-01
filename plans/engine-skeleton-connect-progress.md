# 骨組みの描画接続

`ISkeletonSceneComposition` は Windows 骨組みの Cook で公開コンポーザーを使う選択肢。既存の `ISkeletonPostProcessing` と `ConfigureTargets` には従来の Forward 経路を使う。

- GPU 草は `SceneDraw.GpuGrass` で `RenderGrassPopulation` を提出し、64 Hz の時計から色と影の風をそろえる。Deferred StandardHalf の主ビューと単一の方向光影を使用する。
- `SceneDraw.DiffuseProbe` は独立した直接光場面を初回 GPU フレームの前に bake し、名前付き材質へ局所 diffuse Cube を渡す。
- 空、大気遠近、雲は同じ HDR Forward の色と深度を使う。雲の地面影は Deferred で選んだ太陽の直接光を減衰する。
- 高さ場の同じ Data テクスチャを材質と `ConfigurePost` に結ぶ。GPU 粒子は既存 emitter の数値 History と生成頂点を使う。

コマンド結果、画像、未確認の条件は共通 root の `artifacts/skeleton-connect/c1/report.md` を参照。
