# 統合泡の多孔性・白面・孔縁の改善

2026-10-15。**現行v8。v9は画質退行で不採用として復元。画質は未受理。** 広い白面の平板感、角張った孔と薄片を改善し、近景・遠景で波の進入から引き波・残留まで確認する工程。以下のv1〜v9は候補別の履歴で、後続候補の完成を意味しない。

## 現行v8の変更と保存点

[v8凍結入力](../artifacts/tidal-foam-porosity-20261015/candidate-v8/receipt.json)は32入力、Source SHA `d4acd76fa5b19253ff3d8bee8db73ac494e365fe0b92400953722a573118819a`。新runtimeはRendering／Vulkanの限定Build各1、計2 component（4.171秒／7.726秒・警告0error0）、DLL／PDB計4fileを更新し19fileを同byteで再利用した。全workspaceの未関連変更や最新mainを一括Buildした製品ではない。[公開row atlas API](../spec/render-buffer-layered-rows-v1.md)と[実DLL CPU31条件](../artifacts/tidal-foam-porosity-20261015/core-cpu/result.json)は数値・保存契約の検査であり、実画質の認証とは分ける。

- 出生時の弱い裾が高密度へ膨らむ式を修正し、枝の支持と薄い／古い部分の共通排水を調整した。輸送済み泡をworld固定模様で再切断しない。
- 同じHistoryに密度・体積・年齢、実水面／速度、流送material chartの3slotを保存。新生泡は出生位置から、残留泡は既存donor chartから始める。出生と残留を一つのchartへ密度比で混ぜる近似であり、個別cohortの厳密な輸送ではない。
- 現在場の同じ連続HをGeometryと光学へ使用。source三角形内を共有midpointの4面で支持し、密度境界をピクセルで復元する。浅水／急勾配のprimitive guardと重複coarse patchのcollapseは保持する。このguardは不自然な橋を抑える一方、格子に沿う欠落を残す。
- 流送chartを読む二帯域の不等cellで小孔を構成し、歪みが強すぎる部分では特異値・向き・conditionを使って平均coverageへ戻す。長いwireを抑える一方、平均coverageへ戻った領域は平板／灰Filmへ寄る。これを自然な細泡の完成とは扱わない。

512×256×3 RGBA32Floatのcurrent6MiB＋History double buffer12MiB、論理payload計18MiB（旧比+6MiB）。資源／Pass／Historyの個数は増やさず、旧512固定extentの上限とbyte／Backend資源予算を維持した。MaterialはNative32／5resource、Geometryは6tile各64,512頂点／193,536indexの既存枠を維持。NoProfileの作者clock .04秒による記録は実測25FPS／60FPSを意味しない。

v5の初回Geometry拒否とcleanup警告、v7のNative式容量拒否は失敗原本として保持する。v6で非2冪atlasのrow境界へ僅かな内向きguardを設け、v8で歪み計算を型付きGraphへ分割した。guardや容量上限を緩めて成功扱いにしていない。

### 最終の実行・観察結果

[最終集約](../artifacts/tidal-foam-porosity-20261015/final-run-summary-v8.json)は3runでpassed、current production32入力／runtime23製品が凍結v8に一致。固定近景375＋固定遠景375＋近→遠250の計1,000実Present、Captureは各frameの1920×1080、共有Game Viewは1440×810。作者clock .04秒で近遠各15秒・移動10秒、実測FPSではない。5Historyは初期validation Drawを含め近遠各376／移動251completed。通常表示の画像転送0、終了3runのproducer／consumer／共有slotとhandleを回収した。

近遠は同cold clock列・照明／描画条件で、最終の実Atlasとtile4 Geometryがbyte一致。Atlasの有限性、C/M/ageの結合bounds、速度2m/s上限、chartの有限／域内、tile4の64,512頂点・単位Normal／XZboundsを確認した。これは最終の当該tensorに限定し、全frame全tileの形状や自然さを保証する検査ではない。

