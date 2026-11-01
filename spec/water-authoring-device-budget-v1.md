# 水面・海の便利 API と Shader 予算

`RenderAuthoringComposer.CreateShaderBuilder(kind, passId)` は、その場面で `c.Resources.UseDeviceBudget(policy)` が宣言済みなら `ShaderCapacity.DeviceBudget`、それ以外では従来の `Standard` を選ぶ。宣言は便利 API より先に行う。水面／泡／海の該当 API はこの入口を使う。旧 preset の Shader IR・cache key・保存物の意味は変えない。

Shader 1本の入力予算は既存 Shader 契約の既定 **2 MiB**。`RenderBudgetPolicy.InputBytes` は場面全体の別予算であり、Shader 単位の上書き設定にはしない。Shader の宣言・生成 Source・製品など既存の各検査と固定上限を維持する。場面全体の予算も別に検査する。超過は `DEVICE_BUDGET_INPUT` または該当する製品診断とし、pass・必要量・予算・出所を調査できる。成功した authoring Build の `ShaderInspections` は各 `Subject`、`Capacity`、`InputBudgetBytes`、`BudgetSource` を持つ。これは作成時の receipt であり、旧保存物に作者側の予算出所が新しく保存されたことを意味しない。

たとえば `RenderAuthoringJob.Build` の compose 内で、公開の泡 recipe に 33 個以上の関数を組み込める。以下は抜粋で、通常の `Forward` と戻り値も compose に接続する。

```csharp
c.Resources.UseDeviceBudget(new RenderBudgetPolicy(nativeBytes: 256L << 20));
var coast = WaterFoamAuthoring.BuildCoastMaterial(c, "coast", (b, uv, world) => {
    var g = b.Graph;
    var value = g.Constant(.01f);
    for (int i = 0; i < 40; i++) {
        var name = "exampleNative" + i;
        g.RegisterNative(new(name, ShaderValueType.Float, ShaderSemantic.None,
            [new("x", ShaderValueType.Float)], "x+0.000001", [ShaderStage.Compute], ["float32"]));
        value = g.Call<ShaderFloat>(name, null, ShaderValue.From(value));
    }
    return value;
}, (b, uv, world) => b.Graph.Constant(0f));
// build.ShaderInspections: Subject == "pass:user-coast-field"
```

完全に動く GPU 境界例は `PipelineProbe water-authoring-budget <engine-root> <shader-dir> <new-output>`。GPU を排他で使い、出力の `report.txt` に旧設定の拒否、DeviceBudget の Native 48／4,488 nodes、実描画・回収、波・FFT の時間更新と他 Shader の拒否を記録する。`OutlineComputeValidation` と定数 proof の再利用を明示している。固定 Slang の `-O2` は同規模の非 outlined fixture で stack overflow した失敗もあり、全ての式形状での成功は保証しない。

独立して先に作る OceanWave／OceanFft の固定 recipe は、DeviceBudget の場面へ接続すると対応する Shader 宣言へ変換する。元の recipe と既存の `WithTime` を保持し、更新は変換後の完全一致した IR に限って受け付ける。別の Shader、所有者、resource や値の検証は省略しない。OceanWave の作成時点で composer がある場合は `OceanWaveAuthoring.Build(c, passId, grid, waves)` も使える。
