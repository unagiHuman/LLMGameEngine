# 波頭透過光・水散乱・白波形状の公開C#契約

2026-10-10、10.87。Tidal CoveのB3として、波頭の透過光、水の散乱色、白波の初期立体形状と、海岸・海・空・太陽が同時に見える構図を制作する。[前工程](ocean-crest-lighting-v1.md)／[今回の進捗と実画面](../plans/ocean-water-lighting-progress.md)。

## 作者が組み立てる水の光

`WaterSurfaceAppearance.ScatteringRadiance`は同builderのworld位置、現在のshading normal、eyeから水面へ向かう単位incident方向を受け、Float3／LinearColorを返す。これは既存Beer-Lambert合成の散乱source radianceで、fallback／accepted両方の`ScatteringColour`だけを置き換える。エンジンは同じ光路の`1-exp(-extinction*path)`を適用する。作者はそれを二度掛けない。

`TransmissionRadiance`は同じ引数を受け、追加の水光路radianceを返す。fallback／acceptedのconfidence合成後、Fresnelと泡の混合前へ加える。作者の値へエンジンが`(1-Fresnel)`と`(1-foamCoverage)`を一度ずつ掛ける。反射radiance、accepted RGB、光路長、foam mass、coverageを置き換える入口ではない。

```csharp
var appearance = new WaterSurfaceAppearance
{
    ScatteringRadiance = (b, world, normal, incident) =>
        b.Graph.Constant(new Vector3(.01f, .12f, .18f), ShaderSemantic.LinearColor),
    TransmissionRadiance = (b, world, normal, incident) =>
        b.Graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor)
};
```

両callbackはnullable。未設定の既存graph／生成Source／WithOptions parameterを維持する。新しい入口を設定した場合も従来のScatteringColour／FoamColour handleは残るが、対応callbackが優先する。独自Light・Shadow・Uniform・Resourceは標準C#で明示する。特定の海Sample、太陽、色、Pass列をエンジン内へ固定しない。

返す各RGBは有限の0〜65536、same-owner／LinearColor。coverage0、clear、構造診断でもeager検査を残す。clampや暗黙fallbackで不正候補を受理しない。新入口の選択時だけfoam／scatter／transmissionを一つのNative guardで検査し、使用されない旧waterOpticalColourを省く。既存foam-onlyのgraphとguardは維持する。新Pass／Resource／History／schema、予算上限の変更は不要。

## Tidal Coveの照明近似

`-WaterLighting Auto|Legacy|SunSky`。AutoはReference SurfaceでSunSky、その他はLegacy。Underwaterの明示SunSkyは拒否する。

同じSceneの太陽照度、geometry Shadow、Bake済みSkyを使う。RGB extinctionは従来の`(.28,.07,.018)`／m、散乱albedoは`(.025,.18,.28)`、phase anisotropyは`.35`。Henyey-Greenstein単散乱近似のcosineは`dot(incident,sunDirection)`。Skyの上半球寄与は同じdiffuseCubeの+Y sampleから`.48`の明示gainで近似する。環境に二度πを適用しない。

波頭のlocal slab厚さは`.065〜.65m`。現在world高さ、水深、normal tiltで連続的に重みを作り、太陽／視線cosineに`.22`の有限下限、光路に`3m`上限を置く。波頭は同じ水のextinctionへ中立な気泡散乱`.9/m`を加え、RGB extinctionとscattering albedoをそれぞれ`waterExtinction+bubble`、`(waterExtinction*waterAlbedo+bubble)/(waterExtinction+bubble)`とする。入口のRGB減衰と視線上の単散乱量を組み立て、同じcrest重みでbulkの太陽散乱を減らす。

これは作者が宣言した波頭厚さと気泡の近似であり、泡Historyから測った気泡濃度ではない。波面裏側との交差、折り返すcrest、内部のShadow、多重散乱や水全体のenergy保存を解いていない。水面下のbulk光路自体は従来extinctionを保つため、連続した実体積の輸送解ではない。参照映像に必要な強い逆光・microbubble品質は実画面から評価する。

## 白波の実形状

Reference Spectralの瞬間的な泡出生supportから、既存の水Meshへ最大`.08m`を加える。水深`.08〜.28m`でC1 weightを増やし、8cm以下の薄いFilmでは高さ・導関数とも0にする。Film後、Geometry細波前の処理で、C1 weightのheight／ground偏微分からworld勾配と固定world rateも更新する。Geometry Boundsも同量広げる。

同じsupportは既存crest泡源へunionし、Geometryが厚くなる場所で泡が生まれる。現在の保持頂点を読む集光と、前成功頂点を使うMotionが変更形状を参照する。Contact／flowとFilm metadataは未持上げの水面を維持し、aged foamのHistory輸送は変更しない。これは瞬間的な白波shellの初期形状で、泡尾部の体積、気泡simulation、離れたspray、砕波fluidやoverturningではない。

## 構図

`-View CoastSun -LightingPreset CoastalDay -ReferenceView Scene`。Cameraはeye`(-2,3.2,8)`、yaw`-.15`、pitch`-.07`、縦FOV76度。太陽高度28度のblue昼間設定で、太陽・Sky・直接光・環境Bake・雲・Shadowを一緒に作る。既存ClearDay55度と高いRunup視点は別に保持する。

CPUのfrustum内配置と、雲を含む実画面の太陽可視性を分けて記録する。実表示はproducer1920×1080と共有SwapchainのPresentを区別する。24作者Pass／4History、Native32／nodes4096／resources8と既存保存上限を維持する。安定60、参照品質、全root／SDK／NativeAOT／他Targetはこの制作の自動的な完成条件にしない。

低いSunと白波の傾きに対して、CoastalDayのforward集光はsource→receiverのL∞ residual6.8〜7.8cellでmassをC1 fadeし、7.8cell外をdepositしない。8cellの既存gather上限と元座標のeager finite検査は維持する。保持したrayの投影先をclampせず、他の照明presetの政策は変更しない。これは有限のsource domainで、除外した光束を保存・再配置しない。集光応答はdensity−1を使うため暗くなる領域を画質評価に残す。Nearの別tile政策はこのCoastalDay coarse経路の認証へ含めない。

設計の参考は[UE Single Layer Waterの光学構成](https://dev.epicgames.com/documentation/unreal-engine/single-layer-water-shading-model-in-unreal-engine?lang=en-US)と[NVIDIAのGeometryを使う水表現](https://developer.nvidia.com/gpugems/gpugems2/part-ii-shading-lighting-and-shadows/chapter-18-using-vertex-texture-displacement)。本実装のlocal slab・shellと、その製品の機能／品質を同一とは扱わない。
