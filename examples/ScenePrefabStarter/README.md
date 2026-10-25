# Scene／Prefabの独立した最小例

`Engine.Gameplay`／`Engine.Simulation`／`Engine.Rendering`等の5DLLだけを参照する。エンジンのProjectReferenceや固定ゲームSampleを使わず、子を持つPrefabの二重生成・親の回転・ECS Componentの生成・保存再開・Render Scene Documentの出力を行うCPU例。ウィンドウを開くゲームHostではない。

まずrepository rootで `pwsh -File eng/verify-scene-foundation.ps1` を実行し、表示された `<output>/product` を使用する。固定.NET 10.0.401で、次のようにBuild・実行する。

```powershell
pwsh -File examples/ScenePrefabStarter/run.ps1 -EngineProductRoot C:/absolute/product -OutputDirectory artifacts/starter-output
```

既存の出力は上書きしない。source checkoutの通常の私有NuGet cache環境を使用する。配布SDKへの同梱・任意ゲームHost・GLB／Texture取込・Collider Bindingは後続工程。
