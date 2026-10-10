# 海面の正確な時間微分・沿岸resultの進捗

2026-10-09、10.82。[制作ロードマップB1](ocean-brushup-roadmap.md)の、主FFTの時間微分と一般contact／flowの公開結果へ着手し、Tidal Coveへ接続した。[公開C#契約・最小例](../spec/ocean-surface-temporal-v1.md)。青空と高いRunupカメラを維持する。B2の泡年齢・物質座標は次工程であり、六工程全体や参照映像品質の完成ではない。

## 実装

- `ComposeTemporalFields`は同じseed／clockからcurrentとparameter時間微分を2N×N atlasへ計算する。Butterflyも同tileを通し、Pass／Bufferの個数を増やさない。旧`ComposeFields`を維持する。
- `SampleTemporalSurface`は同じ4knotのbilinear Positionとcell接線、固定parameterでの水平／高さ時間微分を返す。`SampleParameterPosition`は逆写像用にcurrentだけ読む。tile内wrapとnearest texel loadを公開式で構成し、全atlasのLinear／Repeat混色を防ぐ。
- `OceanInteractionAuthoring.BuildTemporal`はRing／Wakeの伝播・減衰・寿命fadeの時間微分を別tileへ格納する。旧RGBAのfoamを流用しない。`HeightGradient`は補間高さそのものの4tap微分で、旧`Signal.yz`の補間とは区別する。
- `OceanSurfaceTemporalAuthoring`は正finite水平Jから固定world rateへ変換し、静的岸taperとworld高さの置換／加算に積微分を適用する。`CoastalRunupAuthoring`／`WaterFilmAuthoring`の時間付き結果と、`OceanCoastalSurfaceAuthoring`のSurface／Contact／Film／rateを公開した。spatial-only recipeのrate要求は具体的に拒否する。
- Tidal Coveの`SurfaceTimeModel Auto`はSurface＋Rendered集光でSpectralを選択する。明示Spectralの未対応構成は拒否し、Proxyは旧比較経路として残す。Geometry、沿岸contact／flow、実頂点参照の集光を同clockへ接続した。Gridの解像する細波はheight／gradient／rateを1Nativeで共有する。contact／foamは主波モデルで、近景細波の接触生成は加えていない。

固定world高さ速度、parameter速度、泡を運ぶ水際flow proxy、旧成功頂点Motion、物理的な水粒子速度は別の契約。静的terrain／rest／factorに限定する。海のsolverやGPU→Simulation feedbackは追加していない。

## 限定確認

対象は受理済みCore／Rendering／Live製品と、今回のVulkan差分のみのWindows CoreCLR／GPU1。受理済みVulkan222 Sourceの217はhash一致、変更5＋新規5で227 Sourceを凍結し、VulkanだけBuildした。最終V4は警告0／error0、Build後のSource差分0。他の製品はVulkan DLL／PDB以外hash一致。rootの並行物理／VFX変更、全solution／SDK／NativeAOT／他Targetの認証へ読み替えない。

- focused CPU79＋GPU25、**104確認passed**。独立quantized seed DFT、正／負／0 TimeScale、時間差分、固定world逆写像、4corner cell、周期／Clamp境界、runup cap／dry／film transition、owner／semantic／stage／rate予算拒否を確認。
- current FFT／event tileは旧producerの全float bit一致。GPU最大差はFFT rate `2.3993e-7`、modifier rate `5.2183e-8`、event atlas rate `3.8754e-7`、Coastal→Film rate `8.2031e-7`。比較精度とCPU差分の許容はfixture原本で読む。
- 不正J／rate候補の拒否、旧tensor保持、通常Drawの画像／tensor転送0、追加Cook／allocation無し、6回収観測の665／665・live0／allocation0を確認。
- 新旧同Source／ProductのRunup、ClearDay、Moving Camera、animationStep=1/60、Profileあり、各120共有Present／Camera119変更。producer1920×1080、Swapchain1440×810 scaled。24作者Pass／24Buffer／4History、通常画像転送0、両process正常終了・全資源回収。
- final生成IRのGeometryは32Native／433 nodes、Coastは32Native／989 nodes。既存Native32／node4096等の上限を維持した。FFT samplerはfull3／current-only2Native、同prefixをinverse6回と最終samplingで共有する。

GPU診断とは別に120番の実画像を目視し、青空・高い視点・浅い水面が維持されることを確認。[Spectral実画面](../artifacts/ocean-surface-temporal/scene-v5/consumer/aureole-120.png)。録画・3回の遡上・長時間の泡輸送や主観的な参照品質はこの短い確認に含めない。

## 同条件の費用

各runのseq31〜120、90frameの中央値。GPUは全query stageの合計で共有copy／Presentを含まない。120番だけ明示Captureしており、通常画像転送0とは区別する。二方式は接線再構築とcontact flowが異なるため、同画像の純粋な高速化比較ではない。

| 指標 | Proxy | Spectral |
|---|---:|---:|
| 全GPU stage中央値 | 17.6470ms | 16.9583ms |
| 全GPU stage p95 | 18.8203ms | 18.7562ms |
| Draw wall中央値 | 20.7754ms | 20.9029ms |
| 5 FFT合計中央値 | .020480ms | .021424ms |
| Event中央値 | .010240ms | .023552ms |
| Geometry中央値 | .024576ms | .038912ms |
| Coast中央値 | .062464ms | .094208ms |
| producer native allocation | 858,061,040bytes | 858,650,800bytes |

FFT5 fieldとevent fieldの論理増加は589,824bytes＝576KiB。実native増加は589,760bytesで、Uniformの差64bytesを含む。全GPUの小さい差から一般高速化を認定しない。Draw wallはほぼ維持、60FPSは未達・未認証。1920×1080 producerとscaled共有Presentを実scanout／長期60へ読み替えない。

## 原本と再実行

`artifacts/ocean-surface-temporal/`の`vulkan-build-receipt-v4.json`、`game-source-v4.json`、`verified-v4/report.json`、`scene-v5/live.json`、`scene-proxy-v5/live.json`、`comparison-v5.json`、`completion.json`を権威とする。source-v4は16 C#＋6manifest＋wrapper、最終Productは`build/product-live-v4`。checkerは`checks-source-v2`のBuildと最終V4 DLLを組み合わせ、hashをcompletionへ記録する。

```powershell
pwsh -NoProfile -File eng/verify-ocean-surface-temporal.ps1 `
  -ProductDirectory artifacts/ocean-surface-temporal/build/product-checks-v2 `
  -ShaderDirectory artifacts/ocean-quality-q1/fixed-shaders/a `
  -OutputDirectory artifacts/ocean-surface-temporal/<新しい名前>
```

CPUのみは`-CpuOnly`。既存suiteを再実行せず、新しい出力先を使い、GPUを逐次実行する。実SceneはTidal Coveの`run.ps1 -SurfaceTimeModel Spectral`へ上記凍結Product／Sourceと同fixed ShaderDirectoryを渡す。

初回WorldPosition→Float4のsemantic拒否（scene-v1）、Native32拒否（scene-v2／v4）、tiny fixtureの標準Profile／既定Butterfly grouping不一致（verified-v2）は原本を保持した。World高さ抽出とidentity local投影を明示し、typed補間／差分／taper、未使用rate出力の省略で解決した。fixtureは公開Extendedと明示5pass groupingを選択し、受入精度・Engine上限を緩めていない。低Sun＋SurfaceMatched集光の旧finite残務は別で、今回解決したとはしない。

## 次

**B2: 泡の年齢・物質座標**。既存Coast RGBAの空きchannelを仮定せず、24Buffer／4HistoryとNative32に収めるpackingを先に設計する。生成時の座標とageをflowで輸送し、反転時にも模様が貼り直されないことを一つの波頭／水際で確認する。その後strain、伸長・穴・分裂・消散へ進む。

動的terrain／factorの時間微分、厳密bilinearと可視三角面の時間微分の対応、continuous PSD／cascade、全時刻のJacobian・逆写像品質、幅広い品質、完全owned8MiB、Catalog自動探索／LLM制作評価、全Target／SDKは後続。B1の今回の限定実装をB1全品質の認証にしない。
