# 公開C# Shader部品 V1

`ShaderComponent<TInput,TOutput>` は既存の `ShaderGraphBuilder` を呼ぶ標準C#関数へ、明示入出力と検査を付ける制作入口である。独自言語、別のShader実行器、Native関数の追加枠ではない。入力と出力は通常のC# recordでよく、既存の波面・光学・泡の型をそのまま使える。

各部品は `ShaderComponentContract` に値portの名前・GPU型・色／座標semantic、必要なresource portのkind・型・semantic、使用できるStageを宣言する。port projectionには `ShaderComponentValue.From(name, expression)` と実際の同owner resource handleを渡す。resourceの名前やkind文字列だけではBindingを満たさない。

`Compose(graph, input)` はportを検査してから関数を実行し、宣言した出力を検査する。新しく生成した全式の外部依存は宣言済み入力の依存経路へ限定する。callbackが捕捉した未宣言の式、内部で新規生成するInput／Uniform／resource、未宣言resourceの読取り、別graphやdefaultの値を拒否する。callbackが失敗した候補graphは以後使用できない。入力portの検査段階で拒否した場合にはcallbackを呼ばず、そのgraphを維持する。部品内からBuildを呼ぶことも拒否する。最終Buildは各部品のStage要求を検査する。

部品のdefinitionは複数graphで再利用できる。出力recordを一度生成して同じ式を再利用すれば同じnode IDを参照する。`Compose` を繰り返した場合は独立した生成となる。暗黙のmemoization、共通式への置換、未使用式の削除は行わない。特に現行Computeの有限値・除算などのeager検査を、到達していない式だからという理由で削除しない。

次はWorldPositionへ高さを加える小さな例である。型と意味を合わせた任意の公開C#部品へ交換できる。

```csharp
using System.Numerics;
using Engine.Rendering;

record WaveInputs(ShaderExpr<ShaderFloat3> Position,
                  ShaderExpr<ShaderFloat> Height);
record WaveOutput(ShaderExpr<ShaderFloat3> Position);

var wave = new ShaderComponent<WaveInputs, WaveOutput>(
    new ShaderComponentContract("AddWaveHeight",
        [ShaderComponentPort.Value<ShaderFloat3>("Position", ShaderSemantic.WorldPosition),
         ShaderComponentPort.Value<ShaderFloat>("Height")],
        [ShaderComponentPort.Value<ShaderFloat3>("Position", ShaderSemantic.WorldPosition)],
        stages: [ShaderStage.Compute]),
    i => new ShaderComponentBindings([
        ShaderComponentValue.From("Position", i.Position),
        ShaderComponentValue.From("Height", i.Height)]),
    o => new ShaderComponentBindings([
        ShaderComponentValue.From("Position", o.Position)]),
    (g, i) => new WaveOutput(g.Add(i.Position,
        g.Scale(g.Constant(Vector3.UnitY), i.Height))));

var graph = new ShaderGraphBuilder();
var position = graph.Input<ShaderFloat3>("position", ShaderSemantic.WorldPosition);
var height = graph.Uniform<ShaderFloat>("height");
WaveOutput surface = wave.Compose(graph, new(position, height));
// 同じsurface.PositionをGeometry、別のShader式などの同graph処理へ渡す。
ShaderComponentInspection[] components = graph.InspectComponents();
```

再利用できる公開例は [OceanShaderComponents](ocean-shader-components-v1.md) の4 factoryと、[実resourceを受ける泡部品](ocean-resource-shader-components-v1.md)の2 factoryに置く。Tidal Coveは浅水包絡、泡coverage、残余Normal、集光の仮想光学面と周期泡Texture読取りをこの部品へ接続する。海面の共有データ契約は [OceanSurfaceData](ocean-surface-data-v1.md) を参照する。

`ShaderGraphBuilder.InspectComponents()` は部品ごとの生成node数、出力依存経路のnode数、未到達node数、共有入力依存数、Native呼出し・sample命令・実resource名を返す。入れ子の部品の親には子の生成式も含まれるので、親子の数を単純に合算しない。`ShaderAuthoringInspection.InspectCost(program)` は全Surface／ComputePair rootを含めて同じ構造を検査する。これらは宣言量であり、loop実行数、実tap数、分岐条件、GPU時間、byte容量を表すものではない。未到達数は安全に削除できる量という意味ではない。

部品receiptは1graph最大128呼出し、値port各64、resource port8。既存の4096node／32Native／8resource上限を増やさない。返す配列は呼出し側が変更しても内部契約へ影響しない。これらのreceiptと部品名は制作時の診断であり、保存IRへ別のModule宣言を追加しない。freshなShaderProgramはIRの外へreceiptを保持し、`ShaderAuthoringInspection.InspectComponents(program)`で型付きport・実node・resource名・部品をComposeしたC#行を取得できる。`HasComponentAuthoringMetadata`でfreshとcoldを区別する。canonical IR／Cook hashには追加せず、cold復元したProgramは `InspectCost` で検査できるが、部品単位のreceiptは元C#を再Composeする必要がある。[Composer・Live診断契約](shader-component-inspection-v1.md)を参照する。

V1のresource projectionはSampled2D／Cube／ShadowMap／GBufferの実handleを受ける。implicit `sceneLights` には公開の独立resource handleがないため、これを隠すMaterialLighting部品は拒否する。通常の既存C# helperは従来通り使用できる。一般のCLR処理の純粋性を自動証明する仕組み、部品単位のCook／差分GPU Compile、保存したModule署名、任意Stageの実行認証は後続である。

主要確認は `eng/verify-shader-components.ps1 -BuiltProductDirectory <固定CoreCLR製品> -OutputDirectory <新規run>`。CPU検査はportの所有・型／意味、明示resource、同じ直接helperのIR／生成Source、返却式再利用、失敗候補保持、未到達除算のeager失敗へ限定する。GPUの出力・資源回収は統合したOcean共有データ工程の代表確認で別に記録する。
