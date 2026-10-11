# 曲線状の沿岸波一本と同じ泡帯の初回制作

後続10.99は[泡の輪郭・立体感と砂浜へ残る尾部](ocean-surf-foam-finish-progress.md)／[更新契約](../spec/ocean-surf-foam-finish-v1.md)。以下のSource・数値・録画は10.98の初回制作として保持する。

2026-10-10、10.98。ユーザーの「曲線状の沿岸波一本と、その波から生まれる泡帯を制作して、動かして見せて」に対応。既存Tidal Coveの公開C# recipeから、岸向きの曲がった波頭と同じ位置で発生する白い泡帯を制作した。参考映像の品質や物理的な砕波の完成とは区別する。

## 実画面

最終stage-v5／coastsun-v5は1080pの実GPU描画900Frame。固定した低いCoastSun Cameraから海岸・波・海・空・太陽を映し、波clockを1/60秒ずつ進めた。7.5秒周期を2周期確認した。

![15秒の実描画・10fps Capture](../artifacts/ocean-surf-packet/recording-v5/preview.gif)

[元の1080p PNG](../artifacts/ocean-surf-packet/recording-v5/last-1080p.png)／[録画の入力・回収照合](../artifacts/ocean-surf-packet/recording-v5/recording.json)。GIFは実PNG150枚を960×540、10fps、15秒へ符号化したもの。engine animation clockに対応し、実表示のwall-clock FPSや継ぎ目のないloopを意味しない。画像生成・frame補間は使用していない。

## 制作したもの

- 中央12m・全支持20mの曲線、最大高さ.65m、前面.85m・背面2.8m、岸方向1m/sの非対称heightfield。
- Geometry、Coast contact／flow、Waterのfresh泡に、同じworld曲線とphaseを接続。高さ・勾配・固定world rateの積微分を共有する。
- 泡源とfresh表示は同じCrestFoamを使用。最終支持端点は(-1.05,-.40,.20,.65)m。波の前面に高さが残る範囲で拡幅する。
- 絶対History clockを維持し、尾部は既存のcoverage・年齢・物質座標の輸送から描く。TailFoam支持を毎frameの尾部再貼付には使用しない。
- SurfPacket選択時だけ桟橋・灯りのMeshを外し、Cameraを低いCoastSun／Shoreへ変更。既定Offの構図を維持する。

[制作契約と調整値](../spec/ocean-surf-packet-v1.md)。`CoastalRecipe.cs`の`SurfPacketRecipe`、`Pipeline.cs`の接続、`Scene.cs`の構図から変更できる。

## 対象の確認と原本

受理済み`artifacts/ocean-lod-filter/build/product-live-v2`のEngine／Live19製品を再利用し、エンジンBuildは行っていない。最終[stage-v5](../artifacts/ocean-surf-packet/stage-v5/freeze.json)は24入力／16C#、10.97から5入力変更。game Compile1515.8589ms、警告0／error0。最終Source hashは`9721999c3d3e4ee0e37cb294161f6b609343491867d7b81e7f3abe2550852e7d`。

実900共有Present、producer1920×1080／Swapchain1440×810、通常画像readback・CPU転送0、4History世代1、全ownerと共有Handleの回収・consumer終了を確認。明示Captureの転送は通常表示とは別。24作者Pass／4History、nodes4096／Native32／resources8の既存上限を維持し、新Pass・Buffer・History・Engine APIを追加していない。[実行原本](../artifacts/ocean-surf-packet/coastsun-v5/live.json)／[実行条件](../artifacts/ocean-surf-packet/coastsun-v5/run-conditions.json)。

最終sourceのOffもCPU Compile／Inspect passed（[原本](../artifacts/ocean-surf-packet/inspect-off-v5.json)）。Fixed＋Virtualでも細波clockの有無に依存せずGeometryのpacket phaseを更新する条件へ修正した。今回の実GPUはCameraLod＋Gridに限定する。

初回stage-v1はC#17入力でLiveの16入力上限に拒否された。helperを既存CoastalRecipeへまとめて16入力に戻し、上限は変更しない。失敗原本を保持。stage-v2の3秒で形を確認し、stage-v3の24秒で構図を確認したが泡が細い白線に見えたため、その版を最終扱いせず支持幅を調整した。stage-v4はphase更新条件のCPU確認、最終stage-v5はその修正と拡幅を含む実GPU版である。

## 費用と残る見た目

[最終計測](../artifacts/ocean-surf-packet/performance-v5.json)は先頭30Frame・Capture Frameを除いた725件で、GPU stage span中央値19.333856ms／p95 21.49168ms、Draw wall中央値23.2847ms／p95 31.9874ms、native確保859,700,048bytes。GPU時間は共有copy／Presentを含まずCapture近傍を含む。異なる長さの先行runとの速度差や安定60FPSを主張しない。初回Presentまで148.456秒、game Compile以外の候補準備・Cook待ちは残る。

曲線状の前面と同じ白い帯は読めるが、白帯は滑らかで連続しすぎ、砂浜へ残る泡の尾は弱い。現在は高さだけの演出波なので巻き込む前面、崩れる輪郭、飛沫、自然な分裂・立体泡は未達。次はこの一本の泡帯を、発生→前面を崩れる→不規則な尾部・水膜へ残る形に仕上げる。空／雲の横帯・形、反射、参考画質、一般LOD／水面横断、owned8MiB、SDK／NativeAOT／他Target／全rootは別工程。

## 再現

repo rootで、fresh出力名を使う。凍結sourceを使う場合は`-SourceDirectory artifacts/ocean-surf-packet/stage-v5/source`を追加する。

```powershell
pwsh -NoProfile -File assets/showcase/tidal-cove/run.ps1 `
  -ProductDirectory artifacts/ocean-lod-filter/build/product-live-v2 `
  -ShaderDirectory artifacts/ocean-quality-q1/fixed-shaders/a `
  -OutputDirectory artifacts/ocean-surf-packet/replay-new `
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

ローカルhelperは`artifacts/ocean-surf-packet`のfreeze.py／run-candidate.ps1／show-recording.py／aggregate-performance.py。凍結入力と実行原本を区別し、成功した旧suiteを再実行して現workspace全体の認証へ広げない。
