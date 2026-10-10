# 参照品質Q0・Q1の最初の制作基盤と実Scene

2026-10-08、10.60。[参照品質ロードマップ](ocean-reference-quality-roadmap.md)に従い、波高の診断・指定、再現Camera、主波と細波の配分、砂／岩／木・雲を制作した。[公開契約](../spec/ocean-reference-quality-foundation-v1.md)。**Q0の波診断とQ1の初回制作を実GPUへ接続した段階**であり、Q0の全光学診断やQ1の参照品質受入、Q2以降の完成ではない。

## 変えたもの

- `OceanFftDefinition.MeasureSpectrum()`は所有する量子化済み係数からCPUで高さ・勾配のensemble RMSと安全包絡を返す。`OceanFftAuthoring.BuildForHeightRms`は意図したRMSに必要な既存`MaximumAmplitude`を解決するopt-in制作API。旧Build／seed／保存schemaを維持する。
- `ShaderTextureFootprint.MipLevel`を追加。FragmentのUV微分から明示mipを選び、寸法・意味・owner・Stageを検査する。砂／岩／木の128px Textureに実際に使い、細部が遠くなるとmip・Normal強度・Roughnessへ移行する。
- 任意の`IRenderLiveSourceInspection`とLiveの`--inspect-source`から、標準C#候補の数値と単位をJSONへ取得する。ホストはCompose／Cook／Device／Frameを呼ばない。有限mapのコピーと候補Dispose、未対応／非有限値／既存出力の拒否を接続する。
- Tidal Coveは未減衰高さRMSを約.04274mから**.18000000694m**へ変更し、深度visual taperのfullWaveDepthを2.4→.8mにした。全時刻HeightBoundは**4.550981m**、解決MaximumAmplitude **5.053993**。最終Choppiness **.02405121**／horizontal Lipschitz bound **.12000097**で逆写像の収束・残差・Jacobian guardを維持する。RMSは最終沿岸の実測波高でもGeometry boundsでもない。
- 微細波Normalの振幅を減らし、pixel footprintで消す有限帯域の傾斜分散をSunの反射roughnessへ補う。主波Geometryと同じdepth taperをfoamのworld逆写像へ渡す。
- 3種類の丸み・層付き岩Geometryと、砂／岩／木のmip付きAlbedo／Normal／Dataを再利用する。wetnessは同じCoast Historyから砂の色・roughness・Normalへ反映する。水／金属／発光はplain Material Programで不要なTexture fetchを避ける。
- 雲は同じdensity factoryを照明LUT／visible／reflectionへ共有。9つの房／塔、3scale noise、雲底の侵食を4 Nativeで制作する。Sun／Sky energy・既存16／8stepを揃える。
- `run.ps1 -View Beach|Shore|Offshore`と固定Timeを追加。通常の共有表示・Camera移動・必要時Capture・Live候補制作へ接続する。24Pass／4History、旧512KiB保存上限と既存Profile容量を維持する。

## 確認結果

原本は[artifacts/ocean-quality-q1](../artifacts/ocean-quality-q1/)。 [完了範囲・比較・回収JSON](../artifacts/ocean-quality-q1/completion.json)、[Source fingerprint](../artifacts/ocean-quality-q1/source-final.json)、[製品fingerprint](../artifacts/ocean-quality-q1/product-fingerprints.json)へ対応付ける。Source SHAはModule typeを含むので、Shore／OffshoreはBeachと異なる値になる。最終Live `product-v3`、Probe `probe-v2`、固定Shaderは本工程で生成した`fixed-shaders/a`。Buildは警告0／エラー0。

- 波のCPU18確認、footprintのCPU13確認passed。旧Build golden／target .16・.18・.20・zero／解決Settingsの再現／拒否／N256、Fragment生成・JSON復元・owner／寸法／意味／Compute・Vertex・混在Stage拒否を確認した。
- CPU-only Live診断は実Tidal Sourceと有限fixtureが成功し、Frame／Composeをthrowするfixtureを呼ばずに取得した。非有限scalar・未対応interfaceはexit1で拒否して候補Dispose、既存出力はexit2で拒否し原本hashを保持した。
- 最終Catalog **v58／21契約／30,085bytes**（JSON本文、改行別）。32KiB上限内。`pipeline.numeric-buffer`と`material.normal-mapping`から新API・制約・仕様を発見できる。Source診断の[波数値JSON](../artifacts/ocean-quality-q1/waves-v3.json)には同じ係数のRMS／bounds、Source SHAと単位を保存した。
- Beach固定Time5の16frame、Profile180、true NoProfile600、Shoreの移動1200frame（simulation20秒）、Offshore固定Time5の16frameを表示した。producer **1920×1080**、consumer **1440×810縮小共有Present**。全て通常表示の画像readback／CPU画像転送0。明示Captureは別枠。
- Profile179／NoProfile599／Shore1199回のCamera変更、4Historyはgeneration1のまま181／601／1201成功frameへ継続。全runでfailure／cleanupFailureなし、ALC0、consumer完了・共有outstanding0、native／allocation0、NT／export handle回収を確認した。NoProfileのproducer観測700／700、consumer23／23。独立資源寿命の総数へ他のrunと合算しない。
- 全180Profile frameでGPU時間は有限・非負。warm147点のstage合計とraw timestamp span差は最大約7.11e-15ms。GPU時間にはqueryのない共有copy末尾・consumer・物理scanoutを含めない。

## 実画面と品質の現在地

同じBeach Camera／Time5の[変更前](../artifacts/ocean-quality-q1/before-view-v3/consumer/aureole-16.png)と[変更後](../artifacts/ocean-quality-q1/after-fixed-v4/consumer/aureole-16.png)を保存した。対照は10.59のScene／Pipeline／ModuleコピーへCameraの初期位置・動きを合わせたもの。画素差を参照品質の点数にはしない。

