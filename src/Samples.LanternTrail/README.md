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

## River Spear — fish life and shallow-water optics

共通ホストの3作品目。初期Sceneは一匹、岩一つ、流れてくる餌。`RiverHabitat`が同じ流速場で餌と表面の流れの手掛かりを進め、`RiverFishState`が空腹・疲労・警戒から定位／採餌／帰還／警戒／逃走を選ぶ。クリック情報をAIへ渡さず、実際の入水・モリの接近だけを遅延付きで感知する。空振り後は別の定位点へ移り、刺激がなければ落ち着く。`State()`のfish配列は開発用の判断理由を返す。通常HUDは理由や位置マーカーを表示しない。

`SpearWorld`は64Hz・整数mmで魚の前後位置と方向を一度だけ確定する。命中と描画が同じ状態を共有し、相対移動する向き付きカプセルでモリ先端の区間接触を判定する。有限射程6.2m、13Tickの突き／26Tickの引き戻し。Save schema **2**には餌・撹乱・個体差RNG・行動・旋回・疲労・警戒と前後状態を含む。旧schema1のSaveは別契約として保持し、自動移行しない。

`CodeGameSession.Aim(PointerSample)` → `PointerTick(QuantizedAim, PrimaryAction?)`が入口。クリック時の座標とsequenceを固定し、次のTickで一度だけ消費する。停止中のクリックは破棄する。通常移動の`Controls`は+X=ゲームの右、+Z=ゲームの前で、画面方向へ自動補正しない。

`RiverSurface`は公開共通Color/View/Depth APIで同一画面の背景を合成する。水面との交点、複数波の連続法線、IOR1.333のFresnel、実水深に応じたBeer–Lambert吸収、反射する空／樹冠の環境、同じ光源方向のglint、実入水から広がる波紋、Depthで前景を拒否する弱い水面屈折を実装した。「水面なし」は同じTick・Scene・照明の観察用切り替え。魚の位置や衝突は変えない。

屈折は平面による平均位置ずれを相殺し、水面波の差分だけを32%の強度・最大1.2m光路へ限定する。これは照準平面を維持する明示的なゲーム調整であり、完全な物理屈折ではない。反射は手続き的な空／樹冠の環境で、実Sceneの鏡像や画面外物体を再描画するものではない。単一水面用で、多層透過・流体計算・濁り・泡の体積は非対応。`WaterSurfaceAuthoring.BuildAuthored`の完全なVulkan合成は既存のままで、Web対応済みとは扱わない。実写相当の画質と、人が行動を学べるかの評価は機能テストとは分ける。

アニメーション値は`ForwardFrameInput.ColorUniforms`に、宣言済みPassの完全な数値集合として渡す。Windowsは受理済みPassの型と値を全件検査後に更新、Webも全件検査後に既存UBOへ反映する。Shader IR・資源・見た目Revisionを毎Tick作り直さない。通常表示に画像読み戻しを入れない。

`eng/publish-lantern-trail.ps1 -Game river-spear`／`eng/publish-lantern-trail-web.ps1 -Game river-spear`で既存ホストへ配布する。CPUはWebBuildの`--verify-spear <report.json>`、実GPUはWindows hostの`--verify-spear <root> <shaders> <new-output>`、Nodeは`eng/verify-code-game-host.mjs`と`eng/verify-color-frame.mjs`。GPU検証は私有Captureによる固定Tickの連番・水面あり／なし・近景／全景・短いCamera移動と資源回収を記録する。固定入力による命中テストは遊びの面白さや実時間FPSを証明しない。

2026-10-18：Blender MCPで作成した[鮎と川石](../../assets/gameplay/river-models/README.md)をRiver Spearへ接続。鮎原本を流用した軽量Meshと4種類の川石を埋め込み、Windows／WebともSource不要で使用する。ゲーム内の鮎は約66cmへ拡大、尾だけのアニメーションと不透明ひれの制約がある。水面全体の写実品質は継続作業。

2026-10-18：観察・継続捕獲版は三匹／二領域、固定した画面rayと180mm/Tickのモリ、水面・ToneMap後の2D照準を使う。Webの「引き上げて釣果を見る」「別の配置で再挑戦」、WindowsのR／Nから継続を選べる。比較試遊メニューは1A/B＝一匹終了対継続、2A/B＝餌の見やすさだけ、3A/B＝個体別釣果だけ。設定と入力、釣果、任意の自由回答を記録する。Save schema3を使用し旧schema2は保持する。人の面白さ評価は未実施。[契約と試遊手順](../../spec/river-observation-loop-v1.md)を参照。
