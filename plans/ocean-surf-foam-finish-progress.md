# 沿岸波の泡輪郭・立体感と砂浜へ残る尾部

2026-10-10、10.99。ユーザーの「泡の崩れる輪郭・立体感と、砂浜へ残る尾部の仕上げ」に対応し、10.98の同じ一本のSurfPacketをゲーム側の公開C# recipeから改修した。波頭に不揃いな盛り上がりを作り、波が低下した後も水際に白い残留片が見えるところまで制作した。自然な砕波や参考映像への到達は未達である。

## 実画面

最終stage-v4／coastsun-v4は1080pの実GPU描画900Frame、固定CoastSun Camera、1/60秒のanimation clockで7.5秒周期を2周期確認した。

![15秒の実描画・10fps Capture](../artifacts/ocean-surf-foam-finish/recording-v4/preview.gif)

[元の1080p PNG](../artifacts/ocean-surf-foam-finish/recording-v4/last-1080p.png)／[録画の入力・GPU受理・回収照合](../artifacts/ocean-surf-foam-finish/recording-v4/recording.json)。GIFは実PNG150枚を960×540、10fps、15秒へ符号化したもの。frame補間・画像生成は使わず、engine clockの録画と実表示のwall-clock FPSを区別する。

## 制作したもの

- 同じ湾曲したqへ6個のcompact C2 lobeを接続し、波頭の位置・泡密度と最大16cmのrollerを共有。基底65cmと合わせた高さ包絡は81cm。高さ・勾配・固定world rateの積微分も同じ式にする。
- 波頭の同支持からfresh泡を作り、別の細部設定で輪郭を欠かす。保存された尾はcoverage・平均年齢・物質座標を再利用し、共通core、年齢による穴、残留opacityから描く。尾部を周期clockで毎frame貼り直さない。
- packetの下降rateを泡の強制逆流にせず、支持内の作者輸送を岸向き1m/sへ混ぜる。絶対FFT／History clockを保つ。
- 薄膜で二重に消えていた尾部へ別のdepth gateを適用し、保存cohortだけを地形に沿うwet residueへ持ち上げる。targetはground＋5.3cm以下、emptyは追加0。元の泡源・contactへ戻さず、前成功頂点の既存Motionを使う。
- 同Sun／Sky／geometry Shadowを使い、丸い多孔質泡の幅広い微小面応答へ調整。発光や別の光源で白くしない。

数値・微分・調整するC#の場所は[制作契約](../spec/ocean-surf-foam-finish-v1.md)。`-SurfPacket Curved`で明示的に選び、既定Offの制作を維持する。今回のGPUはReference Surface／Spectral／Material／CameraLod＋Gridに限定する。

## 対象確認と原本

受理済み`artifacts/ocean-lod-filter/build/product-live-v2`のEngine／Live19製品を再利用し、エンジンBuildは行っていない。[最終凍結入力](../artifacts/ocean-surf-foam-finish/stage-v4/freeze.json)は24入力／16C#、10.98からCoastalRecipe／Pipeline／Scene／Moduleの4入力を変更。game Compile1697.1899ms、警告0／error0、Source hashは`95f9bf70eaf46d35ea903a9fae2fff9503f8d03f03625c4faa30c4ec33f023d9`。

変更した実helperを抽出した[CPU5群](../artifacts/ocean-surf-foam-finish/cpu-v1.json)はpassed。有限入力、3990代表点の包絡、各512点の空間／時間差分、66周期端の厳密0を確認した。最大差分誤差はX 1.35e-5、Z 7.65e-5、rate 3.42e-5で許容.0015以内。[helper系譜](../artifacts/ocean-surf-foam-finish/cpu-probe/helper-lineage-v4.json)で最終波helperが同じ抽出入力とhash一致するため再実行しない。このCPU結果を後から変更したtail Geometryや照明、実GPUとの数値同一性・画質の認証へ広げない。

最終Curved／OffのCPU Compile・Inspectもpassed（[Curved](../artifacts/ocean-surf-foam-finish/inspect-v4.json)／[Off](../artifacts/ocean-surf-foam-finish/inspect-off-v4.json)）。25 Cook／29 IRの実GPU受理、最大nodes3256／Native32／resources8、24作者Pass／4History世代1を確認。Pass・Buffer・History・Engine APIを追加していない。

