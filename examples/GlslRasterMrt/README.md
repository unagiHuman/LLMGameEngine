# GLSL raster MRT の輪郭

Windows Vulkan の HDR Forward で、球と箱の材質が色とワールド法線を一度の描画で出力する。床は標準材質で、追加ターゲットのクリア値を保つ。post は法線と有効マスクの差から輪郭を描く。

対応 SDK の `new-game.ps1` で `game-skeleton` を作成し、`GameRules.cs` と `AuthorShaders/` をコピーする。通常の骨組みと同様に `dev-game.ps1 start` で開き、`update -Capture <path>` で撮影し、`stop` で終了する。

- `CompileLitMaterial` の location 0 は基本色と opacity を指定し、実際の主色には標準の照明が入る。`CompileMaterial` と `GlslOutputs.Material` では location 0 が発光色になる。
- `ConfigureTargets` の `RasterOutput` の宣言順と名前を、GLSL の location 1〜3 に合わせる。形式は `Rgba8Unorm`、`Rgba16Float`、`Rgba32Float`。大きさは主ビューに連動する。
- `GlslInputs.Post` のコンパイラに `BindRasterOutput("inkNormal")` を呼び、`uniform sampler2D inkNormal` を通常の `texture` で読む。
- 追加ビュー、cube capture、半透明、Deferred、WebGPU、MSAA を使う場面では RasterOutput の宣言を外す。
