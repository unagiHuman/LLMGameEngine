# Computeの有限定数検査の再利用

公開C#の `ShaderGraphBuilder.ReuseComputeConstantProofs()` を明示したComputeだけ、変更できない有限float32定数へのGPU側の重複した `_engineComputeCheck` 呼出しを省く。ノードを削除したり、作者の式を置換したり、入力の検査を無効にするAPIではない。

```csharp
var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
shader.Graph.OutlineComputeValidation();
shader.Graph.ReuseComputeConstantProofs();
// 以下は通常の型付きC#宣言。Uniform、資源と演算の検査は維持する。
var gain = shader.Uniform("gain", 1f);
var output = shader.Graph.Constant(new Vector4(.25f, .5f, .75f, 1f));
var definition = shader.Build("finiteConstantExample", shader.Graph.Scale(output, gain.Expression));
```

## 証明と拒否

生成前に従来の完全な `ShaderValidation.Program` を行い、全ノードの順序、型、幅、意味、引数、有限値を検査する。省略の対象は、引数なし・名前なしで、宣言したFloat／Float2／Float3／Float4の幅と全要素が一致する有限Constantだけ。Bool定数はこの証明の対象ではない。

正負の最大有限float、subnormal、負の0を通常の定数として保持し、値の丸めや正の0への置換は行わない。ConstantのNaN／Infinity、JSONの不正な幅・後方参照・余分な引数は生成前に拒否する。`Input`、`Uniform`、資源読出し、Native、算術、Select、DivideなどのGPU検査は従来どおり残る。有限な入力同士の乗算でもoverflowは起こるため、定数を使う演算結果へこの証明を広げない。

各GPU invocationのinvalidフラグ、途中で発生した不正値の記録、候補失敗時の旧版保持、paired出力の一括拒否を変更しない。動的に変わるUniformの非有限値は公開Bindingで拒否し、GPU上の入力検査も維持する。

ただし GLSL 出力で `ShaderNumericChecks.FinalOutput` を明示した場合、途中の不正値は記録せず最終出力を検査する。

## 保存・互換

新規使用時だけIR24と `computeConstantProofs: "FiniteLiterals"` を記録する。`OutlineComputeValidation()` の `computeValidation: "FunctionCalls"` と同時に使用できる。flagを使わない旧IR／旧SourceとCook済み製品は維持する。新しいSource hash／Cook CacheKeyを持つ別の候補としてCookし、旧製品を後から書き換えない。

Pass／Resource／History、4096ノード・32Native・8資源などの既存上限は変えない。これはGPUの定数検査と、その境界による最適化阻害を減らす入口であり、実際の描画時間や画像一致は同じProductの代表比較で判定する。
