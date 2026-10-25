# 受信面に応じたShadow深度補正

2026-10-22。比較補間PCFに、明示的な幾何法線を渡すopt-in overloadを追加する。固定biasは引き続き残り、既存の引数だけの呼出しは従来の比較を使う。Shadow宣言・80/384byte uniform・GPU画像のlayoutは変えない。

## 公開API

- `ShaderGraphBuilder.ShadowVisibility(shadow, worldPosition, geometricNormal)`。
- `ShaderGraphBuilder.DirectLighting(surface, worldPosition, viewDirection, shadow, geometricNormal)`。BRDFにはsurface.Normalを使い、影の受信面には別のgeometricNormalを使う。
- `ShaderGraphBuilder.GeometricNormal(gbuffer)`。同じObject IDの隣接DepthからWorldPositionを復元して法線を計算する。左右／上下それぞれで近い隣接点を選び、背景・別物体を跨がない。隣接面が求まらない細い輪郭では保存されたSurface Normalへフォールバックする。要求したshaderだけに追加読出しが生じる。

新overloadはInterpolated filterで使う。WorldNormal以外の引数、他graphの所有物、不正なIR形状を拒否する。実GPUの非有限／ゼロ法線は既存finite guardを失敗させ、候補の画像を受理しない。

## 比較方法

WorldNormalと投影の局所Jacobianから、Shadow UVに対するdevice depthの傾き `dz/du, dz/dv` を求める。各PCFサンプルのtexel中心と受信点のUV差に応じたsigned depth差を加え、その点での受信面深度とShadow mapを比較する。

各cascadeが自分の投影とmap sizeを使い、Refit後も同じ計算を行う。受信点を一律に光へ押し出す補正は加えない。法線マップによる陰影を幾何法線として渡さない。ほぼ光と平行な面で局所深度勾配が不安定になる場合は、既存の固定bias比較へ戻す。

単一の局所平面を仮定する方式であり、細い輪郭／急な曲率・隣接triangleや低解像度の輪郭aliasをすべて解消するものではない。比較補間の重み・cascade境界のblend・map所有・値のatomic更新とrollbackは既存契約を維持する。

技術背景：[Microsoft Cascaded Shadow Mapsのper-texel depth bias](https://learn.microsoft.com/en-us/windows/win32/dxtecharts/cascaded-shadow-maps)。画質／Runtimeの実行結果は[進捗](../plans/instant-game-shadow-bias-progress.md)へ記録する。
