# 透明材質のcascade影受信 v1

2026-10-22。既存のcascade生成・選択・混合ShaderとShadow所有規則を、Deferred後のSortedAlphaLayerへ接続する。[実行記録](../plans/instant-game-alpha-cascades-progress.md)。

## 公開API

`BuildBoundStraightAlphaSurface` の作者指定LightingRadianceで、`g.ShadowCascades2D(name, filter)` を `g.DirectLighting` または `g.ShadowVisibility` へ渡す。同じProgram IDのMaterialProgramBinding.Shadowsに、planが宣言した同一のRenderDirectionalShadowを渡す。既存APIの1〜4段、明示projection・解像度・連続ViewDepth区間・BlendFraction・Nearest／Interpolatedを使う。今回の実行確認は1024／512／256の3段とInterpolated。

Fragment group2 binding7は384byteの既存cascade ABI。Nativeは4つの画像descriptorを持ち、使わないslotは最終mapを参照する。Webはbinding8の同じownerの2D arrayへlowerし、実map数と各mapの有効解像度を保持する。80byteの単一map uniformへの置換、型・Light ordinal・所有宣言の不一致は拒否する。owned Scene schema6／Web packet9／plan schema11は既存形式を使う。

## Cameraと更新

cascade選択は宣言が捕捉したCameraのViewDepthで行う。表示Cameraを独立して動かす場合は `ForwardScene.DirectionalShadowSelectionCamera` または `BuildFrame(..., directionalShadowSelectionCamera: ...)` へ選択Cameraを明示する。確認Sceneは固定した選択Cameraを使い、表示Cameraは右drag／WASD・近景／遠景／反転で自由に動かす。

選択Camera自体を動かす場合は既存のRefitと明示的な値更新または候補交換が必要。Webの自動Camera追従refit・毎frameのShadow値転送は今回追加していない。refitなしの選択Camera変更は、受理済みFrame・GPU画像・所有資源を保持して拒否する。

## 境界と所有

深度区間はhalf-openで最後のfar端点を含む。境界の総混合幅はBlendFraction×隣接区間の短い長さ。両projectionが混合帯を覆うことは作者の責任で、既存のRenderShadowCascadeFittingも利用できる。

opaque casterが生成するmapをopaque lightingと透明材質で共有する。透明材質はdepth／ObjectIdを書かず、AlphaBlend／AlphaAdditiveを維持する。透明物体自身のShadow生成、交差Mesh、Cube／屈折／OIT等は継続課題。

## 診断例

[SurfaceRecipe](../assets/showcase/scene-alpha-cascades/SurfaceRecipe.cs) と `eng/play-alpha-cascades.ps1` を使う。3つの透明面が別々の段を参照し、「透明面の位置」で赤い面を2つの境界中央へ移動できる。

実Chromeの小さなGPU試験では、診断専用に材質のShadow UBOの選択区間だけを一時変更し、隣接map各単独と境界中央の50%混合を比較する。projection・texture・opaque lightingを固定し、元の全byteを戻した後のHDR一致とGPU解放を確認する。この操作は製品の通常描画APIには追加しない。

2026-10-22追記：[カメラ追従cascade／Web Shadow値更新](shadow-follow-v1.md)を実装。従来の固定選択Cameraの例は引き続き利用でき、live値更新を明示したゲームでは表示Cameraへのrefitを使える。
