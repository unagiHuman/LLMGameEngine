# Vulkan の pipeline 実行形式の統計

Windows Vulkan の ForwardRenderer で、`ENGINE_GPU_PIPELINE_STATS=1` と `ENGINE_GPU_PROFILE_DIRECTORY=<出力先>` を明示すると、device が `VK_KHR_pipeline_executable_properties` と `pipelineExecutableInfo` feature に対応する場合に限って拡張を有効にし、Compute pipeline を `CAPTURE_STATISTICS` 付きで作る。出力先は必須。指定なしの device・pipeline の作成条件と profile 出力は従来どおり。

構築した作者 Compute／Color、共有 effect、GBuffer raster／lighting と base Forward について、`pipeline-statistics-{pid}-{id}.json` に pass id、material program、共有 pipeline か、各 executable の名前・説明・stage・subgroup size、driver が返す統計の名前・説明・型・値を出す。統計の有無や意味は driver に依存する。Vulkan の statistic 構造体に単位欄はないため `unit` は null とし、名前や説明から推測して補わない。occupancy、実行時間、register の利用が常に返るとは限らない。拡張、feature、function または個別 query が使えない場合は理由を記録する。GPU timestamp の代替ではない。

この入口は現在、ForwardRenderer の初期構築時点の上記 pass を対象とする。後から追加・置換した pipeline と、個別の一部補助 pass は出力しない。取得のための pipeline 再作成は行わない。Capture 指定はコンパイル時間や cache の挙動に影響することがあるため、速度比較では指定なしと区別する。[Vulkan の仕様](https://docs.vulkan.org/refpages/latest/refpages/source/VK_KHR_pipeline_executable_properties.html)。