実画像は[最終観察メモ](../artifacts/tidal-foam-porosity-20261015/visual-review-final-v8.md)。[近景15秒GIF](../artifacts/tidal-foam-porosity-20261015/near-v8-motion/motion-review/wave-continuous.gif)／[遠景15秒GIF](../artifacts/tidal-foam-porosity-20261015/far-v8-motion/motion-review/wave-continuous.gif)／[距離移動10秒GIF](../artifacts/tidal-foam-porosity-20261015/distance-v8-motion/motion-review/wave-continuous.gif)は実PNGの縮小・符号化で、生成／補間frameなし。近遠それぞれ全13枚、移動全9枚の連続contact sheetとnative代表を観察する範囲をメモへ記す。自然な泡としては未受理。広い灰白面、白いV字筋、青い角壁、孤立したcell網、薄片・空白、波に覆われる際の急な見え変化が残る。NoProfileのためGPU速度／60FPSも未認証。工程1を継続し、部品化／自動画像修正を完了扱いにしない。

`demo-v8-window` はScene camera／実clock／FreeCameraありで起動し、[実行中1849Presentの観測](../artifacts/tidal-foam-porosity-20261015/demo-v8-window-observation.json)と[1847frameの診断Capture](../artifacts/tidal-foam-porosity-20261015/demo-v8-window/consumer/aureole-1847.png)を保存した。通常時CaptureEvery0、初期8frameと明示した診断Captureだけを保存。WASDで移動、右マウスを押しながら視点操作、SpaceでPause、Fで作者Cameraへ戻す。実行中のwindowの資源は所有中であり、前記の終了3run回収とは別。操作・現行Source／runtime・残務は[最新保存点](../artifacts/tidal-foam-porosity-20261015/latest-checkpoint.json)。再起動例：

```powershell
& artifacts/tidal-foam-porosity-20261015/run.ps1 -Name demo-v8-window-next -Stage candidate-v8 -ShoreView Scene -Frames 0 -CaptureEvery 0 -AnimationStep 0
```

新しいrun名を使用し、既存の実行中demoを通常終了してから起動する。今回commit／pushは行っていない。

**v9は画質不採用。** [v9保存点](../artifacts/tidal-foam-porosity-20261015/candidate-v9/receipt.json)ではprimitive guardを撤去し、pixelA＋seatAgreement（2〜10mm）へ移した。nearの170〜176frame、特に[175frame](../artifacts/tidal-foam-porosity-20261015/near-v9-motion/consumer/aureole-175.png)でv8にはない大きな青灰のfin／三角壁が露出した。[v8同frame](../artifacts/tidal-foam-porosity-20261015/near-v8-motion/consumer/aureole-175.png)とのnative直接比較により退行と判断し、Authoring／Materialを凍結v8のbyteへ戻した。近景375frameのうち337frameでPNG差があり、最大差の175frameは105,564pixel（画面5.09%）。これは差分面積で、品質得点ではない。v9のGPU成功は画質受理としない。

### 残っている原因と次の制作範囲

新方式でも、図形と輸送の二つの解像度を分けて考える必要がある。近景の密度場は約1.875×4.167cm、support面は約5.36×8.33cm。pixelの曲線境界は密度補間の角張りを弱められるが、細孔の実壁・陰影・面外の厚みをGeometryとして作るものではない。急なseat変化ではsupport補間と実seatの誤差があり、pixel判定だけへの移行では橋を防げなかった。実seatの連続patchごとのsupportが必要となる。

chartの圧縮・折返しをfilterした領域は、解像できない白黒を平均Cへ戻すため灰白い連続面になる。v7の出生座標結合で新生泡が古い歪みを丸ごと継承する点は直したが、一つのchartへ新旧を混合すること自体が歪み・位相変化を生む。これ以上、固定noiseを足したり平均alphaを下げたりして自然な破断の完成としない。次は実際に悪化する進入／引き波の時刻を対象に、流れの圧縮・面積変化に整合するC/M輸送と、局所の出生世代・chartの連続性を改める必要がある。

大きい巻き波の複数面・剥離／着水は、topmost水面をseatにする現在の浅い2.5D層では扱えない。独立した3D状態の追加は別工程。今回のGPU起動成功や有限性・回収を、全水際の可視被覆、参考品質、自然な動き、安定60FPSの達成へ読み替えない。

