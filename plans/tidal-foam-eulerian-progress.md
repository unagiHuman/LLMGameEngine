# World場から形状を生成する沿岸泡

2026-10-15。**world上の密度・体積・年齢を流送し、現在場から局所形状を生成する方式を制作。自然な画質は未受理。** [実装契約](../spec/tidal-foam-temporal-quality-v1.md)に従う。旧rim-v2は今回の最終製品ではない。v1〜v10は下記の不採用試作の履歴、v11以降の修正と最終実行は末尾へ記録する。

## 今回の制作範囲

ユーザー依頼：泡の密度・厚み・年齢を流送し、現在の状態から形状を生成する方式へ作り直す。近景／遠景で進入→引き波→残留の連続した動きを確認し、実動を見せる。

固定3.8秒の写真由来成熟sheetを現在前線へ再配置する経路を外し、標準C#で world XZ の Eulerian 場と cell-local の現在形状を制作した。

- State は `(coverage ρ, volume/area M, volume-weighted ageMoment, completed clock)`。厚み H は同じ場の M/ρ から導く。current と donor の `M≤.022ρ+1e-8`／`ageMoment≤64M+1e-8` を検査する。
- World は `(topmost rendered-water/ground seatY, signed physical depth, clock, valid)`。現在GPU水面の実三角形を限定12行から検索する。現在の ContinuousCrest の X identity／Fold Z≤.88m という条件を明示し、一般の任意変形水面を暗黙に扱わない。
- v5以降は512×512 RGBA32F atlas の上256行へ State、下256行へ World を格納し、1つの成功Historyへ保存する。atlas 本体は4MiBであり、History等を含む実GPU総容量の値ではない。
- v10はworld X[-32,32]、Z[-6,24]。場の非等間隔knotsは X:0/96/416/511→−32/−6/0/32m、Z:0/32/224/255→−6/−2/6/24m。近景へ密度を割り当てるが、Camera依存配置ではない。
- 移流 donor は world の湿潤深度勾配・時間率から作る bounded な作者流速で求める。流速上限2m/s。水粒子速度／Navier–Stokes／質量保存有限体積法ではない。v9以降の製品候補は Linear donor。cubic は不採用試作として保持する。
- volume と ageMoment は同じ donor／decay を使い、新born volumeはage0。湿潤／乾燥と低ρの排水率を分け、乾燥しても直ちに残留量をゼロにしない。ageは64秒で抑える。Pauseはcurrent値を保持し、rewind／.25秒超gap／coldはresetする。
- 固定の小さい三角形ごとに現在ρのiso輪郭をclipし、上面／孔縁floorの最大6slotを生成する。古い成熟meshの列anchorを動かす方式ではない。未使用slotは同じcell内で縮退させる。
- Geometryは4つの16m全幅tile＋2つの局所近景tile。各64,512頂点／129,024index、既存65,536頂点／196,608index上限内。近景patchは粗tileと重複描画しない契約を持つ。位置・現在H／ρ・Materialの光学応答を接続するが、自然な画質の受理とは別。

## 限定Engine変更と使用runtime

`src/Engine.Rendering.Vulkan/RenderImageResources.cs` の明示 ComposedGeometry profileだけ、combined metadata枠48→64へ拡張した。32作者Pass／6History／backend128資源／owned byte検査は維持。Standard／Extended／ExtendedGeometryのcombined枠は変更していない。

`build-local-extraction-v1/vulkan/build.json`：Vulkan限定Build 1回、7.8246317秒、exit0（restore1.1640057秒を別記）。runtime23のうち Vulkan DLL/PDBの2fileを交換し、他21fileは前版とbyte一致。新Vulkan DLL SHA `66834e2b1b21ca9b3adb915451dfbef1eac84832a15619ff524aea17b5676abf`。Build receiptの説明文には以前の「late-premultiplied」文言が残るため、実際の変更はpreimage／現在Source／source manifestを正とする。Build成功をGPU／画質受理とは扱わない。

