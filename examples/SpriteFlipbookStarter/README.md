# SpriteFlipbookStarter

公開DLLだけを使う4Compile／0ProjectReferenceのWindows例。1枚の4frame Atlasから、可変時間の通常Loop、1.5倍速Ping-pong、0.5倍速の有限逆再生を独立して表示する。pixel robotの手足とbobが変化し、隅の色マーカーで実GPUの選択frameを検査する。

```powershell
pwsh -File eng/verify-flipbook-window.ps1 `
  -EngineProductRoot artifacts/instant-game-flipbook-20261019/runtime-v1 `
  -ShadersRoot artifacts/instant-game-gameplay-sdk-20261019/EngineSdk-v3/shaders `
  -OutputDirectory artifacts/my-flipbook-check
```

`-Runtime NativeAOT`にも対応。既存出力は上書きしない。通常操作は生成した製品を`--self-test`なしで起動する。

```powershell
.tools/dotnet/dotnet.exe artifacts/my-flipbook-check/product/SpriteFlipbookStarter.dll `
  artifacts/instant-game-gameplay-sdk-20261019/EngineSdk-v3/shaders `
  artifacts/my-flipbook-play
```

Spaceで左のwalkの再生／一時停止、Rで最初から再生、Cで取消。1／2／3は速度0.5／1／2、Jはtimeline0.4375秒へSeek、XでFlipする。他の2体は独立して進む。左clickでalphaを考慮して選択し、WASD／右drag／wheel／QEでCameraを操作する。F5で3Player＋Sprite Scene＋Cameraを同セッション内へ保存しfileも出力、F9で読込、F10で終了。

自動操作は100Present、Pause1／Play2／速度変更3／Seek1／Cancel1／Flip2／Save1／Load1。全4frameの表示、表示index変更24、有限逆再生の終了通知1、Clip契約差の失敗時保持、保存後の正確な復元とalpha選択を検査する。実GPUで色マーカー4条件をassertし、停止・復元・近景・回転移動・遠景等12種類のnative1920×1080 PNGを残す。通常表示の最終画像CPU転送0、終了資源回収を確認する。

これはpresentationのFlipbook。キャラクターの物理移動や足の接地をシミュレートする例、Animation Event／Crossfade、全game checkpointではない。[公開契約](../../spec/sprite-flipbook-v1.md)と[検証結果](../../plans/instant-game-flipbook-progress.md)。SDK templateへの同梱・2D Physics／Tilemapは後続。
