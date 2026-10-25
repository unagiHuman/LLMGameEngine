# 流送泡のpacking・密度境界・共通水面接触

2026-10-15。[制作進捗](../plans/tidal-foam-shape-flow-progress.md)。統合済み26runtime製品を固定し、公開C#で制作する泡の実装契約。これは画質の受理記録ではない。

本稿は試作履歴を含む。v8の出生分離のみ、v9のpacking撤去、v11のcellごとのphase交替は画質不採用。現在は次のv12を制作中で、実行結果は進捗と凍結receiptで区別する。

## v12の連続した二つの座標場

slot0 State／slot1 Worldはv6のまま。slot2／3は `(qX,qZ,featureWeight,originTime)` とし、C=0でも同じ8stepの出発点からqを常時流送する。C*qをCで割り戻さず、局所の出生で座標を混ぜない。全域共通の.75秒epochで、前epoch後半に重みが0になった側だけを現在位置から再初期化し、.04〜.35秒でその側の重みを0→1へ連続的に移す。片側の座標はその間も流送する。

Materialは各raw qを別々にfilterし、各coverageを現在の物理C×featureWeightとする。State C／M／age、厚みと通常の出生・排水は変更しない。近景の未解像AAと有限性・有界座標の検査を保持する。Pauseは前値、cold／巻戻し／gapは両qを現在位置へ初期化し、旧三slotは再解釈しない。

四slotはcurrent／Historyの論理payloadがv6比+6MiB。Native／Pass／History／Resource個数、128資源／64Pass等の既存上限は維持する。全域周期の微細構造再編成は表現上の近似であり、気泡の物理寿命・破裂・質量保存や自然な時間品質の保証ではない。epoch内の歪み、再編成が見えてしまう場合を全期間の画像で評価する。

## 共通の状態（初期三slotの履歴）

同じ `LayeredRows(512,256,3)` に次を保存する。Pass／History／Resourceの個数と全沿岸64m・6tileを維持する。

| slot | 内容 |
| --- | --- |
| 0 | C、体積／面積M、体積加重age、前成功clock |
| 1 | 現在topmost seatY、signed深さ、速度X／Z |
| 2（候補v2以降） | C*qX、C*qZ、C、0 |

v2のslot2は旧raw chartと形式が異なる。古いHistoryを解釈し直さず、候補の初期化ではcold Historyを使う。Pauseは前成功の値を保持する。cold／巻戻し／gapはstateとchartを0へ戻す。

## 流れの面積補正

前成功Worldの4近傍と実world格子幅から速度のdivergenceを求める。域外donorを消去後、`k=min(exp(clamp(-dt*div,-.7,.7)),1/max(Cdonor,1e-6))` をC／M／age momentへ共通に適用し、既存排水・出生へ渡す。正のdivでは疎らに、負のdivでは密にする。clockは変えない。

この補正はbounded semi-Lagrange近似である。線形補間の拡散、log strain上限、C=1での量の切捨てが残り、厳密な体積保存・圧縮による泡の積上げは扱わない。H=M/Cとageを共通倍率で保持し、非finiteと既存C／M／age boundsの拒否を緩めない。

## 出生と残留の座標

旧方式の絶対座標混合 `lerp(qDonor,p,birth/(retained+birth))` は混合率の空間変化でchartを折り返せる。v2は一つの連結したraftを近似し、残留C>1e-3かつdonorのC>1e-6なら、新たな密度も `qDonor=sample(C*q)/sample(C)` を継承する。空・ほぼ消えた場所だけ現在pから開始する。

空cellは座標moment0のため、線形sampleで任意のworld座標が可視泡へ混入しない。Materialはsample後にCで正規化し、そのqの勾配で既存の歪み／微細filterを評価する。chartに保存するCは同frameのstate Cと一致させる。これは独立した二つの出生世代・個別気泡の物理モデルではなく、強い実伸長と空領域の再接続seamは残り得る。

v3以降のchart confidenceはdetの0〜.05、最小特異値.25〜.50、最大特異値8〜16、condition6〜12のrampを使う。fold／過度の伸長は拒否する一方、実際に解像できる圧縮細孔を先に一様な面へ戻しすぎない。個々の帯域がscreen ddx／ddyで未解像を平均へ戻す処理は残す。

v4以降はdepth<=0でcarrier速度を即時リセットしない。pressureは既存のwetnessで0へ移り、摩擦は連続的にdry側6/sへ上がる。cold／巻戻し／gap／dt<=0、速度2m/s上限、有限検査は維持する。

## v5の小孔

可視の小孔は流送q上のjittered siteから求める半径可変の丸い開口へ変更する。distanceをsiteの半径倍率.65〜1.35で正規化し、最小距離の外側を白い泡として残す。直線的なF2−F1壁を描かない。48cells/mと回転した173cells/mの二帯域を合成する。

各帯域の目標は `p=1-sqrt(1-C)`。有限CPU分布の1-p分位をradiusへ補間する近似で、resolvedな面積の完全保存は保証しない。target0／1と未解像の平均pは維持する。半径・warp・siteは同じ流送qへ固定し、world固定の再切断や時刻によるseed交換を行わない。Normal reliefは既存の最大.20mm／Hの20%内、追加Resource／Historyなし。微細開口を実Geometryの壁と呼ばない。

v6では同じ小孔のNormal reliefだけ最大.60mm／Hの30%へ変更し、微分の既存slope上限.35とchart／pixel filterを保つ。Geometryの実厚みがその分増えたとは扱わない。

## v6の輸送追跡

