# 泡の輪郭・孔縁と段階的な崩れ

2026-10-11。Tidal CoveのContinuous構成を対象にした、既存ゲーム側C#の制作契約。[部分水没](ocean-foam-submersion-v1.md)と[輸送泡の孔縁](ocean-foam-cohort-geometry-v1.md)を維持し、粗い閉泡の輪郭と後方の高い筋を調整する。実視覚・時間・費用の受理結果は専用progressへ記録する。

## 閉じた泡の形

`ShoreFoamClumpRecipe`の128 lobeを18side×6ring、30 strandを12side×17ringにする。Meshは20,260頂点／119,664indices、論理1,126,976bytesで、旧形から401,184bytes増える。Geometryの65,536頂点／196,608indices上限を維持する。頂点生成・法線・hash・uploadの費用増は実測し、細分化を高速化と扱わない。

lobeの局所輪郭は静的3倍角の振幅.14、連続clock付き5倍角の振幅.06を使う。既存の非対称crown、地表への追従、厚い前縁を保持する。頂点対応・indexと局所UVは候補内で固定し、前成功形状Motionと同frame Depth／exact Identityによる部分水没へ接続する。

strandは出生時の地表位置へ固定する。既存neckから4または5ring離れた第二neckを独立seedで配置する。第二neckは距離.035〜.105の支持、age `.72+.28*seed`〜`1.28+.25*seed`で細り、`1.42+.22*seed`〜`2.08+.20*seed`で地中へ沈む。第一neckと異なる時刻で残片を作り、後の波頭へ付け直さない。固定topologyを切り替えず、7.10〜7.45秒の全沈没を保持して7.5秒の周期境界を隠す。

## 微細な泡の高さ

既存owned RGBA Data atlasのRは密度、Gは細孔・grainの減衰、Bは後方孔のlevel-setを維持する。Aへ細孔capの高さを保存する。これは透過率やMaterial alphaではない。

`poreWall=4*pore*(1-pore)`、`A=(.55*(1-pore)+.45*poreWall)*grain`をbyteへ保存する。Dataのlinear area mipは各channelを独立に平均し、RGBをAでpremultiplyしない。coverageは従来のR／G／Bから求める。

閉泡Materialは既存の上下左右4tapのA差分、強度1.6、既存LOD fadeからTangent Normalを構築する。新しいread／resourceは追加せず、実Geometry Normal、有限TBN fallback、同Sun／Sky／geometry Shadowを保持する。

## 輸送された孔の排水と高さ

後方の同material座標とmean ageを使い、薄いbridge側から孔が開く速度を変える。Continuousのstrain追加は0で、次の同じ式を光学とGeometryへ接続する。

```text
age = Smooth(.25, 4.5, meanAge)
drain = .24 + .20*(1-R)
threshold = .18 + age*drain + .12*(1-coverage)
```

`coverage`は既存の年齢fade後の二乗core、Rは同atlasのbridge密度である。Geometryのthreshold勾配は `drain*dAge - .20*age*dR - .12*dCoverage`。双線形texel、輸送座標の商微分、bridge・rim・live支持の積微分を型付きC#で明示する。単なる時間noiseによる孔の移動を加えない。

孔のSmooth幅は `.020 + saturate(footprint/2.6)*.20`。Geometryでは既存中央2cellのfootprint約.42857mを使い、幅約.052967の正の有限区間になる。光学は画素footprintに応じた可変LOD、GeometryはB mip4／R mip6の固定4tapを使う。同じ排水式でも読取mipと解像度は異なり、細孔の輪郭が完全に一致する契約ではない。

後方bodyを最大1.25cm、孔縁を最大5.5cmへ調整し、和の保守包絡を6.75cmとする。既存9.5cmのBoundsを縮めず保持する。fresh Wash Leadingの逆支持、地表上最大1.8cmのwet residue、3mmのC1 positive-part、fold後の実接線による微分は維持する。

## 実行と確認範囲

新Pass／History／Native宣言／Shader resourceは0。24作者Pass／4History、4096nodes／32Native／8resourcesと既存owner容量上限を維持する。Cookの実node数、CPU生成時間、GPU時間、容量・回収と実動画は測定製品を識別してprogressへ記録する。

泡は重なる閉Meshと解像範囲内の海面reliefで制作する。流体・気泡の物理破裂、全孔縁の独立閉Geometry、完全な水面交差solver、参照動画品質の達成を意味しない。実画面の輪郭・細孔・自然な崩れ方を確認して受理し、限定検査の通過だけで完成と扱わない。