基準は[前工程のEulerian泡](tidal-foam-eulerian-progress.md)の `candidate-v16`。密度・厚み・年齢と速度をworld固定のHistoryへ保存し、その現在場から形状を作る構成を継承する。前工程の完了記録や局所的な機能確認を、今回の画質受理へ付け替えない。

## 対象と保存点

- 新task：`artifacts/tidal-foam-porosity-20261015`。
- 凍結候補：`candidate-v1`、Source SHA `c73ae37015110aac427faacc0e294aa4417dcdc2d0e8430b2b0f49c4160834ed`。入力とruntimeの対応は[候補receipt](../artifacts/tidal-foam-porosity-20261015/candidate-v1/receipt.json)に保存。
- **v1凍結時はEngineBuild0／componentBuild0。23runtimeを同byteで再利用。** 後続の三slot対応は[新runtime receipt](../artifacts/tidal-foam-porosity-20261015/build-layered-rows-v1/runtime-receipt.json)へ分けて記録し、前工程のBuild履歴を付け替えない。
- 実写比較の対象と取得上の制約は[今回の比較メモ](../artifacts/tidal-foam-porosity-20261015/reference-review.md)を参照。

## 基準場で分かったこと

v16近景runの最終約15秒の実Stateを、非一様格子の実面積で集計した。[定量結果](../artifacts/tidal-foam-eulerian-20261015/state-density-audit-v16/result.json)。これは一時刻の生の場であり、Geometryの適用制限・輪郭処理・光・合成後の画面面積ではない。

| 生の `C > .32` の領域 | 全world領域 | 近景patch（X −6〜0m、Z −2〜6m） |
| --- | ---: | ---: |
| 面積 | 43.963m² | 5.181m² |
| 密度Cの中央値 | .560 | .523 |
| 厚みHの中央値 | 7.676mm | 4.094mm |
| 年齢の中央値 | 1.784秒 | 2.692秒 |
| 既存の正面光学式でalpha > .99となる面積比 | 97.28% | 91.35% |

密度が全域で1へ飽和しているわけではない。それでも数mm以上の厚みと現在の光学式の組合せで、広い領域がほぼ不透明になる。白さだけを下げると灰色の膜へ戻る懸念があるため、出生時の密度・厚みと、輸送後の薄部の消散を揃えて修正する。

旧出生式はnetwork値を指数doseの中へ入れていた。濡れ遷移一回でnetwork=.05でも新密度約.330、.10で約.551となり、弱い裾まで輪郭閾値.32を超える。線形補間による輸送の拡散と、面積の膨張・収縮を扱う連続式がない点も残る。今回の候補はsourceと排水を絞って変更し、流体solverの全面変更は行っていない。

## 候補のsource・dose・排水

出生模様は現在の濡れ進入にだけ使用する。輸送済みの泡へworld固定の孔模様を後から掛け直さない。

1. 解析勾配付きnoiseの二帯域を2.3／5.0へ調整し、level-setから距離を求める主網と枝を合成する。主網の幅は約7〜13cm、枝は約8〜13cm。near fieldの約1.875×4.167cmの標本間隔に合わせ、解像できない微小孔を増やす方式を避ける。
2. 正の濡れ変化 `max(Δwet, 0) / max(dt, .0001)` を、出生機会の秒あたりdoseとして保持する。密度の目標を別に `Ctarget=.90×network` とし、追加量を `max(Ctarget−Csurvived,0)×(1−exp(−8×dose×dt))` とする。弱いnetworkの裾が指数の応答だけで高密度へ膨らむことを抑える。引き波・同じ濡れ状態では新規供給しない。
3. 出生厚みは強い主網で約10〜12mmを保ち、枝と裾を約2〜4mmへ下げる。先端の厚みを全体的に失わせず、疎な支持まで厚い白面にしない。
4. 流送済みの厚み・年齢・密度から、薄い・古い・疎な部分へ緩やかな追加排水を与える。coverageと体積へ同じ追加減衰率を使い、厚み上限と年齢momentの整合を保つ。現在worldのnoise値が0でも、そこへ流れてきた既存泡は出生判定では消さない。

