# 波打ち際の実画像レビュー v1

画質を受理する制作には [近景・遠景を通した品質ルール](render-distance-quality-review-v1.md)を併用する。この比較 tool の出力や縮小画像だけで、近景・遠景の自然さを合格にしない。

`eng/compare-shoreline-images.py` は読み込んだ実Captureを並べ、泡の見え方を補助する画面上の指標を保存する。標準PythonとPillowだけを使い、追加packageのインストール、ネットワークアクセス、Engine Build／起動、Source変更は行わない。GPU実行はCapture取得側のreceiptで確認する。PNGの画素だけからGPU実行を認証しない。

```powershell
& 'C:/Users/tiger/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe' `
  eng/compare-shoreline-images.py `
  --baseline-dir artifacts/previous-live `
  --candidate-dir artifacts/candidate-live `
  --sequences 216,360,516 --crop 0,570,1280,1080 `
  --output artifacts/shoreline-review/example
```

directoryはLive run rootまたは`consumer`を指定できる。既定の`aureole-*.png`を自然順に読み、両側の同名ファイルを組にする。必要なら`--pattern '*.png'`を指定する。欠落した指定sequence、異なるファイル名集合、異なる解像度を拒否する。最大64組。大きなrunは`--sequences`で明示的に選ぶ。

Live比較Sessionの異なるlabel／sequenceのPNGは、対応させたい順に明示する。

```powershell
python eng/compare-shoreline-images.py `
  --baseline-images artifacts/run/session/A-120.png artifacts/run/session/A1-240.png `
  --candidate-images artifacts/run/session/B-360.png artifacts/run/session/B1-480.png `
  --crop 200,500,1500,1050 `
  --reference artifacts/reference/shore-foam.jpg `
  --output artifacts/shoreline-review/session-review
```

両側のlist長を一致させる。全A/B画像は同じnative解像度とし、`--crop x0,y0,x1,y1`の右・下端はexclusive。入力PNGを改変せず、比較画像だけを縮小する。metricとmaskはnative crop解像度で計算する。`--thumbnail-width`は片側640pxが既定、128..1920px。1画像は16,777,216画素以下、cropは4×4以上。透明な入力を拒否する。

外部参考は最大8枚。PNG以外もPillowが読める形式を受ける。参考は自身の全画像を使い、必要なら`--reference-crop`で別の矩形を指定する。参考はCamera・clock・露出・色処理の条件が不明な目標資料であり、厳密A/Bへ含めない。異なる構図・画素数のmetricをそのまま優劣判定へ使わない。

## 保存内容

- `comparison-NNN.png`：指定した各組のA/B。生成・補間したframeを加えない。
- `contact-sheet.png`：最大12組を時間順listから均等選択して並べる。選択indexをJSONへ保存。全組のmetricと個別A/Bは残す。
- `baseline-mask-NNN.png`／`candidate-mask-NNN.png`：native cropの二値mask。
- `reference-NNN.png`：参考画像のpreview。元ファイルSHAと参考cropを保存。
- `review.json`：全inputと生成画像のpath・byte数・SHA-256、画像寸法、条件receipt、mask政策、指標、各組の差分。`qualityVerdict`は常に`not-assessed`。

出力は新規directoryに限定する。既存directoryを上書きしない。画像が処理途中で変わった場合や保存に失敗した場合は失敗し、可能なら`failed.json`を残す。途中の画像を成功レビューと扱わない。入力の削除・変更は行わない。

## 指標の意味

maskはencoded RGBからPillowのHSVへ変換し、Valueが`.78`以上、Saturationが`.20`以下のpixelを選ぶ。`--minimum-value`／`--maximum-saturation`で0..1の有限値を明示変更できる。HDR・linear輝度・物理的な反射率の解析ではない。白い砂、雲、太陽反射も選び、陰影のある泡を落とすため、泡の物理的な検出とはしない。泡を含む狭いcropと実画像観察を併用する。

| 指標 | 意味と制約 |
| --- | --- |
| `whiteAreaFraction` | cropに占めるbrightness/chroma maskの面積。白さ・露出にも依存し、大きいほど良いとはしない |
| `components8Connected` | 斜め接続も含むmask連結領域数。個々の気泡数や閉Geometry数ではない |
| `componentAreaPixels` | 既定6pixel以上の連結領域の面積分布。閾値は`--minimum-component-pixels`。上位32領域のbounds・crop端接触も保存 |
| `largestComponentWhiteShare` | 最大の連結白領域がmask全体に占める割合。広い白板の切分けを補助する |
| `spatialConcentration` | 4×4の画面tileへのmask集中と正規化entropy。構図の影響を受け、密集泡の自然さを証明しない |
| `axisAlignedBoundaryRuns` | 二値maskから3×3 erosionを引いたboundaryの水平／垂直run。既定12pixel以上の数と長さ、割合。孔の縁・raster・cropの影響を含む。任意方向の幾何学的直線率や泡の厚さではない |
| `previousListedMaskChange` | 前のlist画像とのmask XOR割合。画像順、時刻、Cameraが違えばその影響を含む。ちらつき、光学flow、物質年齢を切り分けない |

maskが空の場合は、未定義のshareや分布を`null`で保存する。複雑すぎるmaskは524,288個の連続runで拒否し、小さいcropで再取得する。pixel数・areaの差分は比較の補助であり、総合quality score、参考品質の合格、物理的な厚み、時間品質、GPU速度や60FPSを判定しない。spectral regularityもこの版では推測しない。

## 比較条件と自動修正への接続

近接するLive Sessionの`<label>.json`または同stemのJSONが、当該PNGを指し、SHA・解像度が一致する場合にだけCapture receiptとして読む。別sequenceへ上書きされたlabel receiptは古いPNGの証拠に使わない。SHA不一致を拒否する。

Camera、Start／Step／Warmup／最終time、moduleReset、History policy、観測されたHistory layout／clock policyが一致すれば`matched-recorded`とする。世代番号自体は別Sourceで異なり得る。異なる条件は`different`、receiptや必要条件が欠ける場合は`unknown`。このtoolは比較SessionのGPU ACK・一般Simulation・照明を再認証しない。厳密な同条件Captureは既存`eng/render-session.ps1`の`capture`／`compare`を先に用いる。

後続の自動修正runnerは`review.json`と実A/Bを読み、具体的な不自然さに対する限定候補を作る。このtoolはSource変更・Reload受理・画像採用・rollbackを行わない。機械指標だけで参照品質へ到達したとして次工程へ進めない。
