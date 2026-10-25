# 統合泡の流送chart・多孔被覆と共有高さ

2026-10-15。[制作進捗](../plans/tidal-foam-porosity-progress.md)に対応する制作契約。近景の灰色面、広い白板、角張った孔を改善するため、world固定の密度・体積・年齢の輸送に、同じ流れで移流するmaterial chartを接続する。実行成功と数値確認は、自然な近遠の画質受理とは分ける。

本書の最終実装保存点は凍結[candidate-v8](../artifacts/tidal-foam-porosity-20261015/candidate-v8/receipt.json)、Source SHA `d4acd76fa5b19253ff3d8bee8db73ac494e365fe0b92400953722a573118819a`。Authoring／Materialはv9試作からv8同byteへ復元し、Material SHAは `5595c71da76bfd8b2376d1849a1183f832e2205db9e6c36c9d725536634d110d`。**v8も画質未受理。** 固定近景／遠景は各375frame、距離移動250frame終了。実行・数値・回収は[最終集約](../artifacts/tidal-foam-porosity-20261015/final-run-summary-v8.json)、近遠・移動の画質未受理は[最終観察](../artifacts/tidal-foam-porosity-20261015/visual-review-final-v8.md)を参照。以下は実装契約であり、参考品質の受理記録ではない。

## 現在場と座標

一つのRGBA32F Atlasに512×256の三層を保持する。明示的な `RenderBufferExtent.LayeredRows(512,256,3)` を使用し、通常の二引数Extentの上限を暗黙に変えない。

| row | 内容 | 単位 |
| --- | --- | --- |
| 0〜255 | C、M、ageMoment、completedClock | 被覆率、m、m·秒、秒 |
| 256〜511 | seatY、signedDepth、velocityX、velocityZ | m、m、m/s、m/s |
| 512〜767 | materialChartX、materialChartZ、0、0 | m、m、未使用、未使用 |

Cは面積当たりの平均被覆、Mは体積／面積、局所の占有厚みは `Hocc=clamp(M/max(C,1e-6),0,.022)`。C／M／年齢の正規状態をmaterial用の乱数や光学係数で上書きしない。chartは同じ実速度・donor pointで前成功値をLinear移流し、cold／巻戻し／.25秒超gapではworld XZ、同clockではNearestの前成功値を保持する。域外donorは現在のworld XZへ戻す。

通常advanceでは `retained=Csurvived`、`birth=injection`、`Ctotal=retained+birth` を使用する。Ctotal<=1e-5ならcurrent world point、非emptyなら `lerp(donorChart,currentWorldXZ,saturate(birth/max(Ctotal,1e-6)))` とする。新生泡だけなら現在座標から始まり、残留だけなら旧chartを輸送する。古いwater dyeを無条件に新生泡へ渡さない。これは一つのchartへ二つの寄与の座標を混ぜる近似であり、出生cohortごとの位相・物質座標を厳密に保存する方式ではない。時計ごとのseed交換や、前線への再配置は行わない。

world座標から非一様のfield indexへ変換し、各層のtexel中心を `(ix+.5)/512, (iz+.5+256*slot)/768` で読む。Materialは同じbindingをLinear／Clampで3回読むため、Shader資源を三つに増やす構成ではない。Atlas一枚の論理容量は4MiBから6MiBへ増す。追加Pass／History／GPU allocation数は増やさないが、既存bufferの容量増加は別に記録する。

768行は二の冪ではないため、理論上のtexel中心だけではGPUのreciprocal近似によるslot境界越えを防げない。Linear sample用のlogical Yを `.001〜254.999` へ制限し、隣のstate／world／chartの微小混合を避ける。Xは二の冪512の既存範囲0〜511を維持する。Materialのbase UV＋1/3・2/3と、Computeの層rowを含むUVの両方へ同じ余裕を設ける。有限／質量／速度／Geometryの数値guardを緩める対応は行わない。CPUの数ULPモデル確認は、実GPU上の成立確認とは分けて記録する。

## 支持Geometryと適用範囲

Geometryは各source triangleのA／B／C／midAB／midBC／midCAを共通の現在場へ着座させる。indexは `035,314,542,345,000,000`。四面でsource triangleを覆い、余剰二面は同一indexで厳密に退化させる。XZだけが共線の三頂点を退化面として使わない。独立に高さを読むと、曲面上では垂直なfinを形成し得る。

