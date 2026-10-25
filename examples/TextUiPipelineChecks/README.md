# UIの色処理とshared publicationのGPU検査

独立DLLの検証例。Forward／HDR tone・bloom後のlinear alpha、UI外pixelとworld Depth／ObjectId保持、明示RenderGraph、未設定shader拒否、shared Presentの通常転送0と資源回収を確認する。

Buildは`TextUiStarter`と同じ11 engine DLLを`EngineProductRoot`へ指定する。実行引数は`<base-shaders> <overlay-shaders> <effects.comp.spv> <new-output>`。effectsは`assets/shaders/pipeline/effects.slang`の`effectsMain`をSPIR-V1.3へcompileする。CoreCLRの最終26条件は`artifacts/instant-game-text-20261019/pipeline-coreclr-v2/gpu/result.txt`。詳細は[工程進捗](../../plans/instant-game-text-progress.md)。
