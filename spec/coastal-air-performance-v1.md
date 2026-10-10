# 沿岸Airの低解像度輸送・密度LUT再利用 v1

2026-10-09、10.69。既存[沿岸Air契約](coastal-air-v1.md)の表現を、ゲーム側の公開Shader／Pass／Resourceで軽量化する制作契約。実装は[AirRecipe.cs](../assets/showcase/tidal-cove/AirRecipe.cs)と[SkyCloudRecipe.cs](../assets/showcase/tidal-cove/SkyCloudRecipe.cs)。Windows CoreCLRの同Productで固定画面3品質とDirect／Halfの180frame・Camera179変更・4History保持・通常画像転送0・回収を確認した。実測・原本と画質／安定60の残務は[専用進捗](../plans/coastal-air-performance-progress.md)、Source／Product照合とrun索引は[completion.json](../artifacts/coastal-air-performance/completion.json)へ記録する。

2026-10-09の見た目調整では、近景の白い覆いを減らすためmarine mistを .0015/m と距離20〜60mの明示gateへ変更した。上記の180frame・性能比較と既存completionのSource照合は、この距離調整前の測定である。今回の画面確認と適用Sourceは専用進捗へ分けて記録し、旧性能値を再測定済みとして扱わない。

## 明示する品質と出力

[run.ps1](../assets/showcase/tidal-cove/run.ps1)の `-AirQuality Direct|Half|Quarter` を `TIDAL_AIR_QUALITY` へ渡す。既定はHalf、Quarterは明示選択。未知値は拒否する。`AirMode Off|Physical|Coastal` は従来の意味を保つ。

|品質|Air輸送|mist密度|1920×1080での評価extent|
|---|---|---|---|
|Direct|全解像度Color経路|高さの解析式＋距離gate|1920×1080|
|Half|1 ComputePair＋全解像度Color合成|immutable高さ密度LUT＋距離gate|960×540|
|Quarter|1 ComputePair＋全解像度Color合成|immutable高さ密度LUT＋距離gate|480×270|

低解像度extentは各axis `ceil(render / 2^level)`、Halfはlevel1、Quarterはlevel2。描画結果のextentは変えず、1920×1080のproducer出力を維持する。物理大気／mistの8step、最大180m／96m、同Sun／Shadow／上向きDiffuse Cube由来のambient近似も維持する。水中と影／水光学診断は従来の専用構成を使う。

## 同ViewのRGB輸送

`VolumeTransportAuthoring.Build` の `UseComputePair=true` を使い、一つのtyped Compute評価からRGB scattering＋device DepthとRGB transmissionを別々のRGBA32Fへ出力する。low UVを `RenderViewShader.TexelUv` で全解像度Depth texel中心へsnapし、その同じUV／Depthでrayを構成する。入力は変形した水面を含む最前面の `view.Depth`。水を除外した背景Layer DepthではAirを積分しない。

Depth1の物理大気はS0／T1とし、既存Skyへ重ねない。Coastalのmistはgeometryとclear Skyの両方へ適用する。旧経路の物理大気→mistという順序は次のserial合成で保つ。

```text
S = physical.S * mist.T + mist.S
T = physical.T * mist.T
output.rgb = input.rgb * T + S
output.a = input.a
```

RGB Tをscalarへ近似しない。Physicalモードはmistを含めない。反射／屈折の続く光路を新たに積分する構成ではなく、同時混合mediumの厳密輸送でもない。

## 近景を保つ沿岸haze

Coastalの追加mistは海抜0の最大extinction .0015/mとし、各積分midpointの `ShaderVolumeFogPoint.Distance` へ次のgateを掛ける。距離は `VolumeFogShader.Ray` の近クリップ面originからmidpointまでのworld距離であり、総ray長やdevice Depthではない。

```text
t = saturate((point.Distance - 20) / 40)
gate = t * t * (3 - 2 * t)
extinction = .0015 * heightDensity(worldY) * gate
```

