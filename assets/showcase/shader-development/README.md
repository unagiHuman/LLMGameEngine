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

対象は現段階では単一、resourceなし、HistoryなしのColor passに限る。通常のcandidate診断はそのまま返り、対応外の変更は適用しない。GPU pipelineの作成と検査は現在GPU owner上であり、描画を妨げない完成版ではない。MaterialはCookの準備のみで、rendererへの反映は未実装。固定compilerは常駐せず、現状のMaterial Cookは複数回起動する。この試作はSDKの検索・配布にはまだ接続していない。
