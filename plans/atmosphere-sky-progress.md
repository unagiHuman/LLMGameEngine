# 物理大気の空・太陽光・環境光・遠景合成

本資料は10.44の履歴。最新10.45では[GPU LUT・複数散乱・ground・動的世代・Volume Shadow・雲](atmosphere-transport-progress.md)の初回を追加した。以下の未対応／次工程は当時の範囲として読む。また「実1080p表示」は1920×1080のproducer画像で、consumer Swapchainは1440×810へのscaled Presentだった。Swapchainの1080p実Present認証と区別する。

2026-10-07の描画改善で追加した限定工程。[公開C#契約](../spec/atmosphere-sky-v1.md)、[描画設計](../spec/llm-rendering-development-architecture.md)10.3のVolume境界、[UE対応表](../spec/ue-rendering-capability-roadmap.md) R19／D1・D2・D3・D5・D8を参照する。制作ロードマップの現在地は10.44。原104週計画の全面受入や、Sky Atmosphere／雲の全品質完成とは分ける。

## 実装した制作経路

- `AtmosphereParameters`／`AtmosphereModel` はmetresとinverse metresを明示した球状大気Source。Rayleigh／Henyey–Greenstein Mieの単一散乱、指数高度密度、Mie吸収、任意ozone吸収、RGB Beer–Lambert透過とopaqueな地表球による太陽遮蔽を扱う。CPU view16／32、sun8／16の有限積分で、高度が低い区間へsampleを集中する。地表反射・地表bounceは計算しない。
- 同じSourceの`DirectSunIrradiance`を直接太陽光に使い、`AtmosphereSky.Create`で所有linear HDR Cubeを準備する。Diffuse／Specular IBLはその同じCubeから既存の`EnvironmentLighting.Bake`で生成する。Solar diskはCubeから除外し、角半径とattenuated irradianceから求めたradianceを背景表示へ別に加える。直接光とIBLへの太陽energyの二重計上を避ける。
- `AtmosphereSkyAuthoring`は公開Color Passでclear Depthの背景を描く。`AtmosphereShader`／`AtmosphereAuthoring`は同View DepthからRGB transmissionとscatteringを求め、geometryのlinear HDRへ`input.rgb*T+S`を合成する。input alphaとclear背景を保つ。固定Pass列やSample名の内部分岐を制作条件にしない。
- 遠景合成は8／16 segment、同モデルから作る17高度knotのsolar attenuation、reference周辺`min(10,000m, PlanetRadius*.01)`の局所近似。CPUの`AtmosphereAerialReference.Evaluate`と同じ近似をGPUへ接続する。任意距離のCPU sky積分をそのままGPUで毎pixel実行する方式ではない。
- 一般Color／Computeの`RenderShaderBuilder.Cube`を実GPU descriptor、format／extent／mip検査、Inspect、現在値の所有保存へ接続した。実Deviceの`CubeSamplingSupported`とTarget実装`hdr-cube-sampling-v1`を検査する。新しい一般Cube ShaderはIR18、Cubeを含むColor Planはschema16／対応ABIを使い、旧Cubeなしschema／ABIと既存容量上限を維持する。

Cube／IBLとsolar高度knotのCPU準備は作成・明示再authoring時だけ行う。通常Tick／DrawでCPU大気積分を起動しない。太陽・高度・mediumの動的変更に追従する自動LUT更新／再Cookは今回の実装範囲外である。

## 主要確認と原本

Windows CoreCLRの描画検証原本は`artifacts/physical-atmosphere/verified-v2`。CPU92確認、96×64の実GPU12確認がpassed。CPUの真空・純吸収・光源0・距離0、地表遮蔽、低い太陽の減衰／赤化、独立した指数密度の解析columnと16→32収束、phaseのsolid-angle正規化、Cube所有／決定的hash、不正設定の拒否を確認した。CPU92にはCatalog等の公開境界確認を含み、最終metadata更新後のCPU原本は後段に記録する。

実GPUでは、全6面を読むHDR CubeのColor／数値ComputeをCPU bilinear参照へ比較した。HDR>1を維持し、最大絶対差は0.0007865428924560547。物理Skyのclear背景は同Cube参照との差0.0015084445476531982、foreground552pixel／background5,592pixel。hardware Cube filteringの事前許容はそれぞれ`.003+1e-4*abs(reference)`／`.005+2e-4*abs(reference)`で、RGB散乱の数値演算許容と区別する。

|96×64のRGB最大絶対差|実測|
|---|---:|
|Scattering S|1.30385160446167e-8|
|Transmittance T|7.152557373046875e-7|
|HDR合成|2.384185791015625e-6|

同じDepthとcameraからの17高度knot／16 midpoint CPU参照に対する事前許容は`1e-5+1e-4*abs(reference)`。552 geometry pixelでRGBごとの減衰・散乱を確認し、clear背景とinput alphaはbit-exactで保持した。この一致は公開された局所近似のGPU実行確認であり、multiple scatteringや一般大気の品質基準に対する誤差測定ではない。

owned DPVは156,394bytesで既存512KiB以内。全Cube face／floatとCook製品・接続を保存し、元Cook folderを外したcompiler-free cold rendererで実RGBAと全診断tensorがexact一致した。実GPUのzero方向Cube候補は`COLOR_PASS_NONFINITE_RESULT`で拒否し、旧Revision／所有bytes／画像／tensorを保持した。通常Drawは画像readback／CPU転送0、native追加生成0。96×64の4ownerでCreated568／Destroyed568・live0／allocation0を確認した。

計測時のCatalogはv42／21契約／32,549bytes、Plan16／一般Cube IR18。最終Catalogは同じv42／21契約で32,537bytes。`volume.fog`の入力／出力をFogのscalar TとAerialのRGB T／Sへ明示し、Cube Resource／Capabilityの発見とAerial1Pass／追加Bufferなしを修正したmetadata変更で、描画式は変えていない。最終CPU92の再確認原本は`verified-catalog-v3/cpu.json`、CLI `--shader catalog --id volume.fog`の発見原本は`catalog-volume-fog.json`。GPU原本は`verified-v2`をそのまま保持し、このmetadata更新後の再GPU試験とは扱わない。

初回`cpu-v1.json`のCatalog32,834bytes超過と`gpu-v1/report.json`の一般Cube IR8をSurfaceとして扱う期待失敗は原本を保持し、Catalog容量や保存容量を緩めずに修正した。成功runへ上書きしていない。

## 実1080p Sampleと計測

同じ公開Sky／IBL／直接太陽光／RGB遠景合成をSampleへ接続し、最終`live-profile-v2`でWindows CoreCLRの実1920×1080表示240frame（fixedTime0）を確認した。通常画像readback／CPU転送0。地平線の地表表示を調整する制作変更としてground quad scale18→600、far120→1,200、aerial MaxDistance64→1,200 world unitsを選んだ。大気の式や係数を別色のgradientへ差し替えたものではない。

Sampleの作者Passは旧16から15へ減り、旧Fogのrender-extent数値float4一枚を不要にした。1920×1080で33,177,600bytes（31.640625MiB）の論理削減であり、全native VRAMやpeakの差とは扱わない。v2の全native allocation peakは758,504,344bytesで、診断や他の描画資源も含む別の観測値である。

opt-in profilingのwarm207frame（33〜239、診断Capture8／240は除外）の計測を次に記録する。PassのGPU値は連続する完了timestamp間の区間を分割したもの。Sky／AerialのGPU区間とproducer wall、active GPU stageの合計、GPU spanを分ける。

|ms|中央値|p95|最大|
|---|---:|---:|---:|
|Sky GPU|0.266240|0.423936|2.012160|
|Aerial GPU|0.435200|0.436224|2.144256|
|同frameのSky＋Aerial GPU|0.701440|1.984512|2.640896|
|producer wall|17.5153|20.1844|23.5304|
|active GPU stage合計|11.919264|12.440608|13.548352|
|GPU span|12.597344|13.295040|14.417920|

短い固定時刻Sceneの240frameであり、全frame16.7ms以内や長期60FPSを認証していない。初期化のcompile654.4ms、instantiation679.1ms、author945.9ms、renderer759.2ms、finite検査347.1ms、total3,478.6msも記録した。finite検査のreadbackは16bytes、Cook1／persistent16。これらの開始時費用を通常DrawのGPU費用へ混ぜない。

v2はproducer530／530、discovery76／76、consumer23／23・live0／allocation0。export9／9、process1／1、NT9／9、outstanding0を確認した。原本は`live-profile-v2/live.json`、`live-profile-v2-profile/*`、`performance-v2.json`。旧ground設定のv1と`performance-v1.json`（Sky＋Aerial中央値0.692224ms）は保持する。geometry／clip距離が異なるため、v1とv2を同条件の速度比較に使わない。

実行Sourceは取得済みmain snapshot`4d9fe1be1bbff055e6073fb6db0212cbffa22856`のBuild／Console更新を保持し、今回の描画overlay107fileを使ったもの。純mainや今回の再fetchとは扱わない。両コピーのoverlay214hashとProduct17fileのhash一致を確認した。`engine-source.json`にbaseとoverlay hashを保存している。`product.json`は最終Catalog metadata更新後の新17file Product記録、計測時の旧Product記録は`product-profile-v2.json`で保持する。これは使用Source／Productの追跡記録であり、repository全依存のfreezeや正式保存点の証明とは分ける。

## 実GPU録画と画面

[実GPU録画GIF](../artifacts/physical-atmosphere/prism-atrium-atmosphere.gif)は24frame／960×540／9,796ms／3,141,937bytes。[1920×1080の実GPU画面PNG](../artifacts/physical-atmosphere/prism-atrium-atmosphere.png)と、frame sequence／取得時刻を含む`recording.json`を保持する。生成画像による動作の再現ではなく、実描画の連続Captureである。録画は明示Captureのreadbackを使うため、通常描画のFPS測定へ使わない。

録画時のliveはproducer PID47964／consumer PID68416、WinSta0／Defaultのvisible window、通常画像転送0、Cook0。履歴は`live/live.json`に保持する。このliveは14,321frameで正常終了し、producer527／527、consumer23／23、discovery76／76・live0／allocation0、export9／9、process1／1、NT9／9、outstanding0を確認した。

最終Catalog metadataのBuildはwarning0／error0でpassed。overlay214hashと最終Product17fileを再確認して新Productで起動した`live-final/live.json`は、producer PID45256／consumer PID47940、status running／applied true、WinSta0／Defaultのvisible window、Cook0／通常画像readback0／CPU画像転送0を記録する。計測・GIFの再実行とはせず、計測時Productと録画原本は保持する。running／closedは各live原本の観測時点の状態である。

確認入口は[eng/verify-atmosphere.ps1](../eng/verify-atmosphere.ps1)。built CoreCLR PipelineProbeの`ProductDirectory`、fixed Shaderの`ShaderDirectory`、新規workspace内`OutputDirectory`を明示し、`Scope Cpu/Gpu/Both`を選ぶ。既存runへ追記しない。

## 残る範囲

multiple scattering、雲／雲影、ground bounce、refraction／spectral／photometric単位、地形・建物のVolume Shadow、長距離や高高度の一般品質、camera高度／太陽／mediumに追従する動的再Cook・LUT更新、Temporal／froxel／品質段階は後続。NativeAOTの大気全GPU、SDK／他Target、長期60、LLM制作評価、全旧回帰／CI／正式保存点は今回認証していない。既存GI更新の残る同期負荷・一般GI品質と2 Probe完全保存容量の延期も別工程として維持する。