単一の `p-dt*u` による出発点から、前成功World速度を8回読む有界substepへ変更する。各点で同じsnapshotを読み、`pNext=p-(dt/8)*uPrevious(p)`。最後の同じ出発点からC／M／ageとC*q momentを読む。各stepの有限性・速度2m/s、最終域外donorの消去、Pause／Resetを保持する。追加Pass／Resource／Historyなし。

この方式は特性線の積分誤差を減らす近似である。任意のdt／急勾配に対する向きの保存を証明するものではない。momentumの輸送は従来の一段、packingのdivは到着点の前成功場であり、完全な時空間積分・体積保存・流体solverではない。実際の破断や残留を自然と認めるには、連続した画像での確認が必要になる。

## v7の二つの座標群

v7試作は同じHistoryを既存APIの `LayeredRows(512,256,4)` へ拡張する。slot0 State、slot1 Worldは同じ。slot2／3はそれぞれ `(C_i*qX,C_i*qZ,C_i,C_i*originTime)`。currentが6→8MiB、History double bufferが12→16MiB、論理payloadは合計+6MiB。Pass／History／Resourceの個数、Shader／Storageの既存上限は変更しない。実Planが予算を満たすかはComposeで検査し、GPU全所有量を256MiBと誤記しない。

同じ最終donorの二つのC比で、現在のsurvived CをS0／S1へ分配する。出生はまず実質的に空のslotへ、両方残っているならoriginが新しいslotへ加える。既存の可視座標は出生位置へ置き換えない。各slotのC*qとoriginを同じCで重み付けして保持し、Materialは二つを別々に正規化・filterする。これは二つまでの群の近似であり、任意個数の独立出生・群同士の合流を完全に保持するものではない。

光学的には一つ目をC0、二つ目を `C1/max(1-C0,epsilon)` の条件付き被覆として合成する。独立・平均の近似ではunionがC0+C1となり、片方が歪んでももう片方を一括で平均へ戻さない。Normal／roughnessは実C比で混ぜる。実画像の重なりが常に独立であるとの保証ではない。

二群ではglobal C>.32でも各群が疎らになれるため、各光学被覆が.10以下ならその群の平均を使い、.10〜.18で細孔を連続的に有効にする。解像するradiusが3×3 site内へ収まる範囲を保ち、25siteへ負荷を増やさない。物理Stateを消したり、可視な群のseedを交換したりするものではない。

FieldのNative数32を保つため、従来のpoint recordとcontextを共有し、単純なmomentum donor座標は同じ型付き演算へ移す。上限を引き上げて通す変更は行わない。この段階のSource準備・軽量容量監査は実Compile／GPU実行とは区別して記録する。

v8はorigin上限のmarginだけ `max(.0001,5e-7*max(currentTime,previousClock))` とする。C*originをCで割り戻す丸めが、長時間clockで固定marginを超える問題を避ける。有限／非負／宣言clock範囲は維持する。両slotが活動し続ける限り、若いslotのoriginと位相を継承するため、新出生ごとの独立した位相更新ではない。

## 形状と水面

v11の微細構造更新では、v6の物理Stateとpackingを維持する。二つのCの比率から残留量を分け、古い位相から若い位相へ `1-exp(-clamp(2+2*abs(div),2,12)*dt)` の割合で特徴の重みを渡す。片側が残留Cの1%以下になった場合だけ、その小さい側の座標とoriginを現在位置／時刻へ更新する。出生も同じ受け手へ渡す。C／M／ageの物理Stateをリセットしたり、見える大きい位相のseedを瞬時に交換したりしない。

同じNative宣言のmode呼出しへ段階化し、開き括弧総数64、32Native、8引数、4096字の既存限度を守る。実際に座標を継承する場合だけq／origin範囲を検査する。ownRetainedとdonor Cが.001以下の微小寄与は現在位置から更新するが、全入力の有限性・C・clockは検査する。Pauseは前値、cold／巻戻し／gapはゼロ。四slotはcold Historyから開始し、旧三slotを再解釈しない。

これは有限解像度の微細構造更新である。気泡の物理破裂・合体、純粋なshear、同slot内の群の混合、任意の流れでの自然な形状と保存則は未解決として、実近遠・全期間の画像で評価する。

同じ6頂点・4実面のsource三角形を保持する。共有辺の端点をworld X／Z順に揃え、現在C=.32を横切る場合だけ、有界secant＋2回のbracket更新で最良sampleへ中点を寄せる。tは[.1,.9]内、同密度・非crossingは通常中点。隣接する逆向き辺が同じ演算順で同じ位置を使い、穴や長い新triangleを作らない。Geometryと光学のHは同一式とする。

既存の親・子三角形のsteep／deep guardを残す。さらにMaterialの実worldPosition.yと、同frameのseatY＋Hの誤差に対し、2〜8mmでopacityを減らす。これは支持補間の橋を追加で拒否するもの。guard撤去を代用するものではなく、不要な欠落を増やす場合は画質試作として不採用にする。

Normalの微分幅は固定±6.25cmから、非一様Atlas格子幅の半分へ合わせる。勾配の既存上限は保持する。pixelのmicro孔に実Geometryの孔壁ができたとは扱わない。

## 確認

CPU式検査は実Shader出力と区別する。実GPUでは同候補・runtime・clock／History条件の近遠と距離移動、進入→着水→引き波→残留を確認する。広い白板、規則的な網、青いfin、角張った孔縁、薄片や急消失が残れば未受理として具体的に記録する。NoProfileの作者clock25Hzは実測FPSではない。
