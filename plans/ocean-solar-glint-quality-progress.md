# 10.97：太陽反射の角度接続と中間の解析波

2026-10-10。Tidal Coveの太陽反射を公開C#のShader／Pass構成で修正した。近景・遠景の直接Sunへhalf-angle Fresnelを接続し、CameraLodの共通8modeへ一本の3.2m解析波を選択する。完成した参考画質とはせず、白帯・輝点の規則性と光学応答の残務を保持する。[制作契約](../spec/ocean-solar-glint-quality-v1.md)／[制作順](ocean-reference-appearance-plan.md)。

## 実装

従来は `D*G/(4*N·V)` の直接SunとSkyを同じincident radianceとして渡し、後段WaterSurfaceで `F(N·V)` を一回掛けていた。直接Sunのmicrofacet項には `F(V·H)` が必要なので、Sun kernelだけへ `F(V·H)/F(N·V)` を掛ける。後段との積は `F(V·H)*D*G/(4*N·V)` となる。比は1を超え得るためsaturateしない。Sky、SSR、Cloud散乱、泡照明、Filmと泡のcoverageは同じ契約を使う。

`WaterIndexOfRefraction=1.333f` をWaterSurfaceOptionsと両Sun kernelへ供給する。遠景の受け側Fresnelも同じ生成関数を使う。実Cookのf0はfloat32の `.020373184`、二つのSun式は518文字／44括弧で、4引数・Native数は増やさない。near shared Normalと同視線を使い、太陽・露出・Shadow・Sky・physical solar variance floorは維持した。有限Sun diskの厳密積分ではない。

`-SolarReflection Auto|Legacy|Microfacet` を追加した。AutoはReference SurfaceでMicrofacet、Legacyは旧式、Underwaterの明示Microfacetと未知値は拒否する。Inspectに選択、IOR、bridgeの有無を出す。通常制作は公開C#から同じShader、WaterSurface、SSR、Cloudを構成し、エンジン専用Sample分岐や新APIを追加しない。

Reference／Bands／CameraLod／Microfacetだけ、先頭modeを1.85mから3.2mへ置換した。方向・位相・raw power比4%、残る7modeを保ち、同じimmutable spectrumからheight／gradient／Hessian／rate、Geometry、Normal、反射、集光を生成する。分散roughnessは新しい露光・filter損失から更新する。Fixed／CameraHeightfield、旧Sun、Legacy／Coherentは旧bandを選ぶ。

総raw `Σs²` は約.006122、独立位相のensemble勾配分散 `.5Σs²` は約.003061である。比はbridge4%／middle6%／fine90%。実Inspectの最大高さ21.643508mm、近景height bound13.896718mm／rate bound.083926m/s、近3／中1を確認した。遠景ではbridgeがaxis Nyquistを通るが、C2 windowを0にする作者政策でGeometry追加0。局所FFT2〜4m、連続spectrum、遠景Depth／Motionは実装していない。

## 製品と限定確認

最終は[stage-v3](../artifacts/ocean-solar-glint-quality/stage-v3/freeze.json)と[実行条件](../artifacts/ocean-solar-glint-quality/coastsun-v3/run-conditions.json)、[集計](../artifacts/ocean-solar-glint-quality/summary-v3/summary.json)。24入力／16C#の6入力を変更し、受理済み10.91のEngine／Live19製品と233入力の製品receiptを再利用した。Source hashは `8cae7264fc7f56ebc5778e085fe1c2ae1ad7f49cf7ba02f0c6fe08d151928163`。Live Compile1331.6ms、Inspect1271.8ms、error0。Engine／SDK／全root Buildは行っていない。

