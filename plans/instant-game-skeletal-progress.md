# G5 — glTF Skeleton／CPU Skinning／Clip

2026-10-20。[49カテゴリ](instant-game-capability-roadmap.md)のG5初回として、P1-21のSkin／Joint取込、P1-22のCPU変形、P1-23のTRS Clip再生を公開APIと独立DLL例へ接続した。既存SceneGraph・glTF reader・Forward Mesh更新・Tween時計を再利用する。GPU Skinning・Crossfade／Animation Event・State Machineと新SDK接続は残る。全G5／全49カテゴリの完了ではない。

契約は [gltf-skeletal-animation-v1](../spec/gltf-skeletal-animation-v1.md)。従来の静的取込はSkin／Animationを拒否するdefaultを維持し、`GltfImportOptions.IncludeSkinsAndAnimations`で有効にする。32skin・各1〜32joint／4influence、64clip・各128channel／4096key・全65536key、既存64MiB cooked上限。IBM省略identity、unsigned joint／normalized weight、TRSのSTEP／LINEAR／CUBICSPLINEを扱う。複数influence set・morph・圧縮extensionは拒否する。

```csharp
var asset = GltfSceneImporter.ImportFile(modelPath,
    new GltfImportOptions(IncludeSkinsAndAnimations: true));
using var hero = GltfAnimatedInstance.Register(asset, builder, "hero");
var player = new GltfAnimationPlayer(asset, clipIndex: 0);
player.Advance(deltaSeconds);
player.Apply(hero);
byte[] saved = player.Save(); // SKELP001 / 200 byte
player.Restore(saved);
player.Apply(hero);
```

GltfSkinAsset／GltfAnimationClipはownedデータを公開し、SceneGraphからjoint worldを解決する。新しいspan版CpuSkinningは1jointも扱い、合成matrixのinverse transposeでNormalを作る。既存の旧SkinDefinition／SkinClip overloadと契約は変更していない。skinned mesh nodeのworldを二重適用せず、instance配置は共通rootへ適用する。変形geometryは個体ごとに専有する。

Pose・全geometry／transform更新を候補へstageし、全体が成功してから公開する。透視投影での有限性とNormalも公開前に確認する。失敗時はPoseとrenderer revisionを保持する。Physics／ECSへfloatのPoseを戻さない。playerの時計とrenderへのApplyは別ownerで、全game checkpointへ拡張しない。

## 実装・製品

最終runtimeは `artifacts/instant-game-skeletal-20261020/runtime-v4`。基準G4 SDKの15DLLからRendering／Assets／Sceneの3DLLだけを更新し、他12DLLは同byte。Vulkan DLL／固定ShaderはG4製品を再利用し、新しいshader／passは追加していない。

限定BuildはRendering9.27秒、Assets4.84／4.78／4.77秒、Scene5.71秒が警告0・error0。初回Assetsのreadonly Component列の型変換Compile失敗は修正し、ログを保持した。公開APIと検証入力のhash、最終CPU／Window／画像／GPU metadataは `completion.json`に記録する。

新APIは今回のruntime DLLに含む。前回のG4 SDKは変更していないため、その旧DLLへ新APIが入ったとは扱わない。G5のSDK template／source-free配布統合は後続とする。

## 数値・動作確認

|最終run|結果|
|---|---|
|cpu-coreclr-v5|49条件、2C#／0ProjectReference、警告0error0|
|cpu-native-v1|同じDLLの49条件、NativeAOT実exe、警告0error0|
|window-coreclr-v4|3game C#／0ProjectReference、120Present、警告0error0|
|window-native-v3|同じDLLの120Present、GPU timestamp metadata付き、警告0error0|
|legacy-static-v1|既存compiled AssetImport fixtureの44条件、エンジンBuildなし|

CPUは独立解析の2joint回転、1joint、非uniform ScaleのNormal、整数weight・省略IBM、Step／Cubic時間接線とQuaternion、データ所有、世代／失敗保持、Loop／Pause／Seek／速度・PingPong／逆再生・保存復元を確認した。後半vertexの失敗でも全destinationを維持する。不正Joint／channel重複／morph path／追加weight set／破損保存を拒否する。実CesiumManの取込と変形済みFrameも確認した。

