# 公開 Directional Shadow v1

2026-10-04。Shadow Resource追加計画の第1段階。実行前の限定契約。

ゲーム側の`RenderAuthoringComposer.DirectionalShadow`で1つのSceneとDirectional Light IDに属するDepth producerを宣言し、`RenderShaderBuilder.Shadow`の型付きhandleを`MaterialLighting.Direct`または`Graph.ShadowVisibility`へ接続する。通常制作で固定Shader文字列やSample分岐を編集しない。

- 1 map、16〜2048角、finite/invertibleなorthographic row-vector VP、device depth `[0,1]`。VPのDepth gradientはLightへの方向の逆と一致する。Perspective/Cascade/Point/Spot Shadowは具体的に拒否する。
- producerは独立208B Frame UBO・Depth画像・Framebufferを所有する。全Sceneの`CastShadow=true` instanceを描き、legacy Camera Light VP、legacy ShadowEnabled、main Viewのvisible数には依存しない。
- Materialはset2 binding7の80B行列/ordinal Light index/bias/PCF/sizeとbinding8のscalar sampled depthを読む。新ABIは`engine-opaque-surface-shadow-v1`。影のない既存ABI、1040B Light UBO、sourceは保つ。
- Nearestまたは3×3 PCF。receiver UVは半開`[0,1)`、device depth `[0,1]`、receiver/tapがmap外ならlit=1。Depth bias 0〜1をreceiver depthから引く。対応LightのDirect radianceだけにvisibilityを掛け、他Light・IBL・Emissionに掛けない。
- Scene ID、producer所有、Light ID/Direction、binding型/Stage、World×新VPのfiniteを検査する。失敗候補は旧Renderer/Revisionを保持する。Shader内部の任意Native変形をCPUで完全証明する契約ではない。
- Library schema4へproducerの所有値とname→ID/hash参照を保存する。旧schema1〜3は保持。既存DPV3/DPV4のowned closureに入り、GPU Depth pixelsは保存せず復元後に再描画する。
- 通常Drawはreadbackしない。`InspectDirectionalShadows`でGPU producer/source/handle/caster数を確認し、明示`ReadDirectionalShadow`だけが完了Fence後にDepthを取得する。これはHistoryをadvanceしない。

主要確認はWindows CoreCLR/NativeAOTの公開組み立て、独立Depth/lighting/PCF参照、Caster変更、他Light/Emission、Camera外Caster、失敗保持、owned保存・別PID復元・正常回収。Console/SDKは保存したMaterial Libraryを使う主要操作で確認する。長期60FPS、一般Cascade/Point/Spot、他Target、正式保存点は本契約の受入対象外。
