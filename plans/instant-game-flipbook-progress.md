# G4 — Sprite Flipbook

2026-10-19。P1-26をWindowsの限定対応へ進めた。Clip Asset・再生API・独立DLL例を実装し、CoreCLR／NativeAOTのCPU各52条件・実window各100Presentを確認。49カテゴリの実装目標は継続する。

## 実装

[公開契約](../spec/sprite-flipbook-v1.md)と[独立例](../examples/SpriteFlipbookStarter/README.md)。

- AssetsにSpriteFlipbookClip／Keyを追加。順序付きAtlas frameと可変Duration、Uniform FPS、片側frame境界、canonical descriptor保存とAsset契約。
- SceneにSpriteFlipbookPlayer／Settings／Frameを追加。既存Tween clockを所有し、速度・Delay・再生／Pause／Cancel／Restart／Seek、Loop／PingPong／Reverseを接続。
- Float easing値でframeを選ばず、現在elapsedとcycleからclip秒を得る。表示index変化・通過cycle・終了通知と、scrub／restoreの静かな観測を区別。
- 200byteのFLIPB001で現在Speedと既存時計を保存。Clip hash／設定／二重hash等を検証してから交換。SpriteへのApplyは既存の世代handleを使い、対象と時計を明示的に分ける。

実行例は同じ4frame pixel robotを、可変時間のLoop／1.5倍速PingPong／0.5倍速の有限逆再生で3体動かす。キャラクターの身体移動solverやFrame callback列を作り直していない。

## 製品と検証

`artifacts/instant-game-flipbook-20261019/runtime-v1`の15DLLが対象。Sprite runtime-v3からAssets／Sceneの2DLLだけ限定Build（4.66／5.08秒・各警告0error0）、他13DLLは同byte。Rendering／Vulkan／Shader変更は0。

|検証|最終run|結果|
|---|---|---|
|CoreCLR CPU|`cpu-coreclr-v2`|52条件・2Compile／0ProjectReference／9assembly|
|NativeAOT CPU|`cpu-native-v1`|同52条件・ILC／exe実行|
|CoreCLR実window|`window-coreclr-v1`|100Present・4Compile／0ProjectReference|
|NativeAOT実window|`window-native-v1`|同100Present・ILC／exe実行|
|旧compiled Sprite|`legacy-sprite-v1`|新15DLLで57条件passed|
|再照合|`completion.json`|15製品・13code file・保存等17組・24実PNGの所在|

CPUは順序・可変時間・コピー所有、重複source frameの許可、Uniform FPSと前進／逆方向の境界、clip／registry／descriptor拒否、非2進数の境界、Delay・終端・大きいdt／cycle・停止／速度0／変更／Cancel／Seek／逆再生／PingPongを確認。途中保存と同入力の継続、Clip／設定差・破損・内側hash・scaled timeの失敗時保持、実SpriteSceneへの適用と古いhandle／別thread拒否も検査した。

各windowでPause1／Play2／速度変更3／Seek1／Cancel1／Flip2／Save1／Load1、全4frame、index変更24、有限逆再生の終了通知1。3Player／Scene／Cameraを事前検証してから復元し、復元frameで保存byte／Sceneをexact比較した。Clip契約差で拒否した候補が現在状態を変えないこと、walkへのalpha選択1、F10実入力も確認した。自動Win32 messageによる操作であり、人間のhardware試遊とは区別する。

診断captureの実GPUで、frame indexと反転した位置に対応する色マーカー4条件をassertした。Renderer578/578、Presenter23/23、window handle9/9、Font774/774を各runで回収し、通常の最終画像readback／CPU画像転送0。Texture初回／vertex更新の既存uploadは使用する。100回の固定dt検査であり、Sprite GPU時間や長期安定60FPSを認証しない。

## 見え方と保存

同じ最終15runtime・Scene／照明／色処理・固定dt／操作列・Historyなし、producer1920×1080で確認。両runtimeのnative等倍[近景](../artifacts/instant-game-flipbook-20261019/window-coreclr-v1/gpu/near.png)・[回転／移動](../artifacts/instant-game-flipbook-20261019/window-coreclr-v1/gpu/travel.png)・[遠景](../artifacts/instant-game-flipbook-20261019/window-coreclr-v1/gpu/far.png)を実閲覧した。Camera以外にもPlayer時刻が進み、手足／bobと色マーカーが変わる条件。近景はwalkの全身、遠景は独立した3体を確認した。Nearestのpixel輪郭と校正用マーカーは意図した素材。自然な歩行・物理接地・写実の受理ではない。

CPUのClip／Flipbook／Scene、windowのAtlas／Clip2種／Scene／Player3体／Camera／traceと途中保存5ownerの計17組は、両runtime間で全byte一致。snapshotの速度・clock継続は同runtimeでも検査した。12種類×2runtimeのPNGを保持し、今回の通常確認へ全画素matrixは追加していない。

## 途中の修正と次工程

CPU v1のfixture initializerで`Speed:.25`と誤記し、実C#構文の`Speed=.25`へ直した。失敗Buildの原本は保持し、productionの動作や予算を変えて成功扱いにしていない。

PingPongは既存Tweenの時間折返しであり、端frameは両方向の区間で表示される。端を除いた特定の並びは作者のframe列／Durationで定める。ClipとTargetの全owner atomic checkpoint、Animation Event、Crossfade／多track blend、Web／新SDKは残る。次はP0-18の2D Collider／Trigger／Character Controllerを既存物理／queryと照合し、その後Tilemap・G4 SDKへ進む。
