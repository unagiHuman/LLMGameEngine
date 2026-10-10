# 中間波長・細波の帯域整理

2026-10-09、10.80。10.79の共通波面・描画頂点の集光参照に続くB1の帯域制作、実装・限定GPU確認済み。[公開C#の制作・filterと時間契約](../spec/ocean-wave-bands-v1.md)／[六工程ロードマップ](ocean-brushup-roadmap.md)。B1全体・参照映像品質の完成と区別する。

## 実装

- 主FFTの2〜24mと従来細波の約6〜85cmの隙間を、8slotの再配分で補う。新Bandsは1.85m〜6.5cm、同風方向の広がり、固定phaseと同clockを使う。旧Coherentの全勾配分散.003061を維持し、中間帯域10%／細波90%。旧Coherent／Legacyを比較入口として保つ。
- Normal・反射lobe・Coarse／Near集光・Temporalは同じ係数を使う。露光と空間filterで消失した分散を反射roughnessへ渡し、用途別保持分をInspectで取得できる。
- Bandsの集光maskは1.25のNyquist余裕を置く。parameter格子の変形に対する限定的な安全余裕で、任意Jacobianの保証ではない。
- Geometry height、泡生成／輸送、FFT rate proxyは変更しない。新Pass／Buffer／Historyとエンジン内部のSample分岐を増やさず、ゲーム側公開C#だけで制作する。
- 仮想細波の正確な固定world XZ height rateをCPU診断へ追加。水粒子速度や権威ある物理へ転用しない。

## 確認と原本

`artifacts/ocean-wave-bands/`に凍結Source、CPU inspection、実GPU／共有表示の原本を保持する。実行エンジンは10.79の`product-live-v2`を再利用し、不要なエンジンBuild／全回帰／SDKを繰り返さない。

Source-v1の`coherent-sharp`はmargin追加前の予備履歴。確定した旧新比較にはSource-v2の`coherent-sharp-final`と`bands-sharp`を使う。

CPU Bands59／Coherent56／Legacy56確認passed、各Warning／Error0。独立係数oracle差0、空間／時間有限差分は許容内、全勾配powerの閉包最大誤差7.36e-11。height包絡.0182813mはfilm dry separation .025m未満、slope .209562、height rate .177468m/s。height ensemble RMS5.605mmで、旧Coherent4.444mmより中間波長の高さ成分が増える。全勾配分散.003061は保持する。数値一致を参照映像品質やGPU出力全体の認証へ読み替えない。

同Source-v2／同凍結ProductのTime6・Clearwater浅瀬、Sharp／FineWave／Camera固定各120を比較した。Geometry301,088bytes／75,272float wordsのPosition・Normal・UVは全bit一致。mappingは変更され、最大残差は旧.715284→Bands.728231mで1m/axis以内。通常画像readback／CPU画像転送0、作者24Pass／4Historyと同native定常858,060,848bytesを維持した。

| warm seq20〜120、101sample | Coherent | Bands |
|---|---|---|
| 全GPU span 中央値／p95 ms | 20.168928／21.040128 | 20.086880／22.438368 |
| host Draw 中央値／p95 ms | 23.2358／28.2467 | 23.7745／29.5124 |
| mapping 中央値ms | .108544 | .108544 |
| density 中央値／p95 ms | .721920／1.289600 | .720896／2.475840 |

中央値の費用はほぼ同じだがp95は悪化した。今回は帯域品質候補で、高速化や安定60達成と扱わない。densityの実行コードは旧新hashで別確認し、入力変化と実行ばらつきの費用は後続へ残す。

NearのTime6・8frameも受理、Coarse／Near最大残差.734892m以内。Offshoreの最初の120は`FixedTime6`がCameraと波clockを固定していたため、固定履歴として保持する。実移動は`bands-offshore-moving`、FixedTime省略・AnimationStep1/60・Reflection Temporalの120frameで確認。Camera119変更、4Historyは各generation1／frame121で保持、最大mapping残差.777269m。全5runが通常画像転送0／Present完了／両process・discovery・NT/export正常回収、ALC0だった。producer1920×1080／Swapchain1440×810 scaled、短い2秒clockのsmokeで、scanout1080／長期60／一般動画品質の認証ではない。

固定Time6の旧実頂点から全18,432三角形を診断し、水平det最小.992395／軸L1 stretch最大1.009609、Coarse／Near領域最大1.005184を確認。Bandsの許可modeに対する実Jᵀkの各軸最大はCoarse18.7211<25.1327、Near28.6040<50.2655rad/m。1.25の余裕と整合する固定Sceneの観測で、任意形状・全時刻のproofではない。

原本：[比較JSON](../artifacts/ocean-wave-bands/comparison.json)／[最終完了receipt](../artifacts/ocean-wave-bands/completion.json)／[実Shader予算とhash](../artifacts/ocean-wave-bands/shader-budget.json)。[新Bandsの実1080p画面](../artifacts/ocean-wave-bands/bands-sharp/consumer/aureole-120.png)と[旧Coherent](../artifacts/ocean-wave-bands/coherent-sharp-final/consumer/aureole-120.png)を同条件で保持する。

実Cookは限定3run各26 IR entry／32 SPIR-V製品のbyte hashを照合。Sharp旧新のGeometry／Coast／DensityはIR・SPIR-Vとも同一、Near densityも前工程と同一。最大ShaderはSharp3256node／32Native／8resource、Near2747／32／8で既存上限内。lowered GraphはExtended96上限で受付成功、正確なResource数はこのreceiptへ未exportとして区別する。densityのp95悪化を同Shaderであることだけから解消済みとしない。

## 次

近景格子が解像できるheightと残余Normalを分け、旧成功頂点Motionへ接続する。Geometry／CoastのNative31／32制限を確認し、既存channel抽出の型付き演算への整理などで予算を確保してから追加する。主波の正確な時間微分とcontact／flow resultもB1残務。B2の泡年齢・物質座標へ進む際は現4Historyのpackingと費用を先に見積もる。

全海の輪郭、連続PSD、一般clipmap、breaking、水中交差／TIR、航跡／spray／浮力、owned8MiB保存、長期60、他Targetは完成扱いしない。