v10凍結32入力のaggregate SHA `ef788224147a8d1d74d3544bf2abef1246fca8e5151273782adc116f1948870f`。旧rim-v2から変更した作者fileは Module／Pipeline／RefractionRecipe／ShoreFoamIntegrationAuthoring／Geometry／Material。共通Labの3fileは入力として残るが、成熟templateを新泡の移流へ貼り直していない。

## 候補と失敗原本

全候補は個別の `candidate-vN/receipt.json` と凍結Sourceを保持する。以下の `pilot-vN/live.json` はそれぞれの候補限定で、成功数を他候補へ付け替えない。

| 候補／run | 確認結果 | 制約・次の修正 |
|---|---|---|
| v1 | C# Compile passed、0 Present、RENDER_BUFFER_EXTENT拒否 | 場のextentを許容内へ調整 |
| v2 | Compile passed、0 Present、TIDAL_INTEGRATED_FOAM_DONOR_OBJECT_IDS拒否 | 6tileのdonor object契約を更新 |
| v3 | Compile passed、0 Present、COLOR_HISTORY_GRAPH_BUDGET拒否 | ComposedGeometryのcombined枠を限定拡張 |
| v4 | Compile passed、0 Present、GRAPH_BOUNDS拒否 | 2History→1atlas、backend128内へ整理 |
| v5 | 48 Present／終了成功 | 場と局所抽出を限定snapshot検査。画質受理ではない |
| v6 | 188 Present／終了成功 | 初期Linear経路。参考品質未受理 |
| v7 | GEOMETRY_GPU_INVALID、foam0 vertex47412 | 独立チャンネルclamp cubicに連立状態制約の反例 |
| v8 | 1 Present後、GEOMETRY_GPU_INVALID、foam0 vertex16896 | 共通θのCPU修正だけでは実GPU拒否を解消せず。原因未確定 |
| v9 | 188 Present／終了成功 | cubicを外しLinearへ復旧。dry排水／低ρ退役などは維持 |
| v10 近景 | 375 Present／終了成功、全375 PNG | 近景の連続時間品質は不合格。後述 |
| v10 遠景 | 375描画後、診断のLIVE_TENSOR_IDでrun failed | 誤った `user-buffer-integrated-shore-foam-4-vertices` 指定が原因。cleanupFailureなし。成功Far動画へは符号化していない |

v10近景と、終了成功したv5／v6／v9は live.json の未回収producer/sharing/candidateなし、consumer終了確認あり。v10近景は History scheduled/completed各376、未完0。共有GameViewは1440×810、producer PNGは1920×1080。`present.imageReadbackBytes=0`／`cpuImageTransferBytes=0`。毎frame Captureの診断取得は別で、画像取得を一切していないという意味ではない。NoProfileのためGPU時間／60FPSは未認証。

## 限定数値検査

- `geometry-fixture/result.json`：6case passed。固定tile容量／decoder／index所有／非等間隔境界／全8clip maskと壁方向／Native式と独立polygon clip照合。CPUの有限性・所有確認であり、画質の証明ではない。
- `field-audit-v5/gpu-field-check.json`：v5の終了済み単一GPU snapshot。tile4の64,512頂点、unit Normal、同atlasから独立再計算した位置とH／ρ、cell内slot、縮退契約を限定照合。v10／v11の全時刻へ継承しない。
- `world-query-fixture/actual-near-v10-world-atlas-result.json`：v10の15秒の実water／atlasからwet400地点を独立global三角形検索と比較。missing0、atlas高さ最大差約1.37µm、候補行最大12。この終端snapshotはFoldが実roundoffを超えて活動していないため、壁が出る6〜7秒の連続品質を証明しない。
- `state-fixture-v4/result.json`：7式CPU機械変換、12case。v1で報告したcoverage0／volume.03の不整合入力と過大ageMomentをcurrent／donorで拒否。v5への7式限定継承receiptあり。
- `state-fixture-v7/result.json`：11式CPU機械変換、選択11case／63条件だけ通過。合法4tapからM≤.022ρを破るcubic反例を別に保存し、完全donor契約は不合格。
- `state-fixture-v8/result.json`：13式とGraph構成のCPU機械変換、13case／68条件。旧反例、2,000混合2D標本、一定速度pulseのringing抑制／linear比のpeak保持は通過。ただしv8実GPUは拒否。13式すべては実Cook生成Slang本文とも一致し、抽出の取り違えは見つからなかった。GPU丸め／Load／atlas／Compute guardをCPUで認証した結果ではない。
- `state-fixture-v8/inheritance-v9.json`：8つのstate関数本文・引数・戻り値・Finite helperの一致だけを確認。cubic5式の結果や全13case数をv9へ付け替えていない。

