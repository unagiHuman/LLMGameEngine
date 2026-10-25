# G4 SDK統合

2026-10-20。Camera・Tween・Sprite・Flipbook・2D Physics・Tilemapを6つの独立ゲームtemplateとして通常SDKへ統合した。既存15 templateを保持し、エンジンソースなし／空cacheからCoreCLR・NativeAOTを生成・Build・実Window動作まで確認した。全49カテゴリは継続中で、次はG5のSkeleton／Skin／Clipを既存実装と照合する。

契約は [scene-g4-sdk-v1](../spec/scene-g4-sdk-v1.md)。通常入口 `eng/engine.ps1 sdk build` を使用した。最終出力は `artifacts/instant-game-g4-sdk-20261020/EngineSdk-v2`、21profile／566payload、参照snapshotは2,191file。binary manifest SHA256は `f85b5f4785ddf4a890c0657850969f385bc5fe673451da2feac0663cbbc57420`、source fingerprintは `b3e0bb86015438cb5ac3af8c56b81ee51ad86525f5badba7c5de5a85d6823ab0`。SDKは出力後に変更していない。`sources/`は出力時点の資料であり、この最終結果はcheckout側へ記録した。

生成器はschema17〜22のsource／shader／公開assembly列・factory・serializerを固定する。Camera／Tweenは3game C#、他4例は4game C#。全例は11engine assemblyを参照し、ProjectReferenceは0。Cameraの生成factoryも含め、名前空間を生成ゲームへ移す。既存15 templateの145生成fileは旧G3生成器と全byte一致、不正な新descriptor24件を出力file0で拒否した。`generator-compat-v1/report.json`を参照。

配布は通常SDK閉包をBuild／reuseした。Scene Windowの15DLLをTilemap限定Build版と照合するとAssets／Scene／Rendering／Vulkanの4DLLが異なり、他11DLLは同byte。今回の検証は新SDKの実DLLに対して行った。新たなエンジンAPIや保存形式の変更はない。

checkout外の `C:/Users/tiger/AppData/Local/Temp/lg4-a3c034fc` へbinary payloadだけをコピーし、`src/`／`sources/`を置かず、初期空NuGet cacheとSDK offline feedから6gameを生成した。消費側 `G/` がゲームC#、`B/` が両runtimeの実製品、`S/` がsourceなしSDK、`P/` が新しいcache。固定.NET hostは工具として使用し、エンジンC#はCompileしていない。`consumer-v2/report.json`に全54command、Compile項目・SDK内11DLLの解決先・実製品を記録した。

|Template|CoreCLR／NativeAOTの各CPU検証|各runtimeの実Present|主要動作|各renderer／Font回収|
|---|---:|---:|---|---|
|scene-camera|58|100|6mode・遮蔽34回・対象喪失／再取得・保存読込・右drag／F10|374/374・229/229|
|scene-tween|63|140|Pause／Play・Seek／取消・3cycle以上・完了・保存復元|942/942・816/816|
|scene-sprite|57|90|Flip2・順序／frame変更・alpha選択・再利用・不正復元保持・GPU4画素|178/178・123/123|
|scene-flipbook|52|100|3体独立・全4frame／24変更・逆再生完了・速度／Pause／Seek・GPU4画素|578/578・774/774|
|scene-physics2d|40|180|Jump／着地・carry5・壁16・Trigger1/34/1・保存復元／失敗保持|1522/1522・2328/2328|
|scene-tilemap|77|270|配置3／消去1・回転／Layer・再生成1／失敗1・復元失敗2の保持・最大350quad|2242/2242・5618/5618|

各runtime計347CPU条件・880Present。全12game Build／Publish成功、警告・error0。全例で通常最終画像readback／CPU転送0、presenter23/23・NT handle9/9、renderer／Font全回収。F10は実GameWindowの入力結線で確認した。CPU保存19組、Window保存／descriptor／trace48組、native1920×1080 PNG71組はCoreCLR／NativeAOTで全byte一致（PNGは全画素も一致）。集計は `completion.json`、API検証は `cpu-v1/`。

実画像を近景・遠景・移動で確認した。CameraはCoreCLR近64／遠78frameとNativeAOT移動70frame、TweenはCoreCLR85／93／101、SpriteはNativeAOT52／64／68、FlipbookはCoreCLR68／76／80、2D PhysicsはNativeAOT140／164／150、TilemapはCoreCLR204／212／230とremote256。全て同じSDK・各templateの同じsource／照明／色処理・native1920×1080、外部Temporal Historyは使わない。

Camera以外にも自動進行時刻の差がある。Tween／Sprite／Flipbookは補間・再生を継続するため、Cameraだけを変えた静止比較ではない。2D Physicsの近140／遠150／移動164frameはtick132／142／156。Tilemapの近204／遠212は同799cell・7Colliderでtick196／204、移動230は衝突再生成後の800cell・8Collider／tick13、remote256はtick39・可視350quad。remoteは離れた領域の一部を示し、全800cellの同時表示ではない。

今回のサンプルは単純な3D形状とpixel artによる機能例。近景で他Objectが画面外へ切れる構図や、nearest回転の階段状輪郭を含む。SDK由来の欠落・破損・復元後の表示不整合は観察しなかったが、自然な接触・写実品質や60FPSの認証には使わない。海の泡の画質未受理を取り消さない。

試遊入口は次の通り。新しいrun出力を作り、検証済み製品を起動する。F10で終了する。製品は上記の消費側ディレクトリへ保持している。

```powershell
pwsh -File eng/play-g4-sdk.ps1 -Game tilemap -Runtime CoreCLR
pwsh -File eng/play-g4-sdk.ps1 -Game camera -Runtime NativeAOT
```

起動script自身もNativeAOT Cameraの100Presentで確認した。ゲームは `camera / tween / sprite / flipbook / physics2d / tilemap` を選択できる。生成・BuildはSDKの `new-game.ps1`／`build-game.ps1` を使う。

初回 `EngineSdk-v1` はsandbox内の復元子processがexit1で停止した。固定工具だけのPATHで通常入口を再実行し、v2が成功した。`consumer-v1` は実Camera100Present成功後、検証器のResolveReferencesが自動GlobalUsingsもCompile列へ加えたため件数検査で停止した。評価時のゲームsource列とTarget実行後の解決DLL列を別queryへ修正し、新しい空cacheのv2で全6gameを確認した。失敗report・ログ・実画像は保持し、SDKやgameの検査条件は緩めていない。

Web、実Gamepad／Touch、全game atomic checkpoint、2D dynamic／複数Character、厳密Boxcast面Normal、Animation Event／Crossfade、autotile／isometric・状態維持live物理差分は別工程。G4のWindows SDK接続の主要経路を確認した範囲であり、全49カテゴリの完了ではない。
