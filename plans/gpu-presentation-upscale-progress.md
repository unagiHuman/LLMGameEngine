# GPU presentation 空間拡大（2026-11-03）

`RenderPipelineShaderPaths.PresentationUpscale` の明示指定により、内部寸法を960×540〜1920×1080の16:9、出力を1920×1080とする GPU presentation を追加。指定なしは従来の fixed extent と診断を保持。texel中心の bilinear と、4近傍の輝度勾配を使う独自の edge-aware／弱い sharpen を選べる。UI は拡大後の出力解像度で合成。低解像度の拡大結果を finite output 検査に含め、旧 effects shader の黙った代替を hash で拒否する。Live は opt-in 環境変数を受け付ける。[仕様](../spec/gpu-presentation-spatial-upscale-v1.md)。

CoreCLR の専用 GPU fixture は既定1.0で旧 effects と新 effects が byte 一致し、低解像度の資源・補間・UI、0／極小／過大／縦横比／出力寸法／旧 shader の拒否と旧 owner 保持、両方式と資源回収の42条件を確認。幅が同じで高さのみ1画素異なる場合も、指定した拡大方式を使用する。render-thread CPU 検証と既知4件の同じ失敗も確認した。実海の低倍率・時間品質、統合予定製品の各 GPU 471 frame 一致、GPU2 の性能・SDK公開は別途確認し、完了と混同しない。