20m以内のmist extinctionは0、20〜60mでsmoothstep相当の滑らかな増加、60m以遠は元の高さ密度の全量を使う。gateは散乱だけでなくextinctionに掛けるため、減衰と散乱が同じ密度を使う。Directの解析密度とHalf／QuarterのLUT密度は同じcallbackのgateを通り、8step・最大96m・同Sun／Shadow／ambientを維持する。標準の公開typed Shader演算で構成し、新しいNative関数・Pass・Resourceを追加しない。

これは近景を鮮明に保つための、カメラ相対の芸術的なhaze制作である。実空間で固定された湿気分布を厳密に再現するものではない。距離gateはmarine mistだけへ適用し、同Sourceの物理RGB大気、Sky／太陽光／IBLとその係数は変更しない。clear Skyへのmistも同じ高さと距離gateを通るため、高い空へ向くrayは高さの上限を抜け、低い水平rayに遠方の霞が残る。8stepの有限積分と低解像度復元による近似は残る。

## LUTと再利用の範囲

mistの高さ密度は `exp(-max(y,0)/5) * (1-smoothstep(8,14,y))` を0〜14mに256knotで保存する。256×1のRGBA8 Data textureのR/Gへunit密度を16bitとしてpackし、payloadは1024bytes。これはGPUのRG16形式を新設するものではない。RGBA8 sampleのR/Gから `(R*65280 + G*255)/65535` で復元し、extinction .0015/mと上記のmidpoint距離gateを掛ける。Data色空間、Linear filter、Clamp、明示mip0を使い、knotのtexel中心へ対応するUVを構成する。下端は最大密度、14m以上は0。量子化と高さ方向の線形補間による近似を含む。

高さのUVは `(.5+255*saturate(y/14))/256` とし、端点のknot中心を保つ。密度の解析式と補間・量子化の誤差は独立CPUで検査し、実GPU画像の画質と区別する。Directは従来の解析密度を使うため、このLUT近似を含まない。

LUTは高さだけを持つSource候補のimmutable Dataとして一度作成し、通常のtexture ownerがuploadする。GPU Compute cacheではなく、距離gate・View／Depth／Shadowを焼き込まない。gateは現在rayのmidpointごとに評価するため、Camera変更でLUTを再生成しない。密度式・係数・consumerの構造変更は完全Source候補で一緒に交換し、候補失敗時は既存の旧版保持へ接続する。

物理大気の `AtmosphereAerialReference` はPipelineのfieldへ保持し、同Sourceの既存17高度solar irradiance knotを再利用する。Camera変更でこのreferenceやSky／IBLを再作成しない。新しい球面透過率LUT・Sky View LUTへ置換して物理大気の近似を変更する工程は含まない。

S／Tの2 bufferはFrameTransient、ComputeはEveryFrame。現在frameのDepth／Shadowを読むため、それらの画面輸送を `WhenInputsChange` でcacheしない。immutable密度LUTと、従来のRetained cloud lighting LUTの再利用を区別する。

## 復元・Pass予算

既存 `VolumeTransportShader.Upsample` をRelativeDepthTolerance .025で使う。nearest4tapのbilinear weightから、exact Depth1／geometryの異なるclassと、相対ViewDepth差が許容値を超えるtapを除外して正規化する。finite／unit transmissionの検査を維持し、丸めに対するunit clampはfinite検査後に行う。一致tapがなければidentity S0／T1。薄い桟橋・岸の細部ではmistが欠けたり、Camera移動で対応tapが変わったりするため、動く画面での品質確認が必要。

Half／Quarterの通常海上構成は、既存Sky ColorをCloudの全解像度合成へ吸収する。Sky cube／表示Sun／Flareは同Sourceと同設定を使い、Sunのpixel chordは全解像度で従来式を維持する。Skyを置くのはclear背景だけで、opaque入力alphaを維持する。その後に従来のCloud S／T復元を行い、Cloudの密度・view step・half extent・lighting LUT／ambientは変えない。Direct／Off、水中、診断は旧Sky／Cloud経路を保つ。

