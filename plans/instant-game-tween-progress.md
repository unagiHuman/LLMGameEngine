# G4 — Tween／Animation Curve／Easing

2026-10-19。P0-16をWindowsの限定対応へ進めた。公開API・独立DLL例・CoreCLR／NativeAOTのCPU各63条件と実window各140Presentを確認。49カテゴリの実装目標は継続する。

## 実装

`Engine.Gameplay.Scene`へ`TweenPlayer`／`TweenSettings`／`TweenFrame`、`ScalarAnimationCurve`／`ScalarCurveKey`、`TweenEasing`／`TweenInterpolation`／`TweenTransform`を追加。[公開契約](../spec/tween-curve-v1.md)。

- 33種のEasingと意図したovershoot、コピー所有する最大1024keyのStep／Linear／CubicHermite Curve。tangentを値／秒としてsampleし、端の時刻をclampする。
- 明示dtのDelay／再生／Pause／Cancel／Restart／Seek、有限／無限LoopとPingPong／Reverse、飛び越したcycle数と一度のcompletion通知。
- float／Vector2〜4と短いQuaternion Slerp、TRSと実SceneGraphのlocal／world適用。shearのsilent除去を拒否し、軸ごとの再構成比較を行う。
- 固定84byteの`TWEEN001`、設定signature／hash／終端状態検査、途中保存からの再生継続。不正入力／復元は旧stateを保つ。

既存のGPU Particle用4点Curveは、その契約と依存先を維持。今回のGameplay APIはVulkanへ依存しない。Clockとsampleした値を公開し、任意setterのglobal managerや新しいSimulation solverを追加しない。

[TweenSceneStarter](../examples/TweenSceneStarter/README.md)は3Compile／0ProjectReference／11engine assemblyの独立例。青Boxの移動・回転・scale、緑の棒の回転、橙の球のHermite高さ、数値HUDとバーを同じclockから更新する。マウス自由Cameraと日本語UIは前工程を利用する。

## 製品と直接検証

`artifacts/instant-game-tween-20261019/runtime-v2`の15DLLが対象。前工程Camera runtime-v1からScene1DLLだけ限定Build2回、6.63／6.21秒・各警告0error0。他14DLLは同byte。v2は巨大な別axisのscaleによって小axisのshearを許容しないよう、matrix再構成比較をrowごとの相対誤差へ修正した最終製品。

|検証|最終run|結果|
|---|---|---|
|CoreCLR CPU|`cpu-coreclr-v1`|63条件・1Compile／0ProjectReference／9assembly|
|NativeAOT CPU|`cpu-native-v1`|同63条件・ILC／exe実行|
|CoreCLR実window|`scene-coreclr-v2`|140Present・3Compile／0ProjectReference|
|NativeAOT実window|`scene-native-v2`|同140Present・ILC／exe実行|
|旧compiled Camera|`legacy-camera-v1`|新15DLLでCamera／Lens／実sphere query等58条件passed|
|再照合|`completion.json`|15製品・14code file・保存／記録7組・24実PNGの所在|

CPUは全Easingの有限sample／厳密な端／In-Out鏡映、Curveの所有・不等時刻／秒tangent／step境界、float中間overflow、時間／key／設定上限、Delay境界、PingPongの連続値、複数cycleを跨ぐdt、停止・Cancel・Seek・Reverse、保存／破損／設定差／別thread拒否、同dtでの継続、Quaternionの符号等価・TRS・親付きlocal／worldと失敗時のGraph保持を確認した。

各実windowはPause1／Play2／Restart1／Cancel1／Seek1／Save1／Load1、自然な終端到達の通知1。保存後に別時刻へ移り、F9のframeでは保存clockとSceneGraphがexactに戻ることを検査した。旧経路を通るF10実入力も確認。cycle通知はhost全体で5（Restart／途中復元による再通過を含む）。自動Win32 messageによる操作であり、人間のhardware試遊とは区別する。

renderer942/942、presenter23/23、window handle9/9、Font816/816を回収。通常readback／画像CPU転送0。描画backend／passは変更せず、対象の既存instance transformとUIを更新する例である。GPU時間・長期安定60FPS・大規模Tween負荷は計測していない。

## 近景・遠景と保存

同じ15runtime・Scene／light・露出／色処理・固定dt／操作列・1920×1080、Historyなし。両runtimeのnative等倍[近景](../artifacts/instant-game-tween-20261019/scene-coreclr-v2/gpu/near.png)・[短い視点移動](../artifacts/instant-game-tween-20261019/scene-coreclr-v2/gpu/travel.png)・[遠景](../artifacts/instant-game-tween-20261019/scene-coreclr-v2/gpu/far.png)を実閲覧した。Camera以外にもTween時刻が進み、形状と位置が変わる条件である。停止・Seek・保存・復元・取消・終了を含む12種類を各runtimeで保存した。

近景ではTRSで伸びたBoxと球の輪郭、移動・遠景では3object全体と回転／上下動を確認。初回v1はwindowのaspectを投影へ反映しておらず球が横長に見え、中間移動では対象を見失った。最終v2は既存CameraLensへ現在のaspectを明示し、移動時の構図を中心へ戻した。入力の開始座標を疑ったが、GameWindowはbutton-downで既に設定しているため変更していない。v1の機能成功と画面の不備を分け、原本を保持した。

CPUのtween／graph、実windowのtween／saved-tween／graph／saved-graph／traceの計7組は、両runtime間で全byte一致。windowの同runtime内でも保存／復元frameのclockとGraph一致をassertしている。画像全画素の比較は今回の通常確認へ追加せず、実閲覧と保存データの直接比較を行った。単純照明・影なしの弱い接触・球輪郭のaliasは残り、自然物／写実の画質は未受理。

## 残る範囲と次工程

Clockはpresentationの浮動小数点state。Curve／endpoint／target定義、SceneGraph、Physics／Logic／Camera／UI／Audioの完全game checkpointと跨owner atomic commitを含めない。保存する作者定義と更新順はゲームが保持する。Sequence／Timeline・多track blend・Editor Curve UI、authoritative physics motion、全Targetのbit決定性は後続範囲。

新APIの配布SDK templateへの追加は未実施。次はG4のSprite／Atlas／2D Camera（P0-17）とFlipbook／Tilemap／2D Physicsを、既存Rendering／Asset／Query基盤と照合して順次実装する。G4を終えた段階でCamera／Tween等のSDK接続をまとめる。
