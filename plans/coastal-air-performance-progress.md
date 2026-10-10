# 沿岸Airの低解像度輸送・密度LUTと資源予算

2026-10-09、10.69。前工程は[沿岸Air 10.66](coastal-air-progress.md)、直前は[雲 10.68](cloud-volume-appearance-progress.md)。Windows CoreCLRの同ProductでDirect／Halfの実1080p描画・180frame比較・Camera179変更・4History保持と回収を確認した。Halfは短い同条件比較で全GPU中央値18.358304→14.546432ms、Air輸送＋合成3.431424→1.618944ms。画質の一般受入と安定60は未完了。[公開制作・所有契約](../spec/coastal-air-performance-v1.md)／[完了索引](../artifacts/coastal-air-performance/completion.json)。

## 近景を保つ空気遠近法への調整

同日のユーザー依頼「全体的に霧がかかりすぎ、遠くだけかすんでほしい」に対応した。追加の沿岸mistが近クリップ面から消散.0045/mで積分されていたため、係数を.0015/mへ下げた。各積分midpointの`ShaderVolumeFogPoint.Distance`に、20m以内0、20〜60mでsmoothstep、60m以遠1の係数を掛ける。同じ消散からscatteringとtransmissionを積分し、結果の色だけを距離で薄めない。近クリップ面からの距離であり、Eyeから約.1mの差がある。

Direct／Half／Quarterは共通の公開型付きC#でこのgateを構成する。immutable密度LUTは従来の高さだけで、距離を焼き込まない。カメラ相対の芸術的な遠景hazeとして明示し、既存の物理RGB大気／Sky／Sun／IBLは維持する。追加Pass／History／Native関数、エンジンDLLのBuildは不要。

既存Product `live-v4` と新しい16file [Source receipt](../artifacts/coastal-air-performance/distance-v1/source-final-v1-receipt.json)を使い、Time6のBeach Coastal Half／Direct／PhysicalとShore Coastal Halfを逐次描画した。[実画面・照合原本](../artifacts/coastal-air-performance/distance-v1/look-comparison-v1.json)。全4runで候補受理・1920×1080 Capture・1440×810共有Present1回・24 Color Pass／4History、通常画像転送0、failure／cleanup failureなし、全owner／NT handle／ALC回収を確認した。Coastal Halfのnative peak824,682,848bytesとDirect857,852,000bytesは調整前と同じ。新しい[Source Inspect](../artifacts/coastal-air-performance/distance-v1/inspect-half-v1.json)から係数.0015と距離20／60mを取得し、候補Disposeを確認した。既存schema／容量・Graph上限は維持する。

実画面で近景の砂浜・海面・桟橋を覆う色が弱まり、遠い島にはhazeが残ることを確認した。[Beach](../artifacts/coastal-air-performance/distance-v1/look-beach-coastal-v1/consumer/aureole-1.png)／[Shore](../artifacts/coastal-air-performance/distance-v1/look-shore-coastal-v1/consumer/aureole-1.png)。手動で選んだ砂浜ROI（x420〜1460、y820〜1050）の239,200pixelは、Physicalのみの画面とのRGB差0。島ROI（x300〜470、y446〜462）は平均RGB差27.025byteで、旧mistの100.525byteより弱いhazeが残る。これは画像上の代表範囲であり、全pixelのGPU Depth／輸送係数の認証ではない。新しいHalfとDirectの全画面RGB差は平均.004646byte／p99 0／最大14。

以下の180frame性能値と旧`completion.json`／`source-final-v3`はこの距離調整前の測定・Source照合として保持する。新設定のGPU時間／FPSとCamera移動の時間品質を再測定したとは扱わない。薄い形状のDepth不一致identity fallback等の既存残務は維持する。

## 公開C#による制作

