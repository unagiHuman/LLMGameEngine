# 浅瀬の水底素材・共有制作 v1

2026-10-09。Clearwaterに向けた「前方投影caustics→屈折境界→水底素材」の素材工程。ゲーム側の公開`RenderSceneBuilder`、`ForwardMesh`、`MaterialProgramBinding`、型付きShaderとowned `Texture2DAsset`から構成する。エンジンの固定Pass列や特定SampleのBackend分岐を追加しない。

## 形状・配置の共有

`TidalCoveScene.SeabedStones`は47 pebble＋6 cobbleの53個を持つ読み取り専用集合で、各要素はimmutable `SeabedStone` recordである。`Id`、`Variant`、`MaterialId`、`Scale`、`Rotation`、`Position`、線形`BaseColor`、`Roughness`、派生した`World`を共有する。同じrecordからScene instanceを生成し、画面外の屈折lookupも同じGeometryとTransformへ接続する。集合を別の推定配置へ置き換えない。

47個の小石は7つの非整列gravel pocketへgolden-angleで配置する。半径の分布は小さい側へ寄せ、少数の大きな石を含める。高さは同じ`TerrainHeight`とScaleから決め、石の下半分を砂へ埋める。6 cobbleは大きさと形の比較対象として維持する。これは描画制作であり、土砂輸送、接触解決、Physics collisionではない。

3種類のrock Meshは既存の24 slice／12 ringを維持する。低周波の非対称な半径・傾きと交差方向の侵食でsilhouetteを変え、面積重みの頂点Normalを再計算する。各meshは266頂点・528三角形で、instance数、mesh数、頂点・index容量を増やさない。

## 素材と容量

Sand／Rock／Woodの各Albedo・Normal・Dataは64×64、7 mipのRGBA8を維持する。1枚のlogical pixelsは21,844bytes、9枚は196,596bytes。Plainの3枚の1×1中立Textureは別に12bytesである。Texture header、Cook metadata、実GPU allocationはこのlogical pixel量と別に検査する。Materialの既存3 Texture slotを維持し、新しいPass、History、Binding slotは追加しない。

Albedoは同じTextureの2尺度（1と1.613）を`.34`の重みで混ぜ、世界位置に依存する緩やかなUV warpを使う。単一tileのcadenceを減らすための有限な制作処理であり、数学的に完全な非周期textureや無限の細部を保証しない。追加Texture fetchはAlbedoの1回だけで、Normal／Dataは各1回を保つ。Normalは明示Fragment footprint／mipで抑制し、Sand強度`.14`、Rock`.40`とする。

砂は歪んだ砂紋、粒、少量の暗い鉱物粒を混ぜる。石は曲がった色層、鉱物vein、低周波cavityと異なる世界色相を重ねる。Data Rは粗さ差、Rock Gは弱いcavity色、Sand Bは以下の接触応答を運ぶ。材質全体のwetnessは既存のwet sand色／粗さへ接続したままとする。

## 接触応答

Sandの既存Data Bへ53石から作った滑らかなcontact fieldをbakeする。world XZの`[-8,2]×[-8,2]m`を64×64へ対応付け、Texture addressはClamp、外側の色重みは1である。Scale・yawを使う有限ellipseの弱いhaloを掛け合わせ、最小visibilityを`.58`へ制限する。Data自身もfootprintに応じたmipを使う。

これは砂と石の接触感を与える美術的なAlbedo項である。Scene Shadow、実Geometryへのcaustics、遮蔽の判定を置き換えない。光束保存や物理AOとは別の処理としてInspect／比較で扱う。

## 画面外lookupの素材対応

`TidalCoveAppearanceAssets.SampleGroundAlbedo(world, geometricNormal, kind, baseColor, wetness, lod=2)`はCPUの同素材参照を返す。公開`Texture2DAsset.Sample`で同じowned Albedo／Data、世界投影、2尺度と`.34`の混合、色層、contactと`.62`のwet darkeningを評価する。石はrecordのBaseColorを使い、砂は`TidalCoveScene.SandBaseColor`を使う。実GeometryのNormalとLightingはlookup callerが別に処理する。

このCPU呼出しは明示LODの参照であり、現在CameraのGPU derivativeを推測していない。LOD、geometryとnormal-map、粗さ、同SunのShadowや集光の適用範囲によって画面donorとlookupの差は残り得る。画面との対応を単に同じ色定数であることだけで完全一致扱いしない。

## 完成判断

静的制作の成立と、実GPUの色・時刻・移動Camera・性能・完全owned保存を別々に確認する。今回の素材Source変更そのものではGPU確認を実施していない。統合後の結果を専用進捗へ記録する。既存24Pass／4History、32 Native／4096 IR、数値資源256MiB、完全ownedの展開8MiB等を拡張しない。8MiBの既存容量残務、Clearwaterとの動画品質、安定60FPS、NativeAOT／SDK／他Targetは独立した未認証範囲である。