## v10近景の実連続観察：未受理

固定Close、Eye(−3,.65,3.2)、作者clock .04〜15秒、AnimationStep .04、CaptureEvery1、375 PNG。全13連続frame sheetとnative代表18／50／150／175／232／242／250を画像観察した。これは順序付きframeの観察であり、外部playerで実再生して視聴したという主張ではない。

- .48〜1.2秒：細く高い青白い柱が現れる。native frame18で粗いtriangle輪郭と突出が明瞭。
- 3.64〜6秒：広い平坦な白面が前景を覆う。孔・端の成長／切断が粗く角張り、濃青の下縁と滑らかな塊の印象が残る。
- 6.4〜7.64秒：左半分ほどを占める青白い壁が直立する。native frame175で明瞭。7.68〜8.2秒ごろ白面へ潰れる。
- 9.12〜10秒：広い白面が再び持ち上がり、近景から抜ける。近景の見えが消えることを、場の残留量が削除された証拠とは扱わない。
- 12.04〜15秒：別の広い白帯が成長・侵食する。角張った条片が残り、自然な細孔成長・薄化・破断は未受理。

この観察だけでは既存の水Geometryと新泡の寄与を分離していない。topmost水面の分岐／急な高さ差を近隣cellの抽出が橋渡しする仮説や、光学Normal／不透明度による青壁の仮説は未証明である。

実Captureだけから `near-v10-motion/motion-review/wave-continuous.gif` と `native-crop-continuous.gif`（x400,y100,960×540等倍）を生成。読み戻しで両方375frame×40ms＝15秒を確認し、原PNGのSHAと条件をreceiptに保持する。全13sheet、GIFのSHA／実寸／時間と上記所見は `visual-review.json`。縮小GIFをnative近景の代替や画質合格に使わない。

## v11〜v12：供給と非適用面の修正

v10の白板は、Noiseの高い島へ毎frame供給し、後退中にも基底birthを足すことで飽和する問題があった。v11は解析勾配を持つ2つのNoiseから実距離幅の主筋／枝を作り、新しいwetting増分だけから出生させた。188 Present／終了成功。ただしwetting/dtを1でclampしてしまい、速い先端の供給量を削る不備があったため、v12では毎秒量の上限1を取り除き、deltaWet/max(dt,.0001)とした。後退時は0、同じwetting増分の出生積分はdt.02／.04／.08で一致する。

v12の供給fixtureは23条件passed、Noise解析勾配最大誤差2.44e-9、network厳密zero域63.77%、単tick wettingのbirth .9996645。これはCPU源の限定検査で、全沿岸の実生成率や画質ではない。状態輸送8関数はv9とbyte一致し、新しいSource／networkと区別する。

立壁は、最高水面へ残留Cを座らせる2.5D適用域の問題と判断した。v11から元triangleの座面勾配と深度を検査し、v12ではさらに実clip後の4点／全6pairを共通判定する。非適用polygonは全6slotを同じ局所中心へ縮退する。cornerだけ同高さでも交点で+.3mの段差を拾う反例をCPUで再現し、最終guardで拒否した。applicability fixture79case、光学2020標本は有限／範囲内。急傾斜・巻込みは別の立体泡表現が必要であり、この層を全波面に適用できたとはしない。

