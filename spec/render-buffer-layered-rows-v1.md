# 数値Bufferの明示row atlas

2026-10-15。複数の同寸法数値場を一つのBuffer／History世代へまとめる公開C# API。用途を泡に限定せず、作者が各slotの意味・書込み・samplingを宣言する。

```csharp
var extent = RenderBufferExtent.LayeredRows(512, 256, 3);
var field = composer.Resources.StorageBuffer("state-atlas", extent);
var previous = composer.Resources.NumericHistory("state-atlas", extent, new(0, 0, 0, -1));
// Compute writes all three row slices; StoreHistory commits the completed atlas.
composer.Resources.StoreHistory(previous, field);
```

各sliceの幅・高さは1〜512、slice数は2〜4、合計高さは1024以下。`LayerRows` と `SliceHeight` を明示metadataとして保持する。通常の `new RenderBufferExtent(width,height)` は引き続き最大512×512で、render-relative extentとの混在を拒否する。byte予算、Backend資源数、Pass数、History数の上限は変更しない。

512×256×3の例ではrow 0〜255、256〜511、512〜767を使用する。UVは `(indexX+.5, indexY+.5+slot*256)/(512,768)`。各sliceのtexel centre内へclampし、隣のsliceとLinear補間しないことは作者の責務。非2冪の全高ではGPUのreciprocal乗算による丸めも見込み、沿岸泡の例ではlogicalYを `[.001,254.999]` へ僅かに内側へ制限してからslot offsetを加える。厳密な端texel centreだけへのclampは、隣slotの値の微小混入を防ぐ保証にならない。自動的なTexture Array、補間、同期、意味の変換は行わない。

Materialの同owner current-field bindingにも同じmetadataを渡す。保存・復元とowner照合でmetadataを落とさない。明示row atlasを含むPlanはJSON schema33、Material Libraryはschema6で保存する。従来の入力は従来schemaと既定byte出力を保持する。未知・不整合のmetadataを通常extentへ暗黙変換しない。

RGBA32Float 512×768は6MiB、同寸法のHistory double bufferは12MiB。これは論理payload18MiBであり、GPU全体のpeak確保量ではない。Capture容量上限や所有資源の回収契約も変えない。

今回の使用例は[沿岸泡](tidal-foam-temporal-quality-v1.md)。限定Rendering／Vulkan BuildとCPUの境界・JSON照合は[製品receipt](../artifacts/tidal-foam-porosity-20261015/build-layered-rows-v1/runtime-receipt.json)、実GPUの範囲と画質は[制作進捗](../plans/tidal-foam-porosity-progress.md)へ記録する。全Targetの実機認証を意味しない。
