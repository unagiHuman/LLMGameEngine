# G5 — Blend／Crossfade／Animation Event

2026-10-20。[Skeleton／CPU Skinning／Clip](instant-game-skeletal-progress.md)の続きとしてP1-24を限定実装した。[公開契約](../spec/gltf-animation-mixer-v1.md)、[独立DLL例](../examples/AnimationMixerStarter/README.md)。49カテゴリ全体・全G5の完了ではない。

`GltfSceneAsset.BlendAnimations` はローカルTranslation／ScaleのlinearとQuaternion Slerp、未指定channelのrest成分を使用し、非animated matrixのshearを維持する。`GltfAnimationMixer` は既存の2つのPlayer時計とowned instanceを使い、最大2voiceのCrossfade／Pause／速度／Seek／明示Applyを公開する。fadeの時間はhost dtで進め、Clip速度から独立する。切替中の新たな非zero fade／Seekは旧状態を保持して拒否し、明示cutは可能。

ゲームが宣言するmarkerを区間 `(previous,current]` で通知し、両voiceの発火時weight／Clip／cycle／reverse／name／整数payloadを渡す。Loop／PingPongの境界、有限終端・逆再生・複数cycleを扱う。通知上限超過は両時計とfade・前回event列を保持して拒否する。Seek／Restore等は通知を再生しない。これはpresentationのイベントであり、Simulationへの自動反映ではない。

`SKELM001` は単一voice329byte／fade中529byte。素材と設定／marker定義hash、既存の両200byte Player、fade時計・Pause・SHA256を保存する。旧`SKELP001`は変更していない。実例はF5／F9で切替途中を保存・復元し、イベントをHUDの件数／footstep数へ接続する。音声出力や全game状態のcheckpointではない。

## 製品と確認

最終runtimeは `artifacts/instant-game-animation-mixer-20261020/runtime-v2`。前回runtime-v4の15DLLからAssets／Sceneの2DLLだけを更新し、他13DLL・固定Shaderを再利用する。限定BuildはAssets5.98秒、Scene6.32／8.12秒、各警告0error0。新SDKは生成しておらず、G4 SDKに新APIが入ったとは扱わない。

|run|結果|
|---|---|
|cpu-coreclr-v2|49条件、2C#／0ProjectReference|
|cpu-native-v1|同じ49条件、NativeAOT実exe|
|window-coreclr-v1|3game C#／0ProjectReference、150Present|
|window-native-v1|同じ150Present、GPU timestamp記録付き|
|legacy-skeletal-v1|既存compiled Skeleton fixture49条件、新たなエンジンBuildなし|

ゲーム／fixtureのBuildも警告0error0。CPUでは解析的な45度回転とrest Translation、blendの端点、非animated shear保持、発火順／payload／weight、Loop／有限／reverse／PingPong、Pauseと速度0、fade中の保存復元とその後の継続、busy／破損／不正値／容量超過の全状態保持を確認した。公式Foxの3Clip取込と混合poseの描画契約も検査した。

Windowは両runtimeとも24Joint／3Clip、Crossfade3回・Pause／Play各1・Save／Load各1、11event／footstep8、137Pose／12Camera。保存frame15と復元frame23は同じposeと両時計、weight0.44444445で再開し、復元操作の通知は0。切替中の再切替と破損保存の2候補を拒否した。F10は実Window入力結線で確認。renderer1290/1290、presenter23/23、NT handle9/9、Font2509/2509を回収し、通常最終画像readback／CPU画像転送は0。CPU skinningのvertex uploadは別に発生する。

CPU2binary・Window4binary・event traceの7組がruntime間で全byte一致、全150frameの時計／fade／Pause列が一致した。presentationのPoseは最大3e-6の行列成分差を保持する。PNG12組のhashは7一致・5不一致で、今回は全画素の網羅比較は行っていない。保存形式の一致と画像の一致を混同しない。結果・製品／入力hash・差は `completion.json`。

## 近遠・Cameraと費用

実1920×1080の近110／移動118／遠128を保持。右dragとD移動を同Windowへ入力し、近遠の間もCameraを動かした。CoreCLRの3構図とNativeAOTの近景を直接閲覧し、関節の大きな変形破綻・mesh欠落は観察しなかった。同じSource／最終runtime・Scene・照明／色処理、外部Temporal Historyなし。再生は継続しており、左Survey時刻は近1.0333→移動1.3000→遠1.6333秒でCamera以外にも時刻差がある。

low-polyの公式素材を単純な床へ配置した機能例である。足の接地補正・Root Motion・接触影は未実装で、自然な歩行の接地品質や写実の受理ではない。海の泡の画質未受理も継承する。

NativeAOTの2体Pose更新CPU中央値0.9843ms、別区間のFrame準備＋Present2.2007ms、GPU peak allocation98,838,784byte。CoreCLRは7.4857／11.7277msだったが、別fixtureのNativeAOT Compileと並行したrunであり、runtime速度の公平な比較には使わない。

NativeAOTのGPU timestamp150frameからwarm20と以降の診断Capture10frameを除く120標本で、Forward pass中央値0.080896ms／最大0.110592ms。UI／shared copy／presenterを含まず、全GPU frameや60FPSの認証ではない。生記録は `gpu-profile-native-v1/`。

## 原本と次工程

公式[Fox](../assets/models/fox/README.md)は未改変162,852byte、SHA256 `d97044e701822bac5a62696459b27d7b375aada5de8574ed4362edbba94771f7`。モデルはPixelMannen／CC0、Rigging・Animationはtomkranis／CC BY4.0、glTF変換は@AsoboStudio／@scurest／CC BY4.0。配布元とライセンス原文を素材に同梱した。

初回CPU検査で、同時刻の次cycle始点が前cycle終点より先に通知される失敗を検出。sortへcycle順を加え、失敗原本 `cpu-coreclr-v1` と旧runtime-v1を残して修正版で両runtimeを再確認した。downloadの初回DNS失敗も実行結果へ残し、実ファイルの取得後に検査した。

次はP1-25のIdle／Walk／Attack等のAnimation State Machine、その後G5のSDK template統合。2voice中の非zero fade割込み、additive／mask、GPU Skinning、Root Motion／物理結合、Web・全game checkpoint等は[49カテゴリ](instant-game-capability-roadmap.md)で継続する。
