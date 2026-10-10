# 数値Shaderの明示Component選択 v1

2026-10-09。公開C#の`ShaderGraphBuilder.Components<T>`と`Component`から、数値Float4の成分を追加のNative関数なしで取り出す。複数の結果を`When`のFloat4へまとめて返し、その同じ結果を外側で再利用できる。型付き宣言・所有・保存・Capability・GPU実行への通常の接続を維持する。

```csharp
var g = new ShaderGraphBuilder();
var packed = g.Constant(new System.Numerics.Vector4(.2f, .3f, .4f, 1f));
var uv = g.Components<ShaderFloat2>(packed, 0, 1);
var depth = g.Component(packed, 2);
var reordered = g.Components<ShaderFloat4>(packed, 2, 0, 2, 3);
var program = g.Build("componentExample", reordered);
// CPU参照: (.4, .2, .4, 1)
// uv / depthも同じGraphに属し、同じFloat4の成分を参照する。
```

`Components<T>(ShaderExpr<ShaderFloat4> value, params int[] components)`の入力は同GraphのFloat4／Noneだけである。出力TはShaderFloat／Float2／Float3／Float4で、semanticはNoneになる。出力の幅と同じ個数の整数indexを渡し、各indexは0〜3。置換や繰り返しを許可する。`Component(value, index)`はFloat出力の便宜入口である。Bool出力、色空間やWorld座標意味を持つ入力、空・null・多すぎるindex、幅の不一致、範囲外indexを具体的な診断で拒否する。型や意味を暗黙に変換しない。

Compute専用とし、Fragment／Vertex／Surfaceへは`SHADER_COMPONENTS_STAGE`で拒否する。現行のColorと数値Computeの公開経路で同じ操作を使う。GPUの動的indexではなく、制作時に固定する成分選択であり、生成Shaderは`.x`／`.xy`／`.zxzw`等のswizzleになる。Pass、Resource、Binding、Uniform、Native関数、Historyを追加しない。

`When`の内部値をそのまま外から参照することはできない。同じ公開`When`でpacked Float4を返し、その返り値を`Components`へ接続する。所有・scopeの検査は他の型付き操作と同じである。数値Computeの既存有限検査、Whenのfallback／選択結果検査、候補失敗時の旧版保持を省略しない。

新操作を含むProgramだけIR27とし、`numeric-components-v1`をManifestへ宣言する。既定Targetは追加し、明示Target Profileに不足する場合は`SHADER_CAPABILITY_REQUIRED`となる。IR27はComponentsを必須とし、保存Nodeの引数数、入力／出力型、semantic、index数・範囲・整数値を再検査する。JSON indexは整数値として読み、float32丸めによって不正な小数indexを正規化しない。

IR27はWhen、finite literal proof、outlined Compute validation、ProjectWithDepth、ComputePair、HDR Cube、条件付きsampling等の既存Compute宣言と同居する。未使用なら旧IRとcanonical JSON／生成Sourceを維持する。既存Temporal SurfaceのIR26／Fragment契約は別のまま保持する。Inspectの`Components`操作・Valuesのindexと生成SourceMapから成分の出所を確認できる。

実Build、CPU／GPU照合、旧構成不変、代表Sceneの見た目・時間・回収は実測記録で判定する。この仕様だけで一般Target・SDK・NativeAOTや性能改善を認証しない。
