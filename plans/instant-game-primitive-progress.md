# 制作基盤G1 — Primitive Factoryと物理・ゲーム状態Binding

2026-10-19。[49カテゴリの実装目標](instant-game-capability-roadmap.md)P0-05／06を進める。公開契約は[Primitive Scene Binding](../spec/primitive-scene-binding-v1.md)、独立例は[PrimitiveSceneStarter](../examples/PrimitiveSceneStarter/README.md)。

## 実装

`Engine.Assets.PrimitiveFactory`へBox／Sphere／Capsule／Planeを追加。fixed寸法・外向きMesh・Normal／UV・所有／hashを共通化し、既存ForwardGeometryは維持する。

上位`Engine.Gameplay.Scene`から、同じraw寸法で既存Colliderを生成し、同じUUIDのECSと描画へ接続する。`MutableRigidSession.CreateWithInitialEntities`で、tick0から任意Component・名前・前方／循環参照・非物理Entityを設定できる。従来constructorとSnapshot形式は変更しない。

物理→描画の明示同期は、削除・Restore・共有Geometry・所有資源解放を扱う。旧Source・Sceneの不正更新時保持は既存のtransactionとvalidationを使う。Solver・ECS・保存機構の再実装はしない。

## 検証

最終Source／runtimeとrunを[completion receipt](../artifacts/instant-game-g1-20261019/primitive-completion.json)へ固定した。

|run|結果|
|---|---|
|[primitive-check-v3](../artifacts/instant-game-g1-20261019/primitive-check-v3/report.json)|Windows CoreCLR 53条件passed、10 project閉包Build143.98秒、警告0error0|
|[primitive-native-v1](../artifacts/instant-game-g1-20261019/primitive-native-v1/report.json)|同じ最終SourceでNativeAOTをpublish、実native exeで53条件passed、警告／errorなし|
|[primitive-gpu-v1](../artifacts/instant-game-g1-20261019/primitive-gpu-v1/capture/gpu.json)|エンジンProjectReferenceなしの独立DLL例、GPU31Capture、native97/97回収・終了allocation0|

53条件は全4形状と直線長0 Capsuleの外向き非退化三角形・単位Normal／UV・所有・固定寸法・解析面・異常細分数、回転行列の転置・有限Planeのcorner一致、循環Entity参照・予約Component拒否・入力World保持・異なる初期lineageのRestore拒否を含む。既存CreateEntitiesのprefix参照規則は維持し、新しいCreateEntityGraphだけを完全なgraphの生成境界とする。

400tickの落下／静止、描画Worldと物理姿勢の一致、12tick保存Replayの完全byte一致、Entity削除／Restoreのdraw解除／再生成、形状変更の同期拒否と旧描画／Revision保持、共有Geometry・Disposeを確認した。

GPUはnative 256×256、Historyなし・shadow無効。tick400の同じSession hash／Source／9 DLL／照明／露出で[近景](../artifacts/instant-game-g1-20261019/primitive-gpu-v1/capture/near.png)・[遠景](../artifacts/instant-game-g1-20261019/primitive-gpu-v1/capture/far.png)・[Capsule近接](../artifacts/instant-game-g1-20261019/primitive-gpu-v1/capture/capsule-close.png)とCamera移動12枚を取得した。近26,079／遠4,658pixelにObject IDを確認。さらにtick0へRestoreして16枚の落下を実描画した。15枚の固定状態viewではCameraだけが変わり、GPU例の9 DLLはCPU最終製品と全hash一致、Vulkanは既存runtime-v3と一致する。

観察した範囲では、球とCapsuleの滑らかなNormal、Boxの面分け、近遠での形状維持、空中から床への落下を確認した。Capsule近接の輪郭には有限細分のfacet、画面には256pのaliasが見える。校正用Primitiveの機能確認で、自然物／写実画質・1080p・60FPS・NativeAOT GPU・Webの認証ではない。接触Shadowもこの例では確認していない。

途中のprimitive-check-v1はtestのreflection JSONがAOT診断でBuild拒否、v2は既存CreateEntitiesのprefix参照規則により循環初期参照を拒否した。v3で明示的な完全graph APIとAOT-safe出力へ修正。失敗原本は保持した。Native工具は既知のILLink子process制約を避け、承認済みsandbox外の限定検証で実行した。

## 残る範囲

任意glTF MeshのCollider、階層Prefab＋物理の統一Instantiate／保存、形状編集後の自動再Binding、large-scale Scene factory、SDK同梱、Webは未完。P0-05全体やG1／49カテゴリを完了扱いにしない。一般材質／samplerとSDK接続へ順次進む。