v12凍結32入力SHA `0134eb206767fe975741804d6ff99c8d418436ae277db0eb77b70c0fc84b7551`。Runtime23は本工程の限定Build製品と同じ。新Resource／Pass追加はない。

v12近景は375 Present／全375 PNG／終了成功。全13sheetとnative代表18／36／37／100／180／240／241を確認し、以前の巨大壁は比較時刻で出なかったが、白い平板・階段状輪郭・青い下面・小finが残り画質未受理。実atlasとtile4全64,512Vの独立照合は15check passed、位置最大差3.61µm。これは単一終端snapshotの数値一致で、全時刻の自然さではない。

## v13〜v14：同じ厚みから低い内部と隆起縁を作る

6V枠を外側接触端2点、低い内部2点、内側隆起縁2点へ変更した。各tileは64,512Vを保ち、indexは193,536へ増加。既存196,608上限内で、新Pass／Resourceはない。15〜30mmのmetric inset、最大0.15mmの接触端、占有Hの.35の内部とbounded rimを同じ現在場から作る。Normalは実H差とinset幅の傾きを共通座面へ加え、縦壁のNormalをそのまま使わない。全6点を6組のtripleで検査し全15pairを覆う。

v13近景は375 Present／終了成功したが、内側rimへiso値のCをそのまま渡していた。Materialの追加iso fadeが実厚みを持つrimも消し、三角形状の見えを生む不備があった。v14では同じinset fractionでCも内部へ内挿し、二重のiso fadeを削除。光学の透過は実際の再構成厚みから求める。写真の孔・枝を細部textureとして貼り直す変更ではない。

v14凍結32入力SHA `cc1bc516b0c9cc132ec972b5d00366ece84bdd5a22dabe6bb599c2aa9a840687`。375実frameを全13sheetとnativeで確認したが、孔縁へ三角形状の尖り・扇の反復が生じ画質不採用。さらに独立GPU Geometry検査で7faceのXZ winding反転、最悪−6.675e-5m²を検出した。同じpolygon中心へ2個の内挿点を向ける接続では不均等quadを正しく分割できない反例を保存した。

## v15：共通の連続高さ場へ統一

独立したtriangle別のbevel高さ／放射Normalは使用しない。6slotは輪郭と内側を標本化する点として残し、全頂点の高さを実現在C／Mの同じ連続profileから生成する。C=.32は薄い接触端、C≈.48は隆起、C≥.8は低い内部へ連続的に変化する。Normalも同じ高さ場の近傍差から求める。格子ごとに尖りを加える装飾へは進めない。

内挿点はR1を先にpolygon内へ置き、R0をfan triangle(inside3,outer0,R1)の内部へ置く。これにより不均等quadの反転を修正する。新Resource／Pass／stream／頂点の追加はない。現在水面検索の窓幅は共有MaximumLeanを参照し、必要候補行が12を超える変更は明示拒否する。現在の値では生成Shaderの窓幅は従来と同じ.88m。

v15凍結32入力SHA `be1a74d890d23dca860256b6e82f4b4bd6e2a45b4f2ec323abec7e7d3ec4a403`。Runtime23は同じ限定Build製品。平均年齢はvolume momentとして正しく流送・混合し、診断可能。現在の排水はdt累積とdry／低Cに基づき、平均年齢で個別の孔破断を駆動する工程は未実装。

保存済みの[実写写真](../artifacts/shoreline-quality-20261012/reference-pexels-waterline.jpg)を実画素で再確認した。先端の厚みと、後方の大小の孔・細い接続を形態の基準にする。静止写真だけで流速・破断の時間順序を認証しない。新しい実写動画の観察はない。

## v16：前線速度を流送へ使わず、保存した運動から更新

