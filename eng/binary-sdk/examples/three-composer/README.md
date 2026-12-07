# Bloom と画面の周辺減光

Windows の `game-three` に `AuthorShaders/ThreeScene.cs` をコピーします。`RenderPass` で場面を HDR に描き、`UnrealBloomPass` で発光球の周囲をにじませます。`ShaderPass` で周辺を暗くし、`OutputPass` で ACES Filmic と sRGB を適用します。

`Create()` で登録した Bloom は `bloom.enabled` で切り替えられます。`bloom.strength` や `vignette.uniforms["amount"].value` はアニメーション中にも更新できます。リサイズ時はホストの寸法を `composer.setSize` に渡します。
