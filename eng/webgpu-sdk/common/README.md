# Code game ABI

`CodeGameExports.cs`をBrowser projectからsource-linkし、同じnamespace／partial classで次だけを実装する。

```csharp
namespace Engine.Rendering.Browser;
public static unsafe partial class BrowserExports
{
    private static partial CodeGameSession Create(string gameId, string sourceHash)
        => MyGameCatalog.Create(gameId, sourceHash);
}
```

GameはEngine.Renderingの`CodeGameSession`を実装する。通常入力のCamera投影とFrameの配列化は基底クラスに任せる。`trail_*`のexport名は既存配布物との互換用。bridgeを作品ごとにコピーしない。

Source profileでの実例は`Samples.LanternTrail.Browser/GameEntry.cs`。既存GravityGate binary SDKの対応範囲や固定ILセットを、これだけで拡張したことにはならない。