実900共有Present、producer1920×1080／Swapchain1440×810、通常表示の画像readback・CPU転送0、全owner／共有Handleの回収とconsumer終了を確認した。明示Captureのreadbackは別。[実行原本](../artifacts/ocean-surf-foam-finish/coastsun-v4/live.json)／[実行条件](../artifacts/ocean-surf-foam-finish/coastsun-v4/run-conditions.json)／[対象completion](../artifacts/ocean-surf-foam-finish/completion.json)。

初回look-v1は輪郭が出ても尾部が砂浜で隠れたため画質を受理しなかった。stage-v3ではwet residueを追加したが、保存densityにcore・detail age・opacity・Filmの縮小が重なり、まだ灰色の薄い尾に見えた。これらのSource・実run・性能原本を保持する。最終stage-v4ではcoreを`e*(1.8-.8e)`、heldを`e/(e+.01)`、Decayを.20へ変更し、freshとoldの細部減衰も調整した。参考画質の達成へ読み替えず、この制作単位の改善として記録する。

## 費用と次の制作

[最終計測](../artifacts/ocean-surf-foam-finish/performance-v4.json)は先頭30FrameとCapture Frameを除いた725件で、GPU stage span中央値22.018656ms／p95 23.946144ms、Draw wall中央値25.8801ms／p95 31.7562ms、native確保859,700,048bytes。共有copy／PresentはGPU範囲外、Capture近傍は含む。10.98の記録19.333856msより重く、速度改善や安定60FPSとはしない。native量は同じ。初回Presentまで150.252秒の候補準備・Cook待ちも残る。

最も重い作者PassはWater Signal中央値5.339136ms、Water Color3.052544ms。次の軽量化では同packetを読む際の不要な微分・重複評価を対象にし、今回の輪郭と残留支持を保つ。

白い波頭の大形状と波低下後の白い残留片は読めるが、粗い格子の筋、平らな泡片、強いholeの伸び、砂と薄膜の境界はまだ自然な砕波に足りない。次の画質工程は、必要なら水平前傾／別の波頭Geometryへ進み、泡の細かな巻き崩れ・飛沫・不規則な分裂を作る。残る水の厚み・太陽反射、雲群、全景の順は[参照画質の制作計画](ocean-reference-appearance-plan.md)を参照する。一般LOD／水面横断、owned8MiB、SDK／NativeAOT／他Target／全rootの完成は今回の対象外。

## 再現

repo rootでfresh出力名を使う。凍結最終Sourceと受理済み製品から再現する。

```powershell
pwsh -NoProfile -File assets/showcase/tidal-cove/run.ps1 `
  -SourceDirectory artifacts/ocean-surf-foam-finish/stage-v4/source `
  -ProductDirectory artifacts/ocean-lod-filter/build/product-live-v2 `
  -ShaderDirectory artifacts/ocean-quality-q1/fixed-shaders/a `
  -OutputDirectory artifacts/ocean-surf-foam-finish/replay-new `
  -Mode Surface -View CoastSun -ReferenceView Scene -LightingPreset CoastalDay `
  -SurfPacket Curved -CoastalQuality Reference -SurfaceTimeModel Spectral `
  -GeometryGrid CameraLod -GeometryDetail Grid -GeometryTracking SmoothCell `
  -FoamTransport Material -FoamDeformation Gradient -FoamLighting SunSky -WaterLighting SunSky `
  -CausticSurface Rendered -CausticQuality Sharp -CausticNativeOutlining FunctionCalls `
  -RefractionHeight Baked -RefractionBoundary SurfaceMatched -WaterTemporal Reflection `
  -SolarReflection Microfacet -FineWaveQuality Bands -CloudAppearance Cumulus `
  -CloudQuality Balanced -CloudReconstruction Smooth -AirMode Coastal -AirQuality Half `
  -ShadowFilter Interpolated -LensMode Psf -LensQuality Low `
  -CameraMotion Static -FixedTime -1 -AnimationStep .016666668 `
  -Frames 900 -CaptureEvery 6 -Profile
```

ローカルhelperは`artifacts/ocean-surf-foam-finish`のfreeze.py／inspect.ps1／run-candidate.ps1／show-recording.py／aggregate-performance.py。新しい制作変更に絞って確認し、成功済み旧suiteを現workspace全体の認証のために繰り返さない。
