# 符号付き地形の共有Data atlas reader v1

`WorldTerrainHeightAuthoring.BindAtlas(shader, source, atlas, x, y, bindingName)`は、既存のimmutable `WorldTerrainHeight`を共有RGBA8 Data Textureの一部へ接続する。`source`のCPU高さ・domain・Bounds・WTH1保存契約を保持する。旧`Bind`は旧5 Native・式・IR生成経路を維持する。

## 登録時の検査

`source`は従来どおり各軸2〜129 knots。`(x,y)`はlevel 0の整数texel originで、全knot blockがatlasの範囲内に収まる必要がある。Data以外は`WORLD_TERRAIN_HEIGHT_ATLAS_FORMAT`、範囲違反は`WORLD_TERRAIN_HEIGHT_ATLAS_BOUNDS`。各rowの全RGBA bytesを`source.Texture.CopyMip(0)`とexact照合し、不一致は`WORLD_TERRAIN_HEIGHT_ATLAS_BYTES`で拒否する。色変換・float再量子化・近似一致は許可しない。検査を完了してからShaderへ資源を宣言する。

atlasはowned immutable `Texture2DAsset`。Nearestは任意の許可寸法、Linearは両軸が2の冪の寸法だけを許可する。それ以外は`WORLD_TERRAIN_HEIGHT_ATLAS_FILTER`。Clamp／Repeatと追加mipはassetの公開契約を保持し、このreaderは常に明示LOD 0を使う。

## exact knot sampling

公開bindingの`Atlas`、`AtlasSize`、`TexelOrigin`は採用したimmutable atlasと配置を示す。atlas専用Native `terrainHeightAtlasTapUv`は旧tap関数の代わりに宣言し、source domain内の整数cellを直接求め、`(cell + tapOffset + texelOrigin + .5) / atlasSize`の4点を読む。weights modeでは旧cell fractionの式を使う。atlasだけを読むShaderは従来と同じ5 Native、旧Bindとatlasを混在させる場合は6 Native。source textureのnormalized UVを逆変換しない。2冪atlasのLinearでは、整数と半整数の和・2冪による除算が正確なf32 texel中心を作り、packed float byteを隣接texelと混ぜない。Nearestでも中心からtexel境界まで余裕を保つ。

無効なworld位置のtexture座標はtile内の先頭中心へ退避する。その後の旧検査がNaNを返し、高さを暗黙に置換しない。4 knotのdecode・三角補間・数値covector gradient・境界のClamp／Rejectは[既存契約](coastal-runup-v1.md)と同じ。同builderの`Float3/WorldPosition`、Compute／Color／Material Fragment、所有検査も保持する。

同じatlas assetを他のconsumerと共有すれば、既存のexact asset hash共有でGraphのunique Textureを減らせる。Shaderのresource宣言数、Pass列、History、Native32／Resource8／Node4096、Graph96資源／48Pass、保存容量・Target能力の上限は変えない。BindAtlasは新しいShader schema／Capabilityを追加しない。

## 限定検証

`artifacts/forward-caustics/atlas-focused`は、3×3 signed terrainを8×8 Data Linear atlasの`(2,3)`へexactコピーし、旧BindとatlasのGPU Height／Gradientを同rendererで比較するfixture。domain外のClamp、境界knot、cell diagonal、CPU参照、JSON復元、誤bytes／Srgb／範囲／非2冪Linearの拒否、通常Draw readback 0、Device情報と資源回収を記録する。一般GPU・他Target・映像品質・性能の認証とは区別する。実行結果は親の検証記録へ保存する。
