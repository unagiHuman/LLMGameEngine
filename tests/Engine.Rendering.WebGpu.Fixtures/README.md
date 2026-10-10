# WebGPU Shader検証の固定入力

`generated-bloom-compose.slang`は既存Line RendererのWindows実行でCookされたBloom ComposeのSourceを、変更せず検証fixtureへ保存したもの。

- 原本：`artifacts/line-renderer/video-v1/cook/cook-0011/post.slang`
- SHA-256：`1cf55805b8ca8f8f4778737ac97d457946d4b719feeed5489bbe193c0c3a6f35`
- 出所：[WebGPU調査receipt](../../artifacts/webgpu-feasibility-20261010/shader-probe/receipt.json)の`generated-bloom-compose`。既存の型付きC# IR schema 24、`authoredMain` Compute、8×8×1。
- 用途：Push ConstantのWeb用Uniformへの接続、5 StorageBuffer、数値検査helper、明示sampleと条件を含む実際の生成Sourceを再Cookする。

原本のCRLF・内容を保持する。WGSL出力・ABI検査、BrowserのWGSL validation、GPU実行はそれぞれ別の結果。現在の海／VFX全Shaderの対応を認証するfixtureではない。通常検証は`eng/verify-webgpu-shaders.ps1`から実行でき、元checkoutの未追跡Cook directoryを必要としない。
