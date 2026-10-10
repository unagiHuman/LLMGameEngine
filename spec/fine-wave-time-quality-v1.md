# 細波の位相・footprint・露光と反射分散 v1

Tidal Coveの公開C#制作recipe。実装は[FineWaveRecipe.cs](../assets/showcase/tidal-cove/FineWaveRecipe.cs)と[Pipeline.cs](../assets/showcase/tidal-cove/Pipeline.cs)の細波関数で、一般Shader／Pass／Resourceの上に組み立てる。エンジンの固定Passや特別なBackendを追加しない。Source実装と、GPUの時系列画質・性能の確認は区別する。

## 明示preset

`TIDAL_FINE_WAVE_QUALITY`は`Legacy`／`Coherent`。null／空は`Coherent`、他の値は拒否する。環境値は候補の制作・受理・実行中に固定する。変更は候補全体の再Compile／検査／交換を要し、稼働Shaderの一部だけを変更しない。`Legacy`は従来の8波係数、位相式、footprint、反射roughnessを保持する。一般公開APIの既定値・default nullの任意featureを変更しない。

`Coherent`も8波と同一のCoast絶対clockを使う。波数の長さは約7.40〜103.76rad/m、方向は非整列で、独立した固定位相を持つ。等間隔周波数や同じ位相原点の目立つ繰り返しを減らす制作であり、有限sinの和を非周期noiseや海の統計的solverとみなさない。周波数はこの有限presetで重力／表面張力の深水分散式から求める。

## 同じ高さと微分

波の高さは`a sin(k·xz − ωt + φ)`。係数の`slope`から`a=slope/|k|`を求め、明示local footprint `f`で`exp(-.5 |k|² f²)`を掛ける。勾配は同じ高さの`a k cos(phase)`、Hessianは`−height k_i k_j`である。CPUの`EvaluateRippleSurface`、shading normal、屈折、causticsが同じ8波を参照する。微分中はfootprintを固定し、Camera filterの空間微分を水面形状へ混ぜない。caustic側の明示source footprintと画面側のpixel footprintは目的に合わせて異なる。

`Coherent`の露光は**presetとして宣言した1/60秒の対称box平均**。各係数へ`sin(ω exposure/2)/(ω exposure/2)`を一度だけ掛ける。現在のGPU時間・可変FPSから測ったshutterではない。位相は現在の絶対clockを中心に維持し、前frameの位相や乱数を用いない。高さ・勾配・Hessianが全て同じ露光済み係数を使い、追加のGPU trig、clock、Pass、History、owned textureを作らない。

height／slope／height rateの三角包絡と最短波長、露光、分散、footprint、roughness設定を`Module.cs`のSource inspectionへ公開する。これらは8解析波だけの宣言で、FFT／choppy／岸runupを合わせたGeometry全体の包絡ではない。

## 画素filterと反射

画面側は従来の距離・View texel・grazing cosineからlocal footprintを求め、`Coherent`ではscale1.35、cosine下限.08、6mmの二乗和による最小filterを明示する。Eyeと評価点が一致してもcosine計算の分母を保護する。これはbounded appearance filterであり、実Cameraの完全な投影Jacobianではない。

失われた勾配分散は`Σ .5 (rawSlope² − exposureSlope² exp(-|k|² f²))`。空間filterだけでなく、宣言露光が除いた分散も反射へ戻す。距離に応じたbase roughness .10→.165、分散係数.55、同Sourceの有限太陽角を使い、既存の反射／Sun glintの同じroughnessへ接続する。GGXの無限裾の厳密な二次moment、完全なspecularエネルギー保存、一般anisotropic filterとは区別する。

全画面のTemporal閾値、HistoryWeight、4History、24Passは変更しない。水専用reactiveを追加するためにoptical SignalをTemporalまで延命すると既存Motion alias・VRAMへ影響するため、本工程では行わない。細波の入力安定化による移動ちらつき・残像の改善は、静止／時間更新／移動Cameraの実GPU動画で評価する。新しいfilterの存在だけで改善を認証しない。

## 確認と限界

[限定CPU／IR fixture](../artifacts/fine-wave-time-quality/cpu-focused/README.md)は独立height有限差分、時間rateと包絡、Legacy CPU一致、分散とroughness、完全IRの生成／保存復元・Native32／node4096を確認する入口。Build・GPU実行は親工程が逐次行い、結果とSource／Productを進捗へ記録する。

8波だけでは方向や模様の反復を完全に除去できない。wave.wの再配分、露光、footprintは近景の鋭さも変える。moving first-person品質、screen SSRのdonor切替・一般Temporal、caustic sourceの実choppy／岸変形一致、全時刻splat包絡、参照動画品質、60FPS、Native／SDK／他Targetは別の確認を要する。