Stateの有限性・体積／年齢の上限、同clockの保持、cold／巻戻し／大きなgapのreset、境界外donorの消去は維持。速度は前工程の慣性・水面勾配・摩擦による輸送を継承し、前線の移動速度で代用しない。これは既定波面に駆動される限定的な沿岸運動モデルであり、波と相互作用する完全な浅水流solverではない。追加History／Native宣言はない。

## CPU上の分布比較と限界

[source・排水fixture](../artifacts/tidal-foam-eulerian-20261015/packing-fixture-v17/result.json)と[対象式の保存](../artifacts/tidal-foam-eulerian-20261015/packing-fixture-v17/source-expression-snapshot.json)に、濡れ遷移doseの分割、既存泡の保持、厚みと減衰の境界条件を残した。下表は近景平面を一回濡らす数学上の比較で、前Historyなし・f64計算。実GPUのhash一致や動画品質を示すものではない。

| 一回の濡れ遷移後の標本比率 | 旧v16 | 新候補 |
| --- | ---: | ---: |
| `C > .32` | 33.09% | 36.59% |
| `C > .8` | 30.61% | 17.82% |
| 厳密な出生0 | 64.91% | 56.67% |

高密度部は減る一方、細い網の支持が増え、占有率と厳密な0領域は逆方向に変わる。**白面の面積が減ったとは言えない。** 新候補の出生部の厚みは10／50／90百分位で約2.01／9.14／12.00mm。実際に孔を保つ接続網になるか、別の密な白帯になるかはGPU画面と連続動作で判断する。

## v1の実最終場と、枝の接続修正

`near-v1-motion` の375frameが終了し、最終clock `14.999987602233887` の実Atlasを旧v16と同じ非一様面積・閾値で比較した。Camera／step／frame数／runtimeは一致し、World下半分はbyte一致。[実Atlas](../artifacts/tidal-foam-porosity-20261015/near-v1-motion/user-buffer-shore-foam-field.f32le)のSHAは `4c72997ffcfaf6e456edce503cfffc1f8877da86392d7ad3f48cb8201261aa23`。

| 最終時刻の近景patch | 旧v16 | v1 |
| --- | ---: | ---: |
| `C > .32` の面積 | 5.181m² | 3.234m² |
| 積分C | 4.427m² | 4.137m² |
| 積分体積 | 21.89L | 18.90L |
| `C > .1` の面積 | 11.24m² | 15.25m² |
| `C > .32` のH中央値 | 4.094mm | 4.041mm |
| 同C中央値 | .523 | .418 |
| 同年齢中央値 | 2.692秒 | 2.208秒 |
| 生の4近傍連結成分数 | 35 | 73 |

近景は一様に薄くなったというより、密度が低い領域へ広がり、閾値未満となって接続を失う傾向を示す。全worldでは `C > .32` 面積43.96→33.91m²、積分体積403.75→224.20L。これは最終一時刻の場の比較であり、全動作で同じ変化が起きるとは言わない。

新Materialと同じ正面cap式を両fieldへ適用すると、近景のalpha中央値は.489→.359。現在の式はalphaがCを超えないため、低密度化が灰色／青い薄部へ寄る要因にもなる。輪郭AA・面の向き・shallow適用・実合成を除いた診断値であり、実画面pixelのalphaではない。Rootのnative100／180／375frame観察では、plateは小さくなったが灰色／青い三角片と孤立した丸patchが残り、網の連結は不足。画質は未受理。

次のv3準備では、sourceの**fine branchへ掛けていた `smoothstep(.47,.63,coarse)` だけを除去**した。主網とfine網の理論交点 `coarse=fine=.5` では旧gateが約.092、枝単独の目標Cが約.062しかなく、主網の外へ続く枝が途切れる懸念がある。枝を `.75×fineRidge` のまま接続し、出生時の網をつなぐ。すでに流送された泡をnoiseで再配置・再切断しない。

一回の濡れ遷移のf64診断では、最大連結成分の占有点比率82.26→97.59%、`C > .8` の比率17.82%は不変。一方、`C > .32` の支持36.59→51.80%、厳密な出生0は56.67→40.44%となる。**接続が増す代わりに白帯へ戻るリスク**を残す。出生部Hの10／50／90百分位は約2.38／4.50／12.00mmで、これは式を変えず枝の支持を増やしたことによる分布差。