ゲーム側の公開C#で `run.ps1 -AirQuality Direct|Half|Quarter` と `TIDAL_AIR_QUALITY` を追加。既定はHalf、Quarterは明示選択、非対応値は具体的に拒否する。Directは従来の全解像度のRGB大気→沿岸mist合成を残す。Half／Quarterは同Viewの最前面Depthを読み、公開ComputePairでRGB scattering／transmissionを一度評価し、公開4tap Depth-aware復元からHDRへ合成する。半解像度は各axis1/2、Quarterは1/4、Depth相対許容差は.025。両mediumの順序は `S=Sair*Tmist+Smist`／`T=Tair*Tmist` として保持し、clear Skyへ主大気を二重に掛けない。入力alphaと同Sun／Shadow／Sky ambientを保つ。

現在の密度係数は消散.0015/mと上記20〜60m距離gate。scale height5m、8〜14m fade、最大96m、8stepは維持する。以下の性能比較時は.0045/m・距離gateなしだった。Half／Quarterはimmutable256×1 Data TextureのR/Gに16bit密度を保存し、Linear／Clampで読む。座標は `(.5+255*saturate(y/14))/256`、decodeは `(r*65280+g*255)/65535`。Camera／Depth／Shadow／時刻・距離gateを密度LUTへ焼かない。大気の17高度solar knotsはPipeline内で再利用し、密度Textureは同C#候補の寿命で保持する。係数変更は表とconsumerを含む完全候補を要する。

既存24 Color Passへ収めるため、`SkyCloudRecipe.cs`で全解像度Sky／Sunと既存低解像度CloudのColor合成を一つに構成する。Cloudのstep／密度／照明LUTと4Historyは維持する。公開APIによる組立てであり、エンジン内部のSample分岐を追加しない。

## CPU確認・実画面

- 独立CPUの[密度・透過率検査](../artifacts/coastal-air-performance/numerics-v1.json)は200001高度で密度最大差2.10936e-5、解析上界3.09577e-5。96m光路のLUT-only透過率差の上界は1.33737e-5、10代表rayの観測最大は3.21670e-6。従来8step積分自体の差は別に記録する。これはC# producer／GPU samplerの実行や画像品質の認証ではない。
- 最終[Source inspection v4](../artifacts/coastal-air-performance/inspect-v4/half.json)はDirect／Half／Quarterと未指定のHalfでpassed、levelは順に0／1／2／1。非対応値は`TIDAL_AIR_QUALITY`で期待どおり拒否し、全候補をDispose、helper終了code0を確認した。v3はJSONの検査が成功した一方、期待する拒否後の`LASTEXITCODE=1`をhelper終了時に引き継いだ。成功Phaseの明示exit0で修正し、false failureの原本も保持する。
- 新ProductのBeach／固定Time6の[Direct](../artifacts/coastal-air-performance/look-beach-direct-v3/live.json)／[Half](../artifacts/coastal-air-performance/look-beach-half-v3/live.json)／[Quarter](../artifacts/coastal-air-performance/look-beach-quarter-v3/live.json)は各1frameの実描画・通常画像転送0・終了closed。Directの1920×1080 RGBA Captureは旧`balanced-v1`と完全一致、差pixel0。[比較原本](../artifacts/coastal-air-performance/look-comparison-beach-v3.json)。共有Presentは1440×810で、Swapchain自体の1080p認証とは分ける。
- BeachのHalfとDirectの表示RGB差は平均.032178byte／p99 1／最大96、Quarterは平均.076372byte／p99 1／最大127。Shoreの3品質も各1frame描画・通常画像転送0・正常終了。Shore Halfは平均.029469byte／p99 1／最大63、RGBのいずれかが16byte超異なるpixelは422／2,073,600。Quarterは平均.081834byte／p99 2／最大76、同pixelは2772。[Shore・metadata比較原本](../artifacts/coastal-air-performance/look-comparison-shore-and-metadata-v3.json)。
- Beach／Shoreの実Half画面をレビューし、全体の見え方は維持されることを確認した。小さい平均値を薄い形状の一致や一般画質合格とせず、局所edgeとDepth対応tapがない場合のmist欠落を残務とする。固定1frameの差を移動する輪郭の時間品質へ一般化しない。

