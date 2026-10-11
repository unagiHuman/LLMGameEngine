# 水際Edge・孔縁の陰影と時間応答

2026-10-11。Tidal CoveのReference／Continuous／Spectral／Material制作。標準C#の既存Shader／Material／Temporal APIで構成し、固定engine Pass列・保存schema・共有ABIを変更しない。[前工程](ocean-foam-source-rim-v1.md)の同frame頂点field、輸送mean-cohort、閉泡Meshを維持する。

## 高い水際だけをdenseにする

同frame fieldのxはfresh relief高さ/.14m、zはraw Wash.Leading。pは既存の輸送detailにfield.wのcoarse body/rim支持を掛けた値。補間後の同じ三角形のfieldを使い、別world逆検索をしない。

```text
core = Smooth(.20,.52,x)
cap = Smooth(.48,.74,x) * Smooth(.50,.85,z)
density = p + (1-p)*.94*cap
Edge = .995*core*density
```

coreは実高さ2.8〜7.28cm、dense capは6.72〜10.36cmに対応する。旧式はraw Washの広い裾まで94%の白いfillを加えた。新式は低い裾に輸送孔を残し、高い盛り上がりには新生白泡を残す。x=0はEdge0、z=0はdense出生fill0だが輸送pは残る。Geometry・Wash位置・閉泡の配置・輸送Historyの量は変えない。Edgeは既存成分と非線形unionされる光学coverageで、保存された別cohortや光量寄与率ではない。

## 形状に付いた孔縁を照らす

輸送coverageと違うworld固定cell・絶対clockで動いていたContinuousの装飾bubble Normal／cavityを除去する。既存の同frame共有水面Normal（coarse Geometryと残余細波）、既存coverage cavity、同Sun／Sky／geometry Shadowで照らす。輸送泡の2cm全孔に独立した凹凸を与えた契約ではない。

閉MeshのMaterialはimmutable local UV、既存owned RGBA Data atlasのA高さを使う4tap差分Normalを保持する。Normal gainは1.6→2.0、G cavityは`.80+.20*sqrt(G)`→`.72+.28*sqrt(G)`。既存Lodのfade `t=clamp((5.5-lod)/3)`へC1の`t²(3-2t)`を適用し、細部の消失を滑らかにする。新tap／texture／Native名は追加しない。Diffuse wrap.80、roughness.98、emission0、finiteなderivative TBN fallbackは保持する。

## 閉泡だけのTemporal応答

現在のexact ShoreFoamObjectIdを識別する。前成功CPU形状Motionと既存のdonor／depth／geometry検査を保持し、その検査済みconfidenceを下げる。

```text
strict = ColorConfidence(currentHDR, previousHDR,
  absolute=.018, relative=.10, rejectionMultiplier=3.5)
foamConfidence = min(originalConfidence, .55*strict)
effectiveHistoryWeight = .56*foamConfidence // 最大 .308
```

水と他Objectのappearance confidence、global HistoryWeight .56は保持する。Legacy形状Motionのない閉泡は旧confidence0。新resource／History／Native名は追加せず、既存の型付き色差APIを再利用する。履歴を弱めるためfine contourの残像を減らす方向だが、ノイズとの交換条件がある。60fpsの残像・flicker全解消を短いCaptureで認証しない。

## 確認と予算

独立数値fixtureは低い裾・高cap・有限範囲・C1境界とHistory上限を確認する。実C#／IR／GPU確認と区別する。実動作・凍結Source／再利用runtime、Cook原本、時間・資源回収・録画は[進捗](../plans/ocean-foam-edge-time-progress.md)へ保存する。

通常24作者Pass／4History、4096nodes／32Native／8resources、既存水格子169×193、閉Mesh20,260頂点／119,664indices、Deferred256MiB、Cook32製品／64MiB、owned8MiBを上げない。細孔の全閉Geometry、physical foam fracture、参照動画品質、安定60、SDK／NativeAOT／他Targetは別の残務。