この融合で1 Color Passを減らし、追加Air ComputePairの1Passと相殺する。既存24Pass／4History、Native／Resource／保存／容量上限を維持し、Historyを暗黙に削除しない。Airは水Colorの後、既存Temporal／Target Postの前に合成する。全解像度結果・容量・実GPU時間・Camera移動・通常画像転送・回収は専用進捗の実測で判定する。薄層の積分精度、時間品質、参照映像品質、安定60の完成は本契約だけで主張しない。

## 実merged Graphのimmutable metadata

Sourceの24Pass内でも、Deferredとgeneric Passを結合した実Graphへ同じ所有契約を適用する。96Resource／48GraphPass検査を維持し、候補が超過した場合は`GRAPH_BOUNDS`で拒否する。初回Halfは98Resource／45Passで実候補が失敗したため、同ownerの完全一致immutable sampler metadataだけを実NativeBufferとGraph resourceへまとめた。

共有の適格条件は、作者Uniform値／宣言、View入力、Depth input、HistoryClockがなく、全Shader resourceが完全にsample Bindingされ、各sampleが正の固定Width／Height・relative level0のstorage Bufferであること。Texture／Cube／Depth／Shadow／History／Color／Normal／Roughness／Motion等を含むBindingとrender-relative Bufferは対象外。形・filter・format・paddingを含む実payloadの全bytesを照合し、資源名の一致やhashだけで共有しない。

canonical IDはRenderer内で一つの実NativeBufferとGraph resourceを所有し、各Passは同じIDを参照する。数値producerの内容・依存・dispatchは統合せず、可変入力は従来どおりPassごとのbufferを持つ。owner間の共有を行わず、Disposeはcanonical bufferを一度回収する。比較用`ENGINE_RENDER_LEGACY_IMMUTABLE_SAMPLER_METADATA=1`は新owner構築時に旧割当てを選び、受理済みownerや保存bytesを変更しない。

これは一般Backendの資源管理で、FFT Sample名による分岐ではない。Shader ABI／IR／保存schema／effects／History、24 Color Pass／4History、32Native／4096node、96Resource／48GraphPass、256MiB数値Buffer／512KiB owned保存の既存上限を保つ。成功後の実Graph件数の直接採取は今回の証拠に含まないため、予測した93Resource／45Passを確定件数として示さない。

## 制作・探索と検証範囲

`IRenderLiveSourceInspection`は`airQuality`、`airDownsampleLevel`、密度LUTのextent／bit数、係数・step・距離、同View／近似範囲を返す。未指定の品質はHalf、非対応値は`TIDAL_AIR_QUALITY`で拒否し、Source候補は既存Compile／Dispose／交換契約へ接続する。最終inspection v4は3品質と既定のlevel0／1／2／1、非対応値の拒否、候補Disposeとhelper終了code0を確認した。Source inspectionはCPUの宣言検査で、Compose／Cook／Device／GPU描画の受入ではない。

再現には[evidence helper](../artifacts/coastal-air-performance/run-evidence.ps1)へ`ProductDirectory`、`ShaderDirectory`、Source snapshotを明示する。低解像度化の検証時Productは`artifacts/coastal-air-performance/live-v4`、Sampleは距離調整前の16file `source-final-v3`。Direct／Halfの同Product比較で性能差を判断し、旧Engineの履歴値とは分ける。AirのComputePair＋Color合成は同frameで時間を足してから集計する。Sky／Cloudの融合も構成を変えるため、全GPU差を密度LUT単独へ帰属させない。

短い実行の費用削減・Camera更新・回収とBeach／Shoreの代表固定画面の全体の見え方を確認した範囲であり、Runupを含む一般画質、薄い形状と動く輪郭の時間品質、長期true NoProfile60、今回追加範囲の完全owned cold／不正候補の旧版保持、全Console／SDK／NativeAOT／他Targetは後続である。原10.66のjoint transport／反射・屈折の続く光路／multiple scattering／広域品質の残務も維持する。