## 途中失敗と一般Uniform metadata共有

- `look-beach-half-v1`は[SHADER_SYMBOL_DUPLICATE](../artifacts/coastal-air-performance/look-beach-half-v1/live.json)でPresent0。mistの各midpointから同じTexture名を再宣言したため、Bindingを積分callbackの外で一度作る構成へ修正した。
- 修正後の`look-beach-half-v2`は[GRAPH_BOUNDS](../artifacts/coastal-air-performance/look-beach-half-v2/live.json)でPresent0。Sourceは24 Color Pass内だが、実Deferred merged Graphは98Resource／45Passとなり、96Resource／48Passの資源上限を超えた。低解像度で描画済みとは扱わず、両失敗を上書きしない。

一般のimmutable sampler metadataを、同Renderer内の完全一致bytesで共有する。作者Uniform／RenderView／Depth／Shadow／History／Clock／Texture／Cubeを含むPassと、render-relative extentを対象外とし、すべての宣言済みsampleが同ownerの固定extent storage Bufferへ完全にBindingされた場合だけを選ぶ。FFT64の6 butterfly Passは16float metadataが一致するため、一つの実NativeBuffer・Graph resourceへ対応付ける。数値Buffer内容とdispatch、可変Uniformは独立のまま。ownerを越えて共有しない。

[focused CPU15確認](../artifacts/coastal-air-performance/metadata-checks-v3.log)はpassed。固定入力の適格性、各除外条件、完全bytes、canonical resource、可変入力の私有化、比較switchとowner隔離を確認した。初回fixtureのC#引数型とreserved Shader identifierの誤りは`metadata-checks-build.log`／`metadata-checks-v2.log`へ原本を保持する。最終実描画は既存96Resource／48Pass検査を通過したが、成功後の実Graph件数を直接採取していない。93／45は予測値であり確定件数として記載しない。

ABI／保存schema／effects／History／容量上限は維持する。旧ownerごとの割当てへ戻す比較用switchは`ENGINE_RENDER_LEGACY_IMMUTABLE_SAMPLER_METADATA=1`で、owner構築時に確定する。

同Productの固定Directで、この環境値を明示した[実legacy v4](../artifacts/coastal-air-performance/look-beach-direct-legacy-v4/live.json)と既定を比較した。RGBAは完全一致。既定owner699／699に対してlegacy709／709で、5Bufferに対応する10Native objectと320bytes（peak857,852,320→857,852,000bytes）の削減を実割当て・回収で確認した。これは実資源共有の証拠であり、full Graph件数を直接数えた結果ではない。`look-beach-direct-legacy-v3`は環境値を指定していない原本で、legacy A/Bの証拠へ用いない。

## 同Productの180frame比較・回収

[evidence helper](../artifacts/coastal-air-performance/run-evidence.ps1)で新Product`coastal-air-performance/live-v4`、同じ16file`source-final-v3`、固定Shader`ocean-quality-q1/fixed-shaders/a`からDirect／Halfを逐次実行。Beach／Coastal／Interpolated／Cloud Balanced、1920×1080 producer→1440×810共有Present、animation1/60、各180frame、Profileあり・CaptureEvery0。Liveの最終Captureと先頭32frameを除き、各147sampleを照合した。[同条件索引](../artifacts/coastal-air-performance/comparison-v3.json)。

|測定|Direct|Half|
|---|---|---|
|全GPU中央値／p95|18.358304／18.9383008ms|14.546432／16.7806528ms|
|Air輸送＋合成GPU中央値／p95|3.431424／5.6329952ms|1.618944／1.9073024ms|
|host Draw中央値／p95|20.7093／23.59273ms|18.6733／20.88472ms|
|Profileありreply区間throughput|43.3143FPS|48.0999FPS|
|producer native peak|857,852,000bytes|824,682,848bytes|
|Camera変更|179frame|179frame|
|4History世代／各frame数|すべて1／181|すべて1／181|
|Present完了／pending|180／0|180／0|
|通常画像readback／CPU画像転送|0／0bytes|0／0bytes|