6tileの各64,512V／193,536I、既存のcell所有、全幅64m、coarse／nearpatchの除外を維持する。現在場の密度輪郭をsource triangleの直線clipで先に制限せず、画素で再構成する。**最終v8はdeep／steepの共通primitive guardを保持する。** 親triangleと支持4面それぞれの最大辺勾配・最大signedDepthから浅水適用率を求め、その最小値が0以下なら全6slotを共通中心へcollapseする。coarse／nearpatchの重複もcollapseし、それ以外の適用triangleは4面で全面支持する。折返しの段差を垂直なfinとして架けないための制限であり、三角形ごとの装飾ridgeや高さbiasは加えない。

## 共有する表示厚み

ComputeとFragmentは同一の `ProfileThicknessExpression` を参照する。

```text
Hocc    = clamp(M/max(C,1e-6),0,.022)
Htarget = Hocc*sqrt(saturate(C))
Hdisplay = lerp(min(Htarget,.00015), Htarget, smoothstep(.32,.55,C))
```

固定HoccでCが減る際に、旧 `.35 interior + .65 mid-density ridge` のように表面が盛り上がる逆転を避ける。極薄層でもfloorがtargetを上回らない。Hdisplayは有限で0〜Hoccに収まり、固定Hoccに対してCの増加へ単調に応答する。ただし、これは表示profileの近似であり、authoritative Mの保存や完全な多相流の体積保存を表す式ではない。

今回の候補ではchart／microcoverageとこの共有profileを同時に変更している。実画像の変化をmicrocoverage単独の効果として主張しない。

## 画素の適用・輪郭

同AtlasのseatYをworld XZへ微分して高さ勾配を求め、次の適用係数を計算する。

```text
A = (1-smoothstep(.45,.9,length(gradientSeat)))
    * (1-smoothstep(.08,.18,signedDepth))
Ceff = C*A
```

Geometryが真偽の支持だけを用意するため、Fragmentでこの係数を省略しない。Ceffが輪郭閾値.32、pixel AA、空領域の細部skipを制御する。Hはraw stateの共有profileを維持し、CeffでMを割って高さを膨らませない。

最終v8では上記のprimitive guardとpixel側のAを併用する。`seatAgreement` は現行光学へ入れない。異なる格子の支持面と現在座面の補間差は残り、別水面枝やScene depthとの交差を厳密に解決したとは言わない。

輪郭AAの密度幅は `max(.0005*max(length(gradientCeff),.0001), .5*(abs(ddx(Ceff))+abs(ddy(Ceff))))`。これを `.32±width` のsmoothstepへ用いる。最小0.5mmのmetric幅とpixel footprintを、密度の単位へそろえてから比較する。world XZの画面微分を逆変換する際は、edge-on等の極小determinantを有限な値へ制限する。

## 流送する接触網と小孔

material chartのmetre座標で、19cells/m（約5.3cm）と回転した107cells/m（約9.3mm）の二帯域を評価する。不等なsiteを周囲9cellから選び、近い二siteの距離差で接触壁を作る。各軸にcell幅の最大12%の連続warpを加え、単純な直線網を弱める。小球capの和を透明度へ貼り付ける方式へ戻さない。

raw Cから各帯域の目標平均 `p=1-sqrt(1-C)` を求め、gapの有限タイル分布から較正した幅へ変換する。Cの低下とともに同じchart上の壁が細り、孔が拡大する。帯域の解像済み被覆を `1-(1-broad)*(1-fine)` で合成する。

site分布の幅変換は統計的な較正であり、解像済みの局所面積が厳密にCへ一致するとは言わない。固定1m²／256²標本・一定CのCPU目安では、C=.1〜.95に対する合成平均誤差は約−.00254〜+.00621だった。CPUのfloat64 sine/hashとGPUの実float32出力は区別する。

pixel footprintが粗くなると、各帯域をその目標pへ連続的にfilterする。両帯域が解像不能な極限では、合成meanは `1-(1-p)^2=C` へ戻る。近景の細部を遠景へ無理に残す方法や、遠景画像の拡大を近景の証拠にする方法は用いない。

## chartの歪みとfilter

Fragmentの画面微分をworld XZへ逆変換し、`J=d(materialChart)/d(worldXZ)` の特異値sigmaMin／sigmaMaxとdetJを求める。filter計算に限りJの各成分を±64へ制限してからtraceと判別式を評価し、極端なedge-on微分による二乗のoverflowを避ける。保存chart自体はclamp／再配置しない。最終v8の信頼度は次の式。

```text
Q = smoothstep(0,.05,detJ)
    * smoothstep(.45,.75,sigmaMin)
    * (1-smoothstep(1.5,2.5,sigmaMax))
    * (1-smoothstep(2,3.5,sigmaMax/max(sigmaMin,1e-6)))
filteredMicroCoverage = lerp(C, 1-(1-broad)*(1-fine), Q)
```