[水際の実GPU動画GIF](../artifacts/ocean-quality-q1/tidal-cove-q1-shore.gif)は、1200render frameから12frameごとの100枚を取得し、960×540へ縮小した20秒の記録。[録画条件・Capture hash](../artifacts/ocean-quality-q1/recording.json)。補間や生成画像を使わない。CaptureとPNG保存を通常FPS測定に含めない。

主波の上下と輪郭は以前より読み取れる。規則的な細波の筋、沖の大きな色の境界、柔らかすぎる雲、単純な景観はまだ目立つ。3視点だけで一般品質を完成としない。水際の動画はsolverの遡上3回を確認したものではない。

| 参照ロードマップの品質項目 | 今回の観察段階 | 次の不足 |
|---|---|---|
| 波形 | 機能表示、主波の輪郭改善 | 帯域／方向・波群、強いchoppy形状、浅水化と非対称な波頭 |
| 岸の動き | 遡上・引き波は未成立 | dry側の水位／厚さ／flow、薄い水膜と接触線 |
| 泡 | 既存fieldの機能表示 | 微細模様、crest生成・流速による伸長／分裂、白い崩れ |
| 光学 | 屈折・吸収／Sun・Sky反射の機能表示 | 色境界の切り分け、実Scene反射、caustics、donor／receiver guide一致 |
| 材質・景観 | 3素材と岩形状の機能表示 | dominant面切替のseam、岩壁・浜の細部、景観構成 |
| 空と照明 | 共通Sourceの機能表示 | 雲の明暗・輪郭／step・LUT解像、露出と空色の仕上げ |
| 水中と横断 | 連続横断は未成立 | 同波の裏側／exit・部分水没・TIR、海底の集光 |
| 動画安定 | 20秒の移動とHistory継続 | 細波appearanceの前時刻guide、一般ちらつき／残像と長期評価 |

「説得力あり」「参照と同系統の品質」は今回認証していない。

## 費用

通常runは周期Capture0、最初の32frameと明示Capture frameを外す。対照`before-profile-v2`と新`after-profile-v1`は**同じproduct-v3／固定Shader／Beachの同じCamera path／固定animationStep1/60／各180frame**。Sourceの波・素材・雲が異なる。温度・他processのCPU負荷を制御した最適化実験ではない。

| 条件 | warm点 | GPU全区間 中央値／p95 | host Draw 中央値／p95 | reply間隔 p95 |
|---|---:|---:|---:|---:|
| 変更前 Profile180 | 147 | 10.0304／12.1953ms | 16.6665／28.6538ms | 33.5156ms |
| 新構成 Profile180 | 147 | 10.8393／13.0972ms | 13.9803／16.6588ms | 19.1020ms |
| 新構成 true NoProfile600 | 567 | 未取得 | 13.5081／19.5270ms | 21.7532ms |

GPUの品質追加費用は中央値約**.81ms**／p95約**.90ms**増加。host対照のばらつきが大きいため、host改善率や純粋な最適化率を主張しない。NoProfileの566隣接reply区間は137区間が16.667ms超、最大55.9123ms、観測throughput **62.0949FPS**。平均60超でも安定60／長期／scanoutは未達・未測定。

新構成の主なGPU中央値は反射**2.3992ms**、可視雲輸送約**1.7402ms**、雲合成約**.3635ms**、Temporal resolve約**.7096ms**。GPU p95約13msという設計目安も僅かに超えるため、雲・反射の品質／費用配分、低解像度反射雲、Temporal／出力帯域の優先候補を維持する。

producer台帳native peak **833.31044MiB**、consumer別peak **33.22266MiB**。10.59から新Texture／Mesh等の容量を増やしており、メモリ削減成果とはしない。論理budgetと全native peakを区別する。

## 失敗候補と残務

初回のReflectionはNative宣言上限32を超えたため、未使用の分散宣言を外し、距離roughnessと有限帯域補正を1つの公開Nativeへまとめた。上限を増やして通さない。

18房の雲候補はSlangのスタック不足でCookに失敗した。生成Sourceを同じ`authoredMain`で独立再実行し、exit **0xC00000FD**を確認した。9房を3つずつ評価する式へ縮小して成功。Compilerがstderr／stdoutを出さない失敗でも終了code・entry・stage・Source名を返す診断を追加した。失敗原本を保持し、失敗候補を採用しない。誤ったhelper entryでの手動呼出しは非代表の診断として明記し、成功証拠に使わない。

沖の色境界は未検証の原因候補を記録する。最優先はwaterの二値air-side mask（FFT由来の補間Normalのfacingと実triangle前面の差）、次に屈折donor Depth／validityからMaximumOpticalPathへ飛ぶfallback。砂／岩Textureは水Materialへbindされていない。active mask／facing／confidence／fallbackValid・光路を公開C#の診断構成で分け、静止画だけで原因を確定しない。

次は**色境界の診断・修正→Q2の遡上→薄い水膜→引き波**。同じsigned terrainと水位／厚さ／flow／接触fieldからGeometry・foam・wetnessを作り、既存Compute／Material／Historyへ接続する。Q1の色境界と前時刻appearance guideを先に切り分け、強い波や新fieldが症状を増幅しないようにする。沿岸recipe近似とSWE solverの選定・不足する一般Resource契約はロードマップに従う。

Q0の岸接触・光学成分の全診断、Q1の最終波群／帯域と景観・Sky仕上げ、SSR／caustics／水面横断、全品質のConsole／大容量owned保存、Native全GPU／SDK／他Target、LLM制作評価／全旧回帰／CI／正式保存点は後続。現在checkoutの描画overlayに対する確認で、純mainや全依存snapshotの認証ではない。