Sun補正単独はstage-v1／coastsun-v1、bridge前のidentity tagを固定したstage-v2はCPU Inspectのみ。古い記録を後発Sourceへ読み替えない。[Sun独立数式とSource10群](../artifacts/ocean-solar-glint-quality/cpu-v1.json)、[bridgeの差分4群](../artifacts/ocean-solar-glint-quality/cpu-bridge-v1.json)はPythonモデルとSource確認で、C#実行／GPU oracleではない。最終[Legacyのauthor Inspect](../artifacts/ocean-solar-glint-quality/legacy-inspection-v3.json)は新規4scalar・1metadataを除いて旧24入力の同条件結果と一致。LegacyのGPU／IR／pixelsの完全一致は今回の認証に含めない。

[Sun単独の実Cook比較](../artifacts/ocean-solar-glint-quality/cook-v1.json)は25Cook／29IRの3Native式だけを変更。bridgeの実Cook差分は[専用監査](../artifacts/ocean-solar-glint-quality/bridge-cook-v3.json)へ記録する。最終max3256nodes／32Native／8resources、24作者Pass／4History世代1、通常Low25 PSF、Texture・Buffer・Pass・Historyの追加0を維持する。旧成功suiteを再実行せず今回差分を確認した。静的読取数や監査件数をGPU実fetch／画質の成功率へ読み替えない。

実1080p producer／1440×810 scaled FIFO共有720Present、Camera719変更、通常imageReadback／CPU画像転送0、producer802資源とconsumer25資源・各9共有handle・process handleの正常回収を確認した。明示Captureは通常表示の転送0とは別経路。

## 費用と実画面

warm30frameと明示Capture frameを除く同じ632件。GPU stageは共有publication copy／Presentを含まず、Capture近傍と独立runの揺らぎを含む。

| 条件 | GPU stage median／p95 ms | Reflection median／p95 ms | Draw wall median／p95 ms | First Present ms |
|---|---:|---:|---:|---:|
| 10.96 baseline | 17.522976／18.156032 | 1.583616／2.036736 | 26.5483／42.1351 | 191015.1923 |
| 10.97 Sun補正だけ | 18.649456／19.704128 | 1.609728／2.881536 | 22.34665／27.785 | 130199.1666 |
| 10.97 Sun補正＋bridge | 18.686368／19.611744 | 1.624576／2.685952 | 22.8695／31.2235 | 113683.7834 |

producer native peakは全候補859,700,048bytes、consumer34,836,480bytesで同量。Lens medianは両10.97候補.700416ms。bridge追加の全GPU中央値は補正だけに対して約.037ms増、Draw p95は悪化した。10.96との全GPU差をSun式だけの費用と断定せず、高速化／安定60FPSの認証にしない。初回準備の大きい待ちも残る。

[同clockの6秒・5fps比較](../artifacts/ocean-solar-glint-quality/comparison-v3/comparison.gif)は左10.96／右10.97。[12秒の実録画](../artifacts/ocean-solar-glint-quality/summary-v3/preview.gif)／[最終全景](../artifacts/ocean-solar-glint-quality/comparison-v3/current-full.png)。実PNGの配置・縮小・GIF化だけで、合成Scene／フレーム補間は使わない。太陽の画面位置、青空、Camera、Sun28°、露出、PSFを同条件にした。

遠景の白帯は弱まり、bridgeは共通波面の不足帯域へ接続できた。一方、近景の白く潰れる峰と規則的な輝点列は残り、今回を大小の自然な輝点分裂・時間品質の完成としない。bridgeの画質効果は小さく、大幅な見た目改善率は作らない。5fps Captureで60fpsのちらつき／残像解消を認証しない。

次は太陽反射の残る白い峰を、Tone前HDR・反射単独・PSF前後で切り分け、局所FFT帯域／directional footprintと光学応答を必要性順に制作する。雲sampling／Temporal、泡の自然破断とFilm筋、参考品質、完全owned8MiB、安定60、Native／SDK／他Target／全rootは残務として維持する。

再現は `artifacts/ocean-solar-glint-quality/run-candidate.ps1 -Stage stage-v3 -Name <fresh-name> -Frames 720 -Profile`。同じ受理済みProduct／Shaderを使い、既存出力を上書きしない。