反転、過度の伸長・圧縮・異方性、またはこの判定値の非finiteでは、可視の細泡を平均Cへ戻す。同じQで微細Normal／roughnessの寄与も弱め、消した網が陰影だけに残ることを避ける。数値Stateのfinite guardを緩める仕組みではない。密度／体積／年齢・流速・donor・clockを変更せず、歪みを大きな孔や無限に伸びるwireとして表示し続けないためのfilterである。平均へ戻った近景に灰色面が残らないかは画質評価を要する。

## 光学と予算

```text
alpha = IsoAA(Ceff) * filteredMicroCoverage * A
        * (1-exp(-900*Hdisplay)) * faceGate
```

filteredMicroCoverageがraw Cの平均面積を担うため、さらにCeffを乗じない。Aは光学被覆へ一度だけ適用し、Ceffは輪郭の領域判定に使う。現在stateと無関係なworld固定textureで可視孔を作らない。微細Normalの隆起は最大0.20mm／局所Hの20%に制限する。

最終v8の作者／共有libraryのMaterial Nativeは**32／上限32**。Shader資源はcurrent Atlas、Sun Shadow、sceneLights、Diffuse Cube、Specular Cubeの**5／上限8**。同じAtlasへの三つのsampleを追加資源として数えない。実Cook IR・runtime・Source hashの対応はRootの実行receiptで別に確認する。Shaderの件数上限とbackend全体のresource予算を混同しない。

## 不採用試作v9

[candidate-v9原本](../artifacts/tidal-foam-porosity-20261015/candidate-v9/receipt.json)（Source SHA `cb374ddf309edac694714795ec670ae240fa48da0fd642edbf29d5055a7a330f`）では、deep／steepのprimitive hardguardを撤去し、coarse重複だけをcollapseした。pixel側へ `seatAgreement=1-smoothstep(.002,.010,abs(worldPosition.y-seatY-Hdisplay))` を追加し、座面から離れた支持を2〜10mmで拒否する案だった。

実近景native175の比較で、[v8](../artifacts/tidal-foam-porosity-20261015/near-v8-motion/consumer/aureole-175.png)に対し[v9](../artifacts/tidal-foam-porosity-20261015/near-v9-motion/consumer/aureole-175.png)は大きな青灰fin／三角壁が張り出す局所退行を確認し、**v9を不採用としてv8へ復元**した。[実観察記録](../artifacts/tidal-foam-porosity-20261015/visual-review-v9.md)、[全375対のbyte比較](../artifacts/tidal-foam-porosity-20261015/near-v8-v9-exact-comparison.json)、[pixel差](../artifacts/tidal-foam-porosity-20261015/near-v8-v9-pixel-comparison.json)を保持する。数値差は形態の自然さの点数ではなく、実画素を閲覧した局所差の根拠である。v9のGPU終了を画質成功へ読み替えず、hardguard撤去／seatAgreementを現行仕様へ残さない。

## 確認範囲

[cellular分布のCPU記録](../artifacts/tidal-foam-porosity-20261015/cellular-coverage-fixture/)に、一定密度の有限タイル分布、共有profileの有限／極薄境界、型の対応、静的予算を保存する。旧候補の結果を上書きしない。

旧v5は初回validationでcandidate appliedとなった後、最初の実frameで `RENDER_GEOMETRY_GPU_INVALID: mesh=shore-lab-foam-0 vertex=63360` により停止した。[失敗原本](../artifacts/tidal-foam-porosity-20261015/near-v5-motion/live.json)を保持し、成功runへ数えない。slot境界のCPU再現と修正、後続候補の実行はそれぞれ別の確認である。

最終v8の[近景375frame](../artifacts/tidal-foam-porosity-20261015/near-v8-motion/live.json)／[遠景375frame](../artifacts/tidal-foam-porosity-20261015/far-v8-motion/live.json)は終了し、両runのfailure／cleanupFailureはnull。**v8の画質は未受理、距離移動250frameも終了し、[最終集約](../artifacts/tidal-foam-porosity-20261015/final-run-summary-v8.json)と[最終観察](../artifacts/tidal-foam-porosity-20261015/visual-review-final-v8.md)へ記録した。画質は未受理。** v9の映像や距離移動をv8の証拠へ付け替えない。

最終受理には、同候補・runtime・照明・History条件のnative近景と遠景、進入〜引き波〜残留の全連続frame、短い距離移動を確認する。支持面と実水／砂の補間交差、青い壁、fanの継ぎ目、灰色膜、巨大な白面、孔の角、細胞反復、移動時のaliasを具体的に残す。数値の有限性・Present・資源回収で画質を合格にしない。NoProfileの再生や作者clockの25Hzは、GPU時間や安定60FPSの計測ではない。