v15までの `−depthRate ∇depth / |∇depth|²` は、名前を作者流速としていても等深度前線の見かけ速度であり、制作契約の「前線速度を流速に使わない」に反していた。これを撤去した。水面高さの勾配による圧力加速と、dtを持つ指数摩擦で保存速度を更新する。速度自身も前成功場から移流し、密度・体積・年齢をその流れで運ぶ。速度は2m/s以内、dryは0、Pauseは保持、cold／巻戻し／長gapは0。波の位相が進む速さをそのまま泡の輸送速度にしない。

atlas下半分を `(seatY, signedDepth, uX, uZ)` へ変更し、cold／有効性は上半分のclockを使う。8float／1History／追加Resource0を保持。水面は既存の外部入力であり、水深連成・圧力projection・厳密な保存流体solverへ置き換えたものではない。Linear移流の数値拡散は残る。

[momentum CPU検査](../artifacts/tidal-foam-eulerian-20261015/momentum-fixture-v16/result.json)は23条件passed。慣性・移流donor・圧力符号／単位・backwash・指数減衰のdt一致・刻み縮小時の一次収束、cold／pause／rewind／gap／dry／境界流出／capを限定確認。密度／体積／年齢の6個の式は前候補とbyte不変。CPU検査を実GPUの時間品質へ置き換えない。

v16凍結32入力SHA `21d1c3b22d07b40b40f020295d015b036ac496cc4588c75c488258665a152989`。Geometry／MaterialとGeometry blockはv15同byte、[限定継承receipt](../artifacts/tidal-foam-eulerian-20261015/candidate-v16/geometry-regression-reuse.json)へ記録した。実GPUのfield・頂点と近遠の連続映像はv16自身で確認する。

## 最終v16の近景・遠景・距離移動

同じ32入力／23runtime、cold開始、作者dt .04秒、毎frameの実1920×1080 PNGを保存した。共有Game Viewは1440×810。固定近景と遠景は各375frame／約15秒、進入・引き波・残留・次の進入を含む。距離移動は同dtで250frame／10秒。4.5秒まで近景、4.5〜8.5秒でOverviewへ引き、最後まで保持する。近景hold中の最初112 PNGは固定近景の同frameと全SHA一致。

- [近景の実連続GIF](../artifacts/tidal-foam-eulerian-20261015/near-v16-motion/motion-review/wave-continuous.gif)：Close eye(−3,.65,3.2)、FOV .70rad。375frameと全13sheet、native1／100／180／187／188／375を観察。
- [遠景の実連続GIF](../artifacts/tidal-foam-eulerian-20261015/far-v16-motion/motion-review/wave-continuous.gif)：Overview eye(0,24,28)、FOV76度。375frameと全13sheet、native代表を観察。
- [近景から遠景への実連続GIF](../artifacts/tidal-foam-eulerian-20261015/distance-v16-motion/motion-review/wave-continuous.gif)：250frameと全9sheet、native112／160／213／250を観察。

GIFは実frameを640×360へ縮小し、全frame40msで並べたもの。補間frameは作っていない。終端から先頭へ戻るGIFのloopはcold録画の再生し直しで、simulationの連続境界ではない。これは作者clockでの映像確認であり、実機25FPS／60FPSの測定ではない。等倍近景は元の1920×1080 PNGで確認した。

[最終集約v2](../artifacts/tidal-foam-eulerian-20261015/final-run-summary-v16-v2.json)：3run合計1000実Present。5Historyは各376／376／251completed（最初のvalidation Draw1を含む）、未完なし、全runのnative／共有handle回収・consumer終了を確認。通常表示のimageReadback／CPU画像転送0。毎frameのCaptureは別の診断readbackであり、画像取得ゼロという意味ではない。

近遠の実atlas全体、状態半分、速度World半分、tile4 streamはbyte一致。Camera変更で泡の状態を再配置していない。[最終GPU照合](../artifacts/tidal-foam-eulerian-20261015/near-v16-motion/gpu-field-check.json)は17項目passed、tile4の実64,512Vを独立再構成し反転0、位置最大差9.138µm、実XZでのH差.204µm／C差1.1891e-5。最初のUV照合は理論XZと実XZの差を含めた比較で3e-5を僅かに超えたため失敗原本を保存し、位置の独立検査と実XZでのfield照合を分離した。許容値は変えていない。

