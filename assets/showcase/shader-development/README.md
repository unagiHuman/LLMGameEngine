# Shader 開発用 worker の試作

`PostModule.cs.txt` と `MaterialModule.cs.txt` は `IShaderDevelopmentModule` の最小例。開発hostが一方を編集可能な `.cs` にコピーし、CoreCLRの `Engine.Rendering.Live` を参照して利用する。ゲーム製品には参照を追加しない。固定compilerの検証と通常のCook・package検査を通す。ファイルの監視はhost側で行う。

```csharp
using var reload = new ShaderDevelopmentReload(
    sourcePath, "PostModule", engineRoot, cookDirectory, cacheDirectory,
    ShaderDevelopmentKind.Color);
await reload.Ready;
ShaderDevelopmentResult prepared = await reload.RequestAsync(sourcePath);
if (!prepared.Prepared)
{
    foreach (var diagnostic in prepared.Diagnostics)
        Console.Error.WriteLine($"{diagnostic.File}:{diagnostic.Line}: {diagnostic.Code} {diagnostic.Message}");
    return;
}
// hostが現在の宣言とprepared.Colorからcandidate planを作り、
// rendererとpass ID、固定のfinite検査Shaderを渡す。
ColorShaderReplacementResult result = await reload.ApplyColorAsync(
    prepared, renderer, candidate, passId, finiteValidationShaderPath);
// Appliedは交換の結果であり、hostが最初の新Presentを別途確認する。
```

開発 bundle では背景 pipeline 作成と有限性検査後の交換を利用できる。同じ宣言なら対応する History と資源を保持し、限定された storage buffer／History の寸法変更は候補資源・descriptor・reset 済み History を私有準備してから交換する。結果の `HistoryDisposition`、`ResetHistories`、`RecreatedResources` と診断を確認する。対象・制約と candidate plan の例は SDK の `examples/shader-development/README.md` を参照。`CreateCandidate` は同一形状用で、寸法変更には完全な candidate plan が必要。

`SHADER_DEV_NATIVE_NONFINITE_LITERAL` は native 関数が scalar `asfloat` の非有限 bit 定数を直接返す場合を診断する。任意の native 式の有限性を保証するものではなく、既存の候補有限性検査も維持する。開発 bundle の参照や iteration Shader を製品へ入れない。
