# Lantern Trail

2026-10-18：保存・終了・画面基準入力と、二作目Clockwork Crossingは[共通ホスト契約](../../spec/code-game-host-v1.md)／[検証記録](../../plans/code-game-host-progress.md)。既存publisherへ`-Game clockwork-crossing`を指定して、同じWindows／Web経路で二作目を生成できる。

ソース不要のWindows配布物は`pwsh -File eng/publish-lantern-trail.ps1 -OutputDirectory artifacts/lantern-trail/player-build`で作る。生成した`player/`内の`Samples.LanternTrail.Windows.exe`を起動する。CoreCLR runtimeとCook済み昼夜データを含み、.NET SDK／Source／Shader compilerは不要。F5で保存、F9で停止して読込。配置先とデータ保存先は分離する。[Windows Player契約](../../spec/lantern-trail-player-v1.md)。以下の`eng/lantern-trail.ps1`は制作モード。

3つの灯りを回収して門を開き、奥の出口へ進む小さな3Dゲーム。ゲームlibraryは公開Simulation／Rendering APIだけを参照する。通常表示は既存Showcaseの共有GPU Consumerを使う。

リポジトリrootからPowerShell 7で起動する。

```powershell
pwsh -File eng/lantern-trail.ps1 -Action Play
pwsh -File eng/lantern-trail.ps1 -Action Verify
pwsh -File eng/lantern-trail.ps1 -Action Smoke
pwsh -File eng/lantern-trail.ps1 -Action Boundaries
```

既存の固定Shaderを再利用する場合は`-ShaderDirectory <fixed-shaders/a>`。Buildはこのゲームの閉包だけ、Windows CoreCLRを使用する。工具がない場合は`eng/engine.ps1 sdk setup`。出力は毎回新しい`artifacts/lantern-trail/<id>`へ作る。

操作はWASD／矢印で移動、Shiftでダッシュ、Spaceで一時停止。`1`／`2`で昼／夜の候補を表示し、ゲームTickを止める。Enterで採用、Backspaceで採用済みの見た目へ戻る。`P`で停止して実1080p Capture、`I`で現在の構成をJSONへ出力、Escで終了する。フォーカスを失うとキーを解除して停止する。

## LLMから見た目を試す

実行中の`<output>/run/request.json`へ新しいsequenceの要求を保存すると、GUI操作なしでホストが実行する。書きかけの読込を避けるため一時fileへ書いてからrenameする。`response.json`のsequenceとstatusを確認する。処理はWorld／Rendererの所有threadで直列化する。

```json
{"sequence":1,"action":"inspect"}
```

返信の`current.appearance.shown`に現在の照明・材質色・色効果が入る。そのobjectをコピーして必要な値だけ変更し、次の要求の`look`に渡す。

```json
{
  "sequence": 2,
  "action": "preview",
  "expectedRevision": 2,
  "look": {
    "id": "my-warm-look",
    "sun": {"x":-5,"y":9,"z":-5},
    "lightColor": {"x":1,"y":0.86,"z":0.65},
    "intensity": 2.7,
    "ambient": 0.2,
    "floor": {"x":0.18,"y":0.35,"z":0.32,"w":1},
    "stone": {"x":0.46,"y":0.57,"z":0.48,"w":1},
    "tint": {"x":1.06,"y":1.02,"z":0.95,"w":1}
  }
}
```

`expectedRevision`は直前の返信の`current.revision`を使う（上記2は例）。preview／accept／revert／pause／resumeで必須。不一致は`STALE_REVISION`、欠落は`EXPECTED_REVISION_REQUIRED`で拒否する。キーボードによる見た目の変更も版を進めるため、古い構成を基に上書きできない。

返信には`playbackState`と`pauseReason`、`appearanceRevision`、`connectionState`も含む。同じ見た目のPreviewでも停止状態は`previewing`になる。focus喪失後は復帰して明示再開する。長い候補準備／Captureは期限付き処理通知で接続を維持する。

同じTickで`{"sequence":3,"action":"capture","name":"candidate"}`を実行して画像とreceiptを読み、新しい返信のrevisionを使って`accept`または`revert`を送る。比較前の画像も`pause → capture`で保存する。`resume`は未採用の候補がある場合に拒否する。要求は64KiB以下。sequenceの再送は`duplicate`を返して二重実行せず、拒否後の再試行にも新しい番号を使う。これはこのサンプルの制作入口であり、新しいエンジン共通プロトコルではない。

## 変更する場所