保存されたCook IRではstate327nodes／28Native／5resources、Geometry各502／18／1、Material113／21／4。Shader上限4096／32／8を保持。初回final集約はCamera移動runにもtensorを必須としてしまったhelperの誤条件だけでfailed。Distanceはtensor未要求なのでnear/far必須とCamera移動任意を区別し、初回原本を残してv2で集約した。

## 画質判定と残務

**状態から形を作る方式の基盤は実装したが、自然な泡としての画質・時間品質は未受理。参考品質の完成とは報告しない。**

前線へ全体を貼り直す旧方式とは異なり、残留片が別々に更新され次周期へ残る様子を観察できた。v10の巨大な壁は比較時相で出ず、v14の反復するfan状隆起も弱まった。一方、近景frame100／375の広い平板白面、粗い多角形の孔縁・細長い三角片、frame180の青い高い前縁と小歯、187→188の尖る輪郭が残る。遠景・中間距離には縦に伸びる粗い筋・角片・大きな空白があり、全水際の自然な泡にはなっていない。距離移動で全泡が一括消失する様子はsheet上で見なかったが、それを自然さの合格とはしない。

次の制作は工程1を継続し、以下を分けて解消する。

1. **密度場の時間品質と全沿岸の供給。** 広い白面・空白を作る寄与を、供給の飽和／Linear移流の拡散／粗密格子での不足解像度へ切り分ける。全64mの状態領域確保を、全水際に泡が連続して描かれた証明にしない。細い枝と孔を保持できる再構成を、現行の安全なLinear経路と比較する。
2. **共通場の輪郭とsubgrid泡。** 孔縁・継ぎ目・細片の抽出を連続にし、内部の大きな均一白面を解消する。平均密度をisoで白い面へ変えるだけでは、密な小泡の占有・空隙を再現できない。細部を増やす場合も物質に追従する座標／状態へ接続し、world固定模様を貼り直さない。現在のmicro光学はその輸送座標を持たない。
3. **立体の巻込み泡と光学。** この層の2.5D浅水適用域を超える破波・離脱・飛沫を別の3D状態へ接続する。厚みの実形状と光学、濡れ接触、年齢による排水・孔破断を揃える。未対応の急な波面を泡の板で架橋しない。

沿岸部品化と画像比較／自動修正は、上記の工程1が画質受理されてから進める。NoProfileのため今回のGPU時間／60FPSは未認証。固定meshのCPUコピーと追加Geometry計算の費用も、次の性能評価で実測対象とする。

## 動作中のdemoと再開

`demo-v16-window` をScene camera、実時間clock、FreeCamera有効、定期Captureなしで起動した。WASD移動、右ボタン＋mouseで回転。起動直後の実Presentと、動作Source32fileが凍結v16と同byteであることを [観測receipt](../artifacts/tidal-foam-eulerian-20261015/demo-v16-window-observation.json) に保存。動作中のdemoを、終了済み3runの回収数へ入れない。最初のdetached helperは実run生成前に終了したため、そのlauncher recordを成功demoとして数えていない。

再起動は新しいNameを使う。Frames0は無制限、FreeCameraが既定有効。Engine DLLは本工程でVulkanだけ限定Build済みの23製品を使う。

```powershell
pwsh -NoProfile -File artifacts/tidal-foam-eulerian-20261015/run.ps1 -Name demo-v16-restart-1 -Stage candidate-v16 -ShoreView Scene -Frames 0 -CaptureEvery 0 -AnimationStep 0
```

現在の保存点は [latest-checkpoint.json](../artifacts/tidal-foam-eulerian-20261015/latest-checkpoint.json)。Source凍結・成功／失敗の原本は上書きせず保持。他セッションの変更を復元／削除せず、全SDK／全suiteの再Buildは行っていない。
