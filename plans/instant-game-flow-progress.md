# 共通Scene Flowと明示checkpoint

2026-10-19。P0-15をWindowsの限定対応へ進めた。公開API・独立DLLゲーム・CoreCLR／NativeAOTのCPU各53条件と実window各60Presentを確認した。49カテゴリの実装目標は継続中。

## 実装

`Engine.Gameplay.Scene`へ`GameplaySceneFlow<T>`／`GameplaySceneDefinition<T>`／`IGameplayScene`を追加。[公開契約](../spec/gameplay-scene-flow-v1.md)を参照する。

- Title→Play→Pause→Resume、Play→GameOver→Retry、任意登録sceneへのSwitch、初期sceneのTitleへ戻る操作。
- sceneのfactory／保存からのfactory／候補検証と所有権。隔離した候補の成功後に公開し、旧ownerを一度Dispose。失敗時には現在sceneを保持。旧ownerの解放例外は受理済み切替を巻き戻さず診断へ残す。
- phase・key・registry契約は既存Logicの一actor／component。既存のECS保存と入力transactionを再利用し、上限を拡張しない。
- FlowのLogicとsceneが明示するpayloadを`GSCENE01`へ包み、hash／長さ／registryを検査。Restore成功時だけsceneとmetadataを交換。保存に巻き戻されないActivationで入力やbindingの寿命を区別。
- Play以外ではゲームupdate callbackを呼ばず、実物理とTimerを停止。UI／worldのpointer captureとActionのcancelはwindow側から接続。

`SceneFlowStarter`は青いSphereと赤いBoxの異なるgeometry／physics／Logicを実際に交換する。旧sceneを描画したままenumだけ切り替える構成ではない。3game source／0ProjectReference／11engine DLLの独立ゲーム。Timer／Scoreは前工程の共通Kitを利用する。通常の操作・起動は[README](../examples/SceneFlowStarter/README.md)。

## 製品と検証

`artifacts/instant-game-flow-20261019/runtime-v2`の15DLLが対象。前工程Kit runtime-v2からScene1DLLだけ変更し、他14DLLは同byte。限定Build2回、6.90／26.24秒・各警告0error0。実行tool出力から採ったbuild receiptとSource hashを保存し、コピー由来の旧build.logはbaseline-kit-build.logと明示した。

|検証|最終run|結果|
|---|---|---|
|CoreCLR CPU|`cpu-coreclr-v4`|53条件・2Compile／0ProjectReference・実owner5/5回収|
|NativeAOT CPU|`cpu-native-v2`|同53条件・実owner5/5回収|
|CoreCLR実window|`scene-coreclr-v4`|60Present・3Compile／0ProjectReference|
|NativeAOT実window|`scene-native-v1`|同60Present・ILC／exe実行|
|旧compiled consumer|`legacy-cpu-v1`|Gameplay Kit65＋Event67条件passed|
|最終照合|`completion.json`|15製品・11code file・7保存／trace組・8PNGの直接再照合|

CPUは不正遷移、登録数／key／version、Pause／GameOverでの更新抑制、Retryのfresh owner、未知scene失敗、保存契約差／破損／長さ、別thread／再入、候補validation／restore factoryの失敗、alias候補、解放例外と冪等終了を確認。実物理とLogicを途中で保存し、再開後の両owner・Flowの最終byte一致も検査した。

実windowはUI10操作・保存2／読込1、別sceneへの切替、意図した候補検証失敗1、GameOver1→Retry、初期Titleへの復帰、ボタンを押し続けたままsceneを切り替えて旧Upが発火しないことを確認。近景・短いcamera移動・遠景、Title／Pause／GameOver／Retryと失敗後の8PNGを残した。最終状態は両runtimeとも`red / Play / Score7 / Timer13 / Physics28 / Revision9 / Activation6`。

各windowはscene7/7、renderer666/666、presenter23/23、window handle9/9、Font619/619を回収。通常描画のreadback／画像CPU転送0。診断captureだけを別途使用する。固定の更新回数で機能を確認したもので、実時間の60FPSを認証しない。

## 保存と画面の照合

両runtime間で、CPUのcheckpoint／physics／Logicと、実windowのcheckpoint／final／result／traceの計7組が全byte一致した。CPUと実windowはregistry・操作条件が異なるため、相互の同byteは主張しない。

|組|byte|SHA256|
|---|---|---|
|CPU checkpoint|7,226|`9c4c1d7d9bbc65cef7d913ec271d926439684eff57c71e765d55db84eb6b4d4d`|
|CPU physics|3,799|`fb3fd035768a8aa22fc3659acf0967943c8e3d8f92848c5eff795ecd4bfc272e`|
|CPU Logic|2,529|`7c74973a417caf141ffd9effe65f6978d9e78b1640193f868c4bd492d18eef96`|
|window final|7,225|`ab1cf3a472b54ef52711003d0e9515aa2b888b65a9517f2dbf2e39c824227982`|

両runtimeのnative1920×1080近景・移動・遠景を実閲覧した。同じSource／15runtime・scene／照明・色処理・self-test clock／dt・解像度、Historyなし。camera以外にもsceneのTickが進む条件である。PNGの元RGBAも比較し、Title3pixel／最大73階調、Pause2pixel／最大1、移動1pixel／最大26、他5枚は同画素。差はobjectの範囲にあり、黒背景・UI境界の差は観察されなかった。最初の近景でUIに隠れていたobjectを最終v4では中央へ移し、近遠とも全形状を確認した。低い面の照明と影が簡略な検証sceneであり、自然な接触・写実・海の画質は未受理のまま。

## 残る範囲と次工程

保存対象はsceneが明示したownerだけ。今回の例は物理＋Logicをまとめて検証して公開するが、Camera／UI focus／pointer／音声の完全保存や、ゲーム更新そのものの跨owner atomic commitは対象外。Flow自体はwindow非依存だが、Web hostでの動作確認はまだ行っていない。非同期読込・loading UI・scene間の永続所持品などは後続のhost／inventory等と接続する。

前工程のEvent／Gameplay Kitと今回のScene Flowは、まだ既存の音声SDKへ追加していない。次はG3の公開APIと実行例をSDKへ接続し、Source不要の生成／build／実行を確認してからG4のCamera／Tween／2Dへ進む。

途中のCPU v1の例側import不足、CPU v2の契約差例外codeの公開正規化、window v3のUI操作数assert（実10に対し旧11）と近景のUI遮蔽を修正した。失敗記録と途中製品は保持し、最終結果を付け替えない。最終記録の再照合は`eng/record-flow-completion.ps1`を使用する。