Source照合ではv1の上半分との差がこの一式だけで、変更Nativeは `shoreFoamBirthNetwork` のみ。周波数・metric幅・出生H式・速度・clock／reset・排水は一致、Native追加0・History追加0。Geometry部は別担当の変更で、このsource修正では編集していない。v3の凍結・実GPU結果はこの追記時点で未確認。

## 三slotの流送chartとv7の出生結合

v5から同じHistoryのAtlasを `LayeredRows(512,256,3)` へ拡張し、State／World／material chartを保存した。新runtimeはRendering／Vulkanの限定Build各1、計2component、4製品ファイルを変更して他19製品ファイルを再利用。[v6保存点](../artifacts/tidal-foam-porosity-20261015/candidate-v6/receipt.json)に対応を保持する。

v5は初回validation後、実frameのGeometry検査で停止。`/768` のreciprocal最適化を模したf32演算では、State最終rowからWorld先頭rowへの約1.53e−5の混入を再現した。v6でlogicalYを[.001,254.999]へ制限し、slot内だけの微小補間とした。[CPU境界検査](../artifacts/tidal-foam-porosity-20261015/slot-border-fixture-v6/result.json)は各slotの全tap分離を確認。数値のState guardは緩めていない。実v6近景375frameは終了し、failure／cleanupFailureはnullだが、細泡の伸びた網・線が残り画質未受理。

v6最終15秒のchartを非一様world格子のbilinear cell中心で微分すると、近景の有効C>.32領域ではsigma最小値中央値.0415、condition中央値22.19、sigma範囲[.5,2]外96.46%。若い泡にもすでに変形した古いchartが渡っていた。これらは一時刻の場の集計で、全frameや実screen pixelの統計ではない。

v7準備では、chartの通常advanceを泡の出生・残留へ接続した。`retained=survival.x`、`birth=injection`、`Ctotal=retained+birth` を使い、empty（Ctotal<=1e−5）はcurrent world point、非emptyは `lerp(donorChart, point, birth/max(Ctotal,1e−6))`。新規出生だけなら現在のworld座標から始まり、残留だけなら既存chartを流送する。cold／巻戻し／gap、Pause、域外donorの分岐を保持し、任意時刻のseed交換は行わない。retainedとbirthはFloat2へまとめ、既存dtのfinite検査を保った8引数とした。State C／体積／年齢・速度・source・排水はv6同一、Native／History追加0。

これは**一つのchartへ出生と残留の座標を混ぜる近似**であり、二つの出生cohortと各位相を厳密に保存する方式ではない。混合部の微細形状の変化と、長く輸送されたchartの歪みは引き続き実動作で確認する。CPUで新規出生／残留のみ／混合／empty・clock／境界の式を確認したが、v7のGPU・近遠画質はこの追記時点で未確認。

## v1時点の確認引継ぎ（履歴）

v1近景の実行と上記最終場の比較を行った。全frameの近遠動作と、後続候補の結果は個別に追記する。

| 確認対象 | 状態 |
| --- | --- |
| 固定近景15秒・全frame／native等倍での孔縁と厚み | v1実行終了、native抽出観察で欠陥あり。全frame画質の受理なし |
| 同条件の遠景15秒・全水際の見た目 | 未確認 |
| 短い距離移動での輪郭・filter・Temporalの接続 | 未確認 |
| 進入→着水→引き波→残留／切断の連続動作 | 未確認 |
| 実State／Worldの照合と終了時の資源回収 | v1最終場を上記比較。資源回収の集約確認はRootへ引継ぎ |
| 実写との比較による画質受理 | 未確認・未受理 |

同じ候補・runtime・Scene・照明／露出・cold History・clock／step・解像度を記録し、Camera以外の条件差を明記する。実行手順と記録条件は[task README](../artifacts/tidal-foam-porosity-20261015/README.md)に保持。近遠の一方や良い止め絵だけで判断せず、明確な欠陥を確認したら未受理として次の修正へ残す。数値の有限性、Present成功、資源回収、速度は自然な画質の代わりにしない。
