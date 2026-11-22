# GLSL の RGBA16F と mip（A3）

Windows Vulkan の `GlslTarget` と `DataTexture` に RGBA16F と mip を追加した。既定は RGBA32F／mip なし。CPU の初期値と差し替えでは位置付き診断で半精度の範囲を検査する。GPU ターゲットは producer が実行されたフレームで下位段を更新し、前フレームの履歴は同形式のレベル 0 を保存する。

材質の vertex／fragment、`CompilePass`、`CompilePost` は明示 LOD を使える。材質フラグメントの `texture()`／`texture2D()` は数値 mip でのみ画面微分を使う。WebGPU には診断を追加した。RGBA8 への暗黙 LOD と GLSL の微分関数は次の判断・工程に残す。

[仕様](../spec/shader-glsl-subset-v1.md)／[ゲーム側 C# の作例](../eng/binary-sdk/examples/glsl-numeric-textures/README.md)。確認、B-9 の撮影、統合と SDK の公開記録は共通 root の `artifacts/glsl-half-mip/report.md`。
