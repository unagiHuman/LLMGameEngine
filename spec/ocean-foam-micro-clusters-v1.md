# 近景の小泡群・分岐と孔縁の配置

2026-10-11。Tidal CoveのContinuous／Reference／Spectral／Material構成を、既存の公開C# Geometry／Material／Shader APIで制作する。[前工程](ocean-foam-tail-shape-v1.md)の密度・C1孔縁・private Float4 field v3を保持する。新engine API、固定Pass列、保存schema、予算引上げを追加しない。

## 小さい閉泡へ形状予算を配分する

旧128lobeの主泡はX半径20.5〜31.5cm、固定12.5cm程度の中心高さで、大きく滑らかな塊になっていた。64の不等間隔clusterへ各3前泡＋1後残片を置き、256の小lobeへ変更する。X半径3.5〜10.5cm、Y半径1.7〜4.7cm。中心高さを半径に合わせることで露出した小泡の厚みを残し、旧大塊の高さを持ち込まない。群の内側は異なる半径・位置が重なり、群間には小さい切れ目を残す。

小径lobeは16side×3ring。角度分割は旧18sideより少ないが、world半径と輪郭の弦誤差を減らす。低い小泡へ垂直分割を配分するもので、すべての輪郭を高精細化する保証ではない。新旧topologyは異なるが、一つの受理済み候補の内部では固定index／ID／付着UVを保持する。動いている旧候補の頂点列へ新topologyを流用しない。

閉筋は12root×3の36本。主長さ.62〜1.10m、名目半幅1.2〜2.6cm、14side×13ring。主curveのうねりをlength比例にし、短い筋でも接線のX符号を保つ。短い二本の枝は親curveの位置から生まれ、先端と二neckから縮み・沈む。出生clock、固定curveとUV、独立した細り、7.10〜7.45秒の全沈没を保持する。閉部品は重なるshellで、溶接された一つの流体meshや独立気泡solverではない。

同じ非発光Foam Material、付着UVとData atlas Aの凹凸／Gの陰影、同Sun／Sky／geometry Shadow、前成功の変形Motion、exact-ID閉泡のTemporal最大.308を使う。新Material／Pass／Historyは作らない。

初回実画面では、泡本体だけを小さくしたため、最大14cmのfresh水際reliefと約2.7cmのFilmの下へ隠れた。この候補を画質として受理しない。最終はfresh水際reliefを3cmへ縮め、同じsupport／形状の正確な積勾配、field.xとその高さ比を保持する。小泡もlobeのgrown／strandのemergedに比例する3cmの作者wash座面へ置く。小泡の本体厚みと地面からの総高さを分け、総高さは10cm内に留める。支持がゼロになると座面も消え、周期端は完全に沈む。現在のFFTやrasterをCPUへreadbackした接触ではなく、有界な作者推定である。

## 近景の格子配置

水格子169×193／32,617頂点／193,536indicesを保持する。既存のUV knot0／1/6／5/6／1に対応するREST Xを `(-32,-15,9,32)` から `(-32,-12,6,32)` へ変更する。中央112区間は24m→18m、21.43cm→16.07cm。Z `(-40,-8,5,16)` と中央128区間10.16cmを保持する。外側Xの格子は粗くなるため、一般Camera LODや全域の品質向上とはしない。

CPU／ShaderのRest・Parameter逆写像とNearCellを同時に更新する。現在のUVからRESTを復元する反射・集光等は同じ写像を使う。knotは整数頂点に重なり、一つの連続topologyを維持する。Shader位置とworld接線、Fold後world／Fold前Wash restの契約、成功済み頂点からのMotionを保つ。

輸送孔のB mip4／R mip6、同四tapのC1補間、Geometry開口幅.125934とfootprint.428571mを据え置く。細分化と同時にmip／幅を縮め、隆起した細縁を取り落とす変更はしない。Bの32.5cm texel、商微分のcohort map、三角形で補間したcoarse支持の制限は残る。

## 粗いCrownと細い孔の接続

従来の`Max(fineDensity*W,Crown)`では、coarse三角形のCrownがfine孔の空隙を橋渡ししていた。Signalだけ、既存の同material座標／age／footprintから求めたopening Oを再利用する。

```text
fineAperture = lerp(saturate(4*O), 1, unresolvedFootprint)
transported = max(fineDensity*W, Crown*fineAperture)
```

gateは0〜1。解像した空孔では0、未解像領域では1へ戻る。Crown≤Wから最終値≤Wを保ち、平らな白面を埋め戻さない。opening .25ではsaturateの勾配が変わるため、値の連続性とすべての勾配のC1を混同しない。

private `RearCoverageWithAperture`は現在のcoverageと同じ計算からoutでgateを返す。Sand等のscalar入口はgateを作らず、既存coverageを使う。新しいatlas読取／Native／resourceは追加しない。孔の欠けは光学側であり、coarse Geometryに2cmの閉孔を作る実装ではない。

## 確認と予算

閉泡は19,424頂点／113,040indices／1,073,728論理bytes、旧版より53,248bytes減。24作者Pass／4History、4096nodes／32Native／8resources、Geometry65,536頂点／196,608indices、Deferred256MiB／owned8MiB／Cook32製品64MiBを保持する。

実Sceneのfocused CPU Inspectで閉辺、同clock hash、候補内UV／topology、形状Bounds／Normal／選択時間step、小泡の高さ・幅、全水格子のREST↔Parameter、単調性・knot・中央cellを確認する。実GPUの新製品、1080p共有Present・Camera移動・資源回収と録画は[進捗](../plans/ocean-foam-micro-clusters-progress.md)へ対応付ける。

大きな青緑色の水面波頭は閉泡とは別Geometryで、本工程の小泡化だけでは変わらない。広い灰白い水膜、参考動画の気泡密度・自然な流体破断、一般Scene／全Camera品質、安定60FPS、完全owned8MiB／SDK／NativeAOT／他Targetの認証は別工程。
