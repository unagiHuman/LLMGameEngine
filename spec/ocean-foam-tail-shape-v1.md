# 輸送泡の密度・孔縁と泡筋の崩れ

2026-10-11。Tidal CoveのContinuous／Reference／Spectral／Material構成を、公開C# Shader／Geometry／Material APIの上で制作する。[前工程](ocean-foam-edge-time-v1.md)のraised Edge、attached pore Material、閉泡の形状MotionとTemporalを保持する。新engine API・固定Pass列・保存schemaを追加しない。

## 保持した量から光学の白さを求める

保存されたcoast coverage qとmean ageから既存の `c=[q*(1-Smooth(1.5,8,age))]^2` を求める。旧appearanceは `Smooth(.018,.16,c)` をlivenessとして使用し、ageFade1／raw q≥.4をほぼ一律の白さへ変えていた。新appearanceはcを密度として保持する。保存されたcoverage／mean age／出生座標、源・輸送・減衰の計算は変更しない。

同じmaterial座標のB開口とR bridge、mean ageを使い、表示・Geometry共通の侵食応答aを `Smooth(.25,3.3,age)` へ調整する。Bは静的level set、年齢がthresholdを進める。絶対clockによるnoise再配置は追加しない。

```text
O = smooth opening response of B
rim = 4*O*(1-O)*(1-(1-c)^6)
interior = O*lerp(.50,.08,a)*c
shape = 1-(1-rim)*(1-interior)
resolved = shape*lerp(1,bridge,a)
areaProxy = (.42-.30*a)*(1-.35*strain)*c
mask = lerp(resolved,areaProxy,unresolvedFootprint)
rearCoverage = .975*mask
```

O=0の孔内は白くせず、半開きの縁に白い筋を残す。内部は年齢に応じて疎な残片へ弱まる。areaProxyは未解像領域を白い平均値へ再飽和させないための明示近似で、非線形面積の厳密積分ではない。cを直接使うので薄い輸送密度では白さも落ちる。細筋が灰膜へ戻らないか実画面で判定する。

同frame field.wのcoarse body/rim支持を最後に乗じる契約、birth優先・薄い深度gate・Filmとの合成は保持する。Geometryのbody1.25cm／rim5.5cm／9.5cm Boundsとground hold支持も維持する。coarse支持はliveness、光学の平らな内部は密度、隆起した縁は明示的に厚い光路のR6(c)を表し、これらを同じ量として扱わない。

細部だけを薄くすると、実Geometryの高い孔縁が灰色や暗い筋になる。そのため既存private Float4 fieldをv3へ更新し、未使用だったYのunlifted depthを、同じGeometryで求めた光学のcrownへ替える。Geometry contactとFilmの深度再構成は元の入力を保つ。

```text
Crown = rimSupport*live*(1-(1-c)^6)*(1-Wash.Leading)^2
transported = max(rearCoverage*field.w, Crown)
```

Crownは実際の隆起rimと同じ四tap／age／bridge／liveから作る。同frameの同三角形で読み、新resource／readを加えない。高い縁だけ厚い光路の白さを残し、平らな内部を埋め戻さない。`0≤Crown≤field.w`、最終maxもfield.w以下。両者は同じcohortなので、重複する二成分をprobabilistic unionでさらに白くしない。後段の既存birth/depth gateはこのmaxへ適用する。Crownは光学fieldのみで、Geometry位置／接線の式とBoundsは変えない。

## 四tapの滑らかな孔縁

GeometryのB mip4／R mip6の四tapを保持し、cell内fraction tx／tyにC1の `s(t)=t²(3-2t)` を使う。補間値は四texelの範囲内に残り、勾配には `s'(t)=6t(1-t)`、`n/scale`、既存のRawMaterialGradientを連鎖させる。

```text
sx=s(tx); sy=s(ty)
V=lerp(lerp(A,B,sx),lerp(C,D,sx),sy)
dV/du=lerp(B-A,D-C,sy)*(n/scale)*s'(tx)
dV/dv=lerp(C-A,D-B,sx)*(n/scale)*s'(ty)
```

Geometryの開口遷移幅は.05297→.12593（.060+.42857/2.6*.40）へ広げ、現在の格子で中間rimを拾いやすくする。最大高さ・Boundsを維持するが、遷移帯の実高さとrim位置は変わる。細部のview幅は元の値を保つ。

隣り合うatlas cell境界のvalue／gradient接続を滑らかにする。cohortの商微分、thresholdのage／coverage／bridge積微分、Fold後worldとFold前Wash restの分離を保持し、負／0の水平Jへ逆変換を追加しない。

C1はaffine fieldを厳密再現せず、すべてのworld勾配をC1にする保証ではない。cohort map自体と現在の約21cmの三角格子の制限は残る。fine appearanceは既存のview Lod／hardware linearサンプリングで、coarse support内を減衰する。fine孔とGeometryの境界が完全一致するとはしない。

## 閉じた泡筋

12side断面の3θ振幅を.10→.06、5θ/.06を2θ/.035へ変え、格子に対して高すぎる輪郭周波数を減らす。二neckの肩をlocal uの.065〜.16／.05〜.14へ広げ、急な輪郭切替を滑らかにする。肩は重なり得るが、thin／cutの有限な積で処理する。

出生ageへ先端最大.20秒、neck最大.06秒の静的な空間進みを加え、goneを `2.10+.1seed`〜`2.62+.15seed` へ前進する。先端と細い首から消散し、既存7.10〜7.45秒の全沈没倍率で周期端を隠す。curve・index・UV・頂点数と、同形状の前成功Motionを保持する。分裂は閉部品が地形へ沈む作者形状で、実fluid fractureや独立気泡solverではない。

## 予算と確認

24作者Pass／4History、4096nodes／32Native／8resources、閉Mesh20,260頂点／119,664indices、水格子169×193、Deferred256MiB／owned8MiB／Cook32製品64MiBを上げない。engine DLL再利用、変更したSceneのfocused CPU、独立微分fixture、実GPU Present／資源回収・性能／録画は[進捗](../plans/ocean-foam-tail-shape-progress.md)へ記録する。参照画質・全fine孔Geometry・安定60FPSの完成判断とは分ける。
