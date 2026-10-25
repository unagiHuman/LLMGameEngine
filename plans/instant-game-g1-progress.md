# ポン出し制作基盤G1 — 階層・Prefab・GLB

続編：[GLB／glTF・PNG／JPEG・Render Binding](instant-game-gltf-progress.md)を実装した。以下は先行する階層／Prefabの製品と確認範囲として保持する。

2026-10-18。ユーザーの[49カテゴリの実装目標](instant-game-capability-roadmap.md)に従い着手。最初の単位はScene GraphとPrefab制作データ。契約は[公開API・保存・所有](../spec/scene-graph-prefab-v1.md)。

## 実装

- `Engine.Gameplay.SceneGraph`：親子のLocal／World、Attach／Detach、World保持／Local保持、循環拒否、子孫更新、原子的な一括追加、失敗時の旧状態保持。
- `SceneComponent`：任意のversion付きJSON制作データ、型付きcodec入口、明示Object参照。
- `ScenePrefabAsset`：子孫capture、複製ごとのID／参照map、独立したtransform、template保持。
- schema1の明示JSON保存復元。既存固定ゲーム／Simulationの保存形式は変更なし。
- `Engine.Simulation.EcsPrefab`／`EcsWorld.DefinePrefab`／`CapturePrefab`／`InstantiatePrefab`：登録済みの任意ECS Componentとself／前方／相互Entity参照を一括生成。私有candidateの全検査後に採用し、既存CreateEntitiesのprefix境界は維持。
- `ECSPRF01`の別Asset保存形式。既存entity／value codecを再利用し、生成した実行Componentは通常のECS World保存で再開する。
- [独立DLL使用例](../examples/ScenePrefabStarter/README.md)：エンジンのProjectReference／固定ゲーム継承なし。二つの階層Prefab、二つのECS actor、四つのrender instanceを公開APIで構成し、保存・再開・Render Scene Document出力まで実行するCPU例。

## 検証と未確認

最終Windows CoreCLR／Releaseの[check-v7](../artifacts/instant-game-g1-20261018/check-v7/report.json)は**64条件passed、Build 50.94秒、警告0・error0**。親の非等方scale／回転／shearを含むWorld保持、4096段、循環・不正参照・容量／再入の拒否と旧状態保持、component参照の複製、canonical JSON、ECS相互参照・独立値・保存byte一致・失敗時の全ECS保存保持を確認した。GPU処理・描画量を変更せず、既存公開RenderSceneBuilderへWorldを渡すCPU接続を確認。

最終製品を参照した独立例は[starter-v2](../artifacts/instant-game-g1-20261018/starter-v2/run.log)。5つのエンジンDLLだけをReferenceし、公開APIから階層・ECS・描画データを構成した。`state/hierarchy.json`、`ecs-prefab.bin`、`world.bin`、`render-scene.json`を保存する。これは任意ゲームHostやGPU表示の完成ではない。

初回restoreは私有NuGet cache環境未指定で失敗し、既存build方針と同じworkspace cacheへ修正した。初期の検証例で存在しない`Export`を参照したcompile失敗も修正済み。通常lockへ生じたrestore由来の差分だけを元byteへ戻し、最終検証は既存development-coreclrのlockと新テストの同profile lockを`--locked-mode`で使用した。失敗logは上書きせず同artifact rootへ保持。

P0-02は主要経路確認済み。P0-03は階層制作データと任意ECS実行Componentの両Prefabを実装・確認したが、両者を一体配置する自動Binding・配布SDKへの同梱は残る。GLB取込・Texture・Colliderの自動関連付けも後続。GPU表示・Web・NativeAOT・配布SDKの成功は未宣言。既存の未コミット変更があるcheckoutで対象project閉包をBuildした結果であり、無関係な描画・物理変更の受入にはしない。

次はP0-01／04のGLB／glTF・画像Cookと、P0-05の共通Binding。階層は本APIを再利用し、既存GltfImporterやForwardGltfMaterialの古い契約を黙って変更しない。その他のカテゴリやPrefab全体を今回の64条件で完了扱いにしない。
