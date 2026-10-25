# G4 — 共通Camera Rig

2026-10-19。P0-09の5modeをWindowsで限定対応へ進めた。公開API・DLLだけを参照する独立ゲーム・CoreCLR／NativeAOTのCPU各58条件と実window各100Presentを確認。49カテゴリの実装目標は継続する。

## 実装

`Engine.Gameplay.Scene`へ`CameraTargetPose`／`CameraRigSettings`／`CameraRigController`／`CameraLens`とread-onlyの`CameraPhysicsObstruction`を追加。[公開契約](../spec/camera-rig-v1.md)。

- Followの作者offset／指数追従、FPSの現在頭位置anchor、TPSの対象向き＋shoulder、world Orbit、平行投影Top-downとnorth回転。
- 既存Input Actionの短drag／取消、dtと独立したmouse delta、pitch／zoom上限。対象消失／再取得とIdentity／Lifetime切替、明示cut。
- authored light／exposureを保つperspective／orthographic Lens、中心ray／平行rayとの整合。
- 既存Physicsの球ShapeCastをsegmentで再利用し、skinを保って壁の手前へ短縮。現在Worldと自己Collider除外を呼出側から解決。初期重なりは明示flagで残す。
- 設定契約付き`CAMRIG01`、厳密な破損／範囲検査と保存からの継続。単一writer／callback再入拒否、失敗時の旧state保持。

[CameraRigStarter](../examples/CameraRigStarter/README.md)は3Compile／0ProjectReference／11engine assemblyの独立例。SceneGraphで対象を動かし、静的PhysicsはCameraの遮蔽queryだけに使う。身体のground／jump等を実装した例と混同しない。

## 製品と検証

`artifacts/instant-game-camera-20261019/runtime-v1`の15DLLが対象。受理済みG3 `EngineSdk-v3/lib/scene-window/coreclr`からScene1DLLだけ限定Build、26.44秒・警告0error0。他14DLLは同byte。既存のSDKは変更していない。

|検証|最終run|結果|
|---|---|---|
|CoreCLR CPU|`cpu-coreclr-v3`|58条件・1Compile／0ProjectReference／9assembly|
|NativeAOT CPU|`cpu-native-v1`|同58条件・ILC／exe実行|
|CoreCLR実window|`scene-coreclr-v2`|100Present・3Compile／0ProjectReference|
|NativeAOT実window|`scene-native-v1`|同100Present・ILC／exe実行|
|旧compiled consumer|`legacy-cpu-v1`|Input／Free Camera36＋Scene Flow53条件passed|
|直接再照合|`completion.json`|15製品・12code file・保存／記録7組・実PNG12組|

CPUは5modeの位置／向き、半減期追従、極制限、入力解放／取消、dt非依存、実parent付きworld pose、投影／ray、対象寿命、外部probe失敗／再入、snapshot破損／設定差／別thread拒否を検査した。実Physicsの自己／Trigger除外、初期重なり、clear path、球radius込みの壁停止、query前後のPhysics同byteも確認した。

各windowは6mode・壁短縮34frame・cut7・対象消失1→再取得cut、保存1／復元1。変更後のF9 frameで保存byteが正確に戻ることと、F10のWin32実入力経路を確認した。自動Win32 messageによる検証であり、人間のhardware Mouse試遊とは区別する。renderer374/374、presenter23/23、window handle9/9、Font229/229を回収し、通常readback／画像CPU転送0。固定更新の機能確認であり、実時間60FPSを認証しない。

## 画像と保存

同じ15runtime・Scene・light／exposure／色処理・固定dt／操作列・解像度、Historyなしで比較。Camera以外にmode別avatar表示と対象の移動・削除／再生成も変わる。両runtimeのnative1920×1080近景・遠景・短い回転移動を実閲覧し、CoreCLRのFPS／TPS／Top-downも確認した。

[近景](../artifacts/instant-game-camera-20261019/scene-coreclr-v2/gpu/near.png)では壁が背面にあるとCameraが3.13mに短縮され、avatarと箱の輪郭が見える。[中間の移動](../artifacts/instant-game-camera-20261019/scene-coreclr-v2/gpu/travel.png)は回転後の4.72m、[遠景](../artifacts/instant-game-camera-20261019/scene-coreclr-v2/gpu/far.png)は9.70mで全体と壁が見える。Top-downは真上から安定したnorthと平行投影、FPSは対象の頭位置でavatar非表示。低分割Capsule、輪郭alias、影なしの弱い接地・単純照明は残る。自然物／写実・海の画質は未受理のまま。

CPUのcamera／physics、windowのcamera／saved-camera／graph／physics／traceの計7組は両runtime間で全byte一致。12種類の実画面も今回の固定条件では全画素一致した。任意Target／任意操作のbit決定性は保証しない。再照合は`eng/record-camera-completion.ps1`。

## 途中の失敗と残り

CPU v1のSceneGraphの不存在`Add`呼出を`Create`へ修正。window v1のUiLayoutFrame.Draw引数不足とSceneGraphの不存在ToBytesを修正し、実APIの`UiInteraction`／`ToJson`へ接続した。失敗製品とログは保持。CPU v2は同58条件passedだが統一reportがなく、最終v3で再現可能なwrapperと製品記録へ揃えた。

新APIのSDK profile／template追加は未実施。身体移動・jump／slope／stepは既存Controllerからのpose接続とP1-31へ残し、Web Host・初期重なりからの脱出探索・view frustum全体の衝突・遮蔽解除damping・完全game checkpointは対象外。次はG4のTween／Curve／Easing（P0-16）、Sprite／2D／Tilemapへ順次進む。
