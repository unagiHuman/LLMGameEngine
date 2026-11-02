# デモのFreeCamera

Windowsの共有GPU表示デモに、ホスト所有の閲覧カメラを追加する。通常の `GraphicsShowcase` とSource Reload可能な `GraphicsShowcase.Live` が同じ入力経路を使う。ゲームのSimulation入力やConsole内Game Viewの入力とは別の入口である。

| 操作 | 動作 |
|---|---|
| 右マウスを押す | FreeCameraを有効にし、押している間は相対マウスでyaw/pitchを操作 |
| WASD | 前後左右へ移動。前進は視線方向 |
| Q / E | world下 / 上へ移動 |
| Shift | 5m/sの移動を3倍にする |
| F | FreeCameraと作者の自動／固定カメラを切替 |
| Esc | マウス操作中はカーソル拘束解除。それ以外はデモ終了 |
| Space / C | 既存のSimulation一時停止 / Capture |

FreeCamera中は右マウスを放してもWASDで移動できる。対角移動を正規化し、pitchは±89度へ制限する。移動は実時間で、1回の更新は最大0.1秒に制限する。マウス感度はraw countあたり0.0025radで、delta timeを掛けない。一時停止・`--fixed-time`・`--animation-step` はカメラの時計を止めない。飛行カメラであり、重力や物体との衝突はない。

起動時から有効にするには `--free-camera true` を渡す。省略時は作者カメラで開始し、Fまたは右マウスで切替できる。有限frame数の既存録画は入力しない限り作者のカメラを維持する。海のwrapperには `-FreeCamera` を追加した。

```powershell
# 全デモ共通の入口。Outputには新しいディレクトリを指定する。
pwsh -File eng/engine.ps1 render showcase --watch --output artifacts/my-free-camera-demo --free-camera true

# 今回確認したエンジン製品で、最新の水際デモを自由に閲覧する。
pwsh -File artifacts/showcase-free-camera/start-demo.ps1
```

## 入力と所有権

キーボードとraw mouseは表示側Win32 windowで受け、既存の `ready` / `presented` / `state` 返信へ小さい `ShowcaseCameraInput` を載せる。マウスは累積countを一回だけ消費し、キーは最新の保持状態を使う。複数のpipelined返信でもcountを上書きせず、次frameへの二重適用もしない。画像readbackや新しいGPU資源を入力のために追加しない。

マウス操作中だけwindow内へclip/captureする。ボタン解除・Esc・focus喪失・capture喪失・window終了で解除し、以前のcursor boundsを戻す。focus喪失は保持キーも消去する。別アプリのキーボードをglobal pollingしない。

ホストは作者のprojectionと照明を保ち、Eye / ViewDirection / ViewProjectionだけを変更する。作者のカメラと自由視点を別に保持し、Fで戻した後に再度有効化すると、その時点の作者カメラから開始する。Reloadではホストの自由視点を保持し、新moduleへ最終viewを通知する。切替時はTemporalを明示resetする。

## 公開制作API

`RenderSceneFrame.WithCamera(camera, preserveDirectionalShadowSelection: false)` は検査済みのowned CPU snapshotを返す。既存の資産・binding・authoring identityは保持し、元snapshotの配列を外へ出さない。新しいviewについて既存frame検査を行う。

Builderが完全検証した私有Frameでは、検証済みの同一Mesh・Worldに限り、現在Cameraの数値headroomを確認したうえで頂点走査の結果を再利用する。CameraとCascade選択の検査は毎回実施し、証明がない場合やheadroom不足・LOD crossfadeでは従来の完全走査を行う。失敗時は元Frameを保持する。詳細は `render-60fps-priority-v1.md`。

ホストの閲覧modeでは `preserveDirectionalShadowSelection: true` を指定する。作者の既存Cascade選択viewを保持し、既存Shadow mapを再利用する。これはShadow mapの追従・再fitではない。作者のShadow領域を越える閲覧時の品質は別工程である。

カメラ依存の公開Pass値を持つLive moduleは任意の `IRenderLiveView` を実装する。

```csharp
public void SetViewCamera(ForwardCamera camera) => previewCamera = camera;

// Frameは作者のカメラを返す。ホストはFrame/Compose後、Parameters前に最終viewを通知する。
// Parameters内のcamera-following格子などはpreviewCamera.Eyeを使う。
```

通知は初回準備、通常frame、Reload準備でも行う。`IRenderLiveBackgroundModule` が許可した私有候補では準備workerで呼ばれることがある。mainとworkerのcallbackは重ならない。海は `Scene.ViewCamera` を作者のCameraとは別に保存し、CameraLodの位置更新へ接続した。

## 確認範囲

今回の入口はWindows CoreCLRのデモhost。入力のCPU math診断は `Engine.GraphicsShowcase.Live.dll free-camera-check`。実window・別プロセス・GPU表示の結果は[進捗](../plans/showcase-free-camera-progress.md)に記録する。NativeAOT・SDK配布・他Target・Console内Game Viewへの同じ操作の接続は別工程とする。