|変更|ゲーム側の入口|
|---|---|
|歩行／ダッシュ|`TrailGame`の`movement`slotに渡す`TrailMovement`。`new TrailGame(false)`が通常移動、`true`がダッシュ対応|
|回収・門・クリア|`TrailGame.cs`のcollection／goalルール。Sceneはsnapshotから表示を決める|
|状態→位置・表示・材質|`TrailScene.Bind`。位置に限らず通常C#で変換できる|
|照明とパレット|`TrailLook`。JSON候補でも編集可能|
|独自マテリアル／色効果|`TrailLook.Glow`／`BuildPlan`。既存のShaderGraph／共通Planへ降りる|

基本的なホスト接続は次の形で済む。

```csharp
var game = new TrailGame(dashEnabled: true);
var scene = new TrailScene(game.State, sourceHash);
game.Step(new TrailInput(1, 0, Dash: true));
var snapshot = game.Capture();
var frame = scene.Bind(snapshot, TrailLook.Day, game.World.Save());
var plan = TrailLook.BuildPlan(RenderFeatureBindings.Empty.With(TrailLook.Input, TrailLook.Day));
// Windows側の既存RenderAuthoringJob.TryApplyでplanとframe.ToForwardFrameInput()を適用する。
```

この短さは、ゲーム固有のルール・Geometry・Scene bindingを上記の通常C#に分けた結果であり、エンジンが任意のゲームを自動生成するという意味ではない。ルールの差し替えは新しいゲーム構築で検証する。異なるルール契約のSaveを読み替える機能は追加しない。

## 証拠と制約

Verifyはoffscreen制作Sessionで実入力テープによる回収→門→クリア、同じテープのSave一致、昼夜の画素差、取り消し、無効候補での旧状態保持、近遠と短いCamera移動、資源回収を確認する。Smokeは実WindowのキーmessageとJSON要求、共有GPUでのクリア、通常画像転送0、表示接続の拒否、revision境界、同条件の画素、回収と120frameの通常作業時間を確認する。物理キーボードを人が操作したという証拠とは区別する。

各`captures/<name>/`に`color.png`、`receipt.json`、`logic.save`、`scene.json`、`plan.json`を保存する。receiptには実Source／DLL／描画設定、Tick／Seed、実Camera、解像度、History数と準備frame数がある。実装を変更したら新しいBuild／runを使用し、古い画像へ新しい検証結果を付け替えない。

通常表示は1920×1080のVulkan→共有GPU画像→既存Presenterで、Window表示は1440×810。通常フレームの画像読み戻し・CPU画像転送は0。P／JSON captureなどの明示要求だけで画像を取得する。offscreen制作Sessionは512×288、package保存は既存256px上限を守り256×144へexportし、既存のpresentation rendererで1920×1080を生成する。Historyは0、比較の準備は2frame。新しいTemporal効果の比較は今回の範囲外。詳細は[共有表示の契約](../../spec/lantern-trail-gpu-view-v1.md)。

通常のWindows Playerはソース不要、WebはNativeAOT-LLVM／WebGPUで実行できる。Source走査は制作モードだけに残る。任意ゲームの独立した制作SDK、ゲーム全体のWindows NativeAOT、一般物理、音、animation、別PC／別GPUの受入と長時間性能は後続。影は配布工程で局所改善したが、画質全般や安定60FPSの認証とは区別する。

## River Spear

共通ホストの3作品目。`RiverSpearSession`が固定の透視Camera・川と魚・見た目を定義し、`SpearWorld`が64Hz・整数mmの遊泳、有限射程6.2m、13Tickの突き／26Tickの引き戻し、相対移動のswept ellipsoid接触と獲得を保持する。左クリックの座標とsequenceを押下時に固定し、次のTickで一度だけ消費する。dashの転用や専用ホストはない。

`CodeGameSession.Aim(PointerSample)` → `PointerTick(QuantizedAim, PrimaryAction?)`が入口。正規化座標は左上原点Q65535、aimは量子化したworld mm。通常移動の`Controls`は+X=右、+Z=ゲームの前で、画面投影による補正は行わない。`ScreenPlaneInput`は明示用途の補助APIとして残る。

水は共通Targetで明示的に選んだ簡略表示（水色の川底・弱いglint）で、屈折・反射・海の流体表現を認証していない。魚の位置を屈折で動かさない。見た目2で水色を外して切り分けられる。`WaterSurfaceAuthoring.BuildAuthored`はVulkan assembly側にあり、ゲームの共通DLLへ依存を混ぜない。

`eng/publish-lantern-trail.ps1 -Game river-spear`／`eng/publish-lantern-trail-web.ps1 -Game river-spear`を既存の同じ配布経路へ渡す。CPU境界テストはWebBuildの`--verify-spear <new-report.json>`、Windows実GPUとmouse messageはWindows hostの`--verify-spear <root> <shaders> <new-output>`。記録入力は`CodeGameScenarios`の量子化したActions。