Windowは公式CesiumManを2体独立再生する。19Joint／57channel、120Presentで94種Poseと12種Camera、Pause1／Play1／Seek1／速度変更3、Save1／Load1、破損保存と不正Poseの失敗保持2。各runtimeでrenderer1082/1082、presenter23/23、NT handle9/9、Font1713/1713を回収し、通常最終画像readback／CPU転送0。変形vertexのCPU→GPU転送は発生しており、画像転送0と区別する。

CPU保存4組は全byte一致。Windowの4player binaryも一致し、全120frameで時刻／再生状態のtrace列が一致する。Windowの3Pose JSONとPose hash付きtraceにはfloat差があり、これを同byteに書き換えていない。行列の差は `completion.json.poseMatrixDifferences` に成分数と最大絶対差を保持する。原因はruntime間の浮動小数評価差と推定し、Simulationの決定論とは分ける。

実GPUのinitial4frameとmotion15frameはCamera・照明・Scene配置を固定し、HUD外の人物領域x700〜1199／y300〜779を比較した。両runtimeとも23,479pixelが変化し、文字列だけが動いている確認にはしなかった。全11PNGのruntime間比較ではoverviewだけが同byte、他は2〜28pixel・最大73階調差を保持した。静止画像の全一致とは扱わない。

## 近遠・移動と費用

NativeAOTのnative1920×1080で近80／移動88／遠96frameを直接閲覧した。同じSource／最終15DLL・Scene・照明／露出／色処理、外部Temporal Historyなし。再生は継続するため、Camera以外にclip時刻も異なる。左は近1.823秒→移動0.090秒→遠0.357秒、右は1.233→1.367→1.500秒。左のloop折返しも含む。11Captureを全て `window-native-v3/gpu/` とCoreCLR側へ保持した。

近景の関節・表面textureがつながり、遠景と移動でもmesh欠落／大きな破綻は観察しなかった。近景では右個体の一部がHUDに隠れるが、左個体は頭から足までnative等倍で確認できる。単純な床と方向光の機能例であり、接触影・足の接地solver・自然な移動や写実品質の受理ではない。海の泡の画質未受理を継承する。

2体のPose sample／変形／公開を含むCPU中央値はCoreCLR2.5163ms／NativeAOT1.1264ms、別区間のFrame準備＋Presentは3.199／2.6164ms。HUD／input／capture等を含む全frame費用とは区別する。GPU peak allocationは98,970,432byte。

NativeAOTの既存timestampを120frame保存し、warm20と以降の診断Capture9frameを除いた91標本でForward pass中央値0.09728ms・最大0.11264ms。UI／shared copy／presenterはこのGPU区間に含まれない。短期の代表条件であり、60FPSや一般Skinned Mesh性能の認証ではない。生記録は `gpu-profile-native-v3/`。

## 原本・残務

`assets/models/cesium-man/CesiumMan.glb`は[公式配布元](https://github.com/KhronosGroup/glTF-Sample-Assets/tree/main/Models/CesiumMan)の未改変438,044byte。© 2017 Cesium、CC BY4.0とロゴのLegal Mark原文を[素材フォルダ](../assets/models/cesium-man/README.md)へ同梱した。SHA256は `b7001eaeea8254bd44773bcd247e78696d94169388fbb2a1800fc69434e777d9`。

初回のsandbox内downloadは名前解決で失敗し、通常ネットワークで公式GLBとライセンスを取得した。初回CPU fixtureはJsonArrayのgeneric AddでAOT analyzerが拒否し、JsonNode overloadへ修正した。CPU v3／v4は極端なPoseの公開前検査に不足があることを検出した。校正用orthographic Cameraからperspectiveの有限性検査へ修正し、v5で保持を確認した。途中の成功45条件・旧Window・失敗ログも保持する。最終sourceへ途中結果を付け替えない。

次はBlend／Crossfade・Animation Event、その後State MachineとSDK接続を進める。GPU Skinning、Root Motion／物理Controller、morph／追加influence set、Web、一般材質・自然な接地・性能認証は別工程として残す。

試遊scriptの初回追試は、background開始により前半のKeyが無視され、Pause／Save等が0で自己検査が失敗した。原本は `artifacts/skeletal-play/3756b34e63de40d3bbeb477bd5afc401`。自己検査開始前にOSのForeground／Focus取得と初期message排出を行い、Window.Focusedを確認する入口へ修正した。InputMapやEngineのfocus取消規則は変更していない。最終CoreCLR v4／NativeAOT v3と、試遊script自身のNativeAOT 120Presentがpassed。通常試遊は `eng/play-skeletal-scene.ps1` を使い、右drag／keyboard操作を行える。
