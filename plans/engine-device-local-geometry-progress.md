# 静的メッシュのデバイスローカル配置

2026-12-02。基点は `e5577c057be2308da8efab6815e82ec5c14cf4ff`。Windows Vulkan の静的な頂点・index・接線をデバイスローカルに置く。CPU から書ける型を最初に使い、型や予算の都合で使えない場合は staging 転送を試みる。両方が使えない場合は既存のホスト側確保へ戻る。主・追加ビュー・深度・影は同じ静的バッファを読む。

CPU や GPU が更新するメッシュは従来の経路を使う。通常のフレームで同じ ID の頂点・index・接線が変更された場合も、以降はホスト側の更新経路を使う。ハッシュ、バイト比較、境界は CPU データから計算する。FMV1 reload は候補を完成させてから交換し、旧バッファをフェンスに従って退役させる。

`ForwardRenderer.PipelineMemoryObservation()` の `mesh/<id>/` を調べると、メモリ型・heap・確保バイトが分かる。`WithDeviceLocalShadowGeometry()` は主メッシュがホスト側に残った場合の互換オプション。検証用の `ENGINE_TEST_FORWARD_MESH_MEMORY` は `host` または `staging` で選択を切り替える。`ENGINE_TEST_FORWARD_MESH_RELOAD_ALLOCATION_FAILURE=1` は FMV1 候補の index 確保直前で拒否を起こす。

計測・互換性・ローカル候補 SDK の記録は `artifacts/device-local-geometry/v1/report.md`（共通ルート）を参照。
