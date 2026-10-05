# 公開C# Cascade Shadow v1

一般Color／数値Computeから同じMapを読む追加入口と、公開medium callbackによる影付きFogは[一般Shadow・Fog契約](render-generic-shadow-fog-v1.md)を参照する。以下のMaterial／Lighting契約と既存製品は維持する。

同じMap構成のProjection／split／sampling／選択Cameraは、[Shadow現在値更新](shadow-projection-values-v1.md)の明示setterと再Fitで更新できる。以下の候補交換はMap構成／Light direction等の変更に適用し、Camera移動に再Cookを要求しない。

2026-10-05。Cascade → Volume Fog → Scene反射Probe／GIの順で進めるユーザー依頼の第1段階。実装・確認結果は別の進捗に記録する。

`RenderAuthoringComposer.DirectionalCascades`は1つのScene／Directional Lightに属する1〜4個の独立Depth Mapを宣言する。各`RenderShadowCascade`はID・row-vector orthographic VP・解像度・Camera視線方向の距離Near／Far・device-depth bias・Nearest／3×3 PCFを持つ。Texture array／Atlasを前提にしない。全Mapは独立したFrame UBO、Descriptor、画像とFramebufferを所有し、異なる投影を1回のsubmissionで正しく使う。

選択ViewのEyeと前方軸を所有し、World位置から視線方向の距離を得る。Nearは0以上でsplitは連続、昇順。最終Farは影の最大距離であり、それより外はlit=1。隣接区間の短い方の長さ×`blendFraction`（0〜0.5）を全幅として、split前後の対称な領域で隣接Mapのvisibilityを線形補間する。作者はブレンド領域も覆う投影を宣言する。Camera／Light変更には明示再fit・候補適用を使い、変更を黙って旧投影へ代替しない。

単一producerの所有Dictionaryは維持する。Cascadeを宣言したShaderだけが新IR／ABIと384-byte metadata／固定4 sampled image slotを使う。実Mapが4未満のslotは最後の実Mapのdescriptorを参照する。旧1Mapのschema1／80-byte UBO／ABI／Shader source、影なしの経路は維持する。1〜4Mapはこの版の予算であり将来の設計上限ではない。

Material／Deferredの両方で`Shadow`から同じ型付きhandleを得る。`MaterialLighting.Direct`は対応するLightのDirect項だけを減衰し、別Light／IBL／Emissionは独立。`Graph.ShadowVisibility`を使った独自式も公開する。Cook・所有保存・Runtime復元・Graph／Inspectを同じ宣言につなげ、通常描画に画像readbackを追加しない。GPU Depth pixelsは保存せずcold再生成する。

確認は独立した投影Depthとvisibility／境界参照、Map行列とUBOの独立性、Camera外Caster／CastShadow、Map選択・非advance read、失敗候補保持、owned保存・別PID再生成、両Runtimeの正常回収を中心にする。既存Console／Reloadの保存経路へ新owned構成を通す。短い実Present・GPU時間と容量を記録するが長期60FPS／一般品質の認証とは分ける。Point／Spot／skin／透明／Virtual Shadow Map／他Targetは別工程。