全GPU中央値は約20.76%減、Air輸送＋合成は約52.82%減。native peakは33,169,152bytes（約31.63MiB）減。Sky／CloudのColor融合も変わる構成比較なので、全GPU差を密度LUT単独へ帰属させない。Airの値は同frameの実Passを足してから中央値／p95を取り、Directは`user-tidal-coastal-air`、Halfは`user-tidal-air-transport`＋`user-tidal-air-composite`。Sourceの実stage IDを一度だけ計上した。[Direct原本](../artifacts/coastal-air-performance/profile-direct-v3-stats.json)／[Half原本](../artifacts/coastal-air-performance/profile-half-v3-stats.json)。

回収はDirect producer703／703、Half707／707、consumer各23／23、discovery各76／76、export／NT各9／9、process handle各1／1。live／allocation／outstanding0、consumer終了とretired ALC回収を確認し、failure／cleanup failureなし。台帳はownerごとの観測で、重複し得る件数を独立資源寿命の総数へ合算しない。

旧`live-v4`の[Balanced費用](../artifacts/cloud-volume-quality/cost-balanced-v1-stats.json)は全GPU中央値18.424224ms／Air3.489792ms。旧10.66のAir2.04288msも履歴として保持する。新Productの基準には同ProductのDirectを使う。GPU spanはqueryの無い共有copy／consumer／物理scanoutを含まず、whole native peakと256MiB論理数値Buffer予算も別指標である。

## Source／ProductとBuild原本

最終CoreCLR [live-v4 Build](../artifacts/coastal-air-performance/build-live-v4.log)は20.70秒、警告0／error0。MSBuildを`-m:1 -nr:false`、`UseSharedCompilation=false`で実行した。`build-live-v1`／`v2`／`v3`はC# Compile前のMSBuild child node起動で中断した原本を保持する。失敗したProductを実GPUの証拠に使わない。

[Engine source303file](../artifacts/coastal-air-performance/engine-source-v4.json)と[性能比較時のSample16file・Product／固定Shader receipt](../artifacts/coastal-air-performance/source-final-v3-receipt.json)を保存した。[completion.json](../artifacts/coastal-air-performance/completion.json)は9件の実GPU run原本、当時のSample16fileとProduct全hash一致、Engine303fileの最終再照合・変更0を記録する。距離調整後のSampleと再利用したProduct／固定Shaderの全hash照合は冒頭の`distance-v1`原本へ記録する。checkoutの描画overlayとLive関連Sourceの範囲であり、純main／全依存snapshot／正式保存点／全回帰／SDK／NativeAOT／他Targetの認証ではない。

## 残る品質と次の依存

24 Color Pass／4History、32Native／4096node、96Resource／48GraphPass、256MiB数値Bufferと512KiB owned保存の上限を維持する。高品質Sceneの大容量owned保存は以前からの残務で、今回のhelperはSavePipelineを使わない。Depth一致tapのない薄い形状はidentity S0/T1になりmistが欠け得るため、Shore／Runupの水際・遠景輪郭・Camera移動を実画面で確認する必要がある。

短いProfile比較のHalf p95 GPUは16.67msを上回り、host／replyも安定60を満たさない。true NoProfileの長期性能は未測定。動くCameraで描画したことと、水際の薄い形状・輪郭の時間品質受入を分ける。次は必要pixelだけの直接fallbackやedge／Temporalの公開構成と、Shore／Runupを含む画質比較。雲側のbounded Compute loop／early exit、jitter／reprojectionと明示History予算は前工程の残務として維持する。

完全owned cold／不正候補の旧版保持の今回追加範囲、全Console／NativeAOT／SDK／他Target、joint transport、反射／屈折の続く空気光路、multiple scattering、参照映像品質は未認証。既存の一般ComputePair／Depth-aware復元を未実装として再開せず、今回の制作と資源共有の範囲に絞って確認する。
