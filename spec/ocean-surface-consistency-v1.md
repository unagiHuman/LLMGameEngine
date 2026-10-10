# 共通海面と描画頂点の集光参照 v1

2026-10-09。[ブラッシュアップB1](../plans/ocean-brushup-roadmap.md)の最初の制作入口。標準C#から型付きShader／Pass／Resourceを構成する。実行結果は[進捗](../plans/ocean-surface-consistency-progress.md)へ記録する。

## 共通recipe

`OceanSurfaceRecipe`は`(RenderShaderBuilder, parameterUv) -> OceanSurfaceExpressions`の公開factoryを保持し、`SampleParameter`で同graph／Compute／numeric UVを検査する。Position、TangentX、TangentZを返す。clock、係数、所有Resourceは作者が同じ宣言を閉包へ渡す。隠れた資源確保、独自clock、CPU評価、world逆写像は作らない。

`OceanSurfaceAuthoring`の`BlendHorizontal`は水平変位の岸taperと積の微分、`SetWorldHeight`／`AddWorldHeight`は変形後world XZの高さ勾配とchain ruleを扱う。`Normal`は完成した接線のcross、`HorizontalJacobian`は符号付き水平行列式を返す。world座標とnumeric座標を区別し、foreign graph／semantic／Stage違いは具体的に拒否する。逆写像の収束や泡の物理速度を保証するAPIではない。

```csharp
var shared = new OceanSurfaceRecipe((b, uv) => authoredSurface(b, uv));
var geometry = OceanGeometryAuthoring.Build(composer, grid, meshId,
    "ocean", bounds, shared.SampleParameter);
// 別の公開Computeのfactory内。undeformedUvは横変位前の格子座標。
var actual = geometry.SampleRenderedSurface(shader, undeformedUv,
    "causticGeometry", OceanGeometrySampleSpace.IdentityWorld);
// actual.Position／actual.Normalから公開Snell、receiver、GridSplatへ接続できる。
```

`authoredSurface`、bounds、receiverはゲーム側の制作関数・宣言である。実際の最小接続は[Tidal Cove](../assets/showcase/tidal-cove/CausticSurfaceRecipe.cs)。Catalogの`pipeline.numeric-buffer`にAPIと本仕様を登録する。

## 実描画面の参照

`OceanGeometrySurfaceSampling.SampleRenderedSurface`は既存`OceanGeometryComposition.Vertices`の同frame Retained RGBA32F streamを借りる。Position.xyz＋Normal.x、Normal.yz＋UV.xyの2texel／頂点を読む。格子の`a,b,a+1 / a+1,b,b+1`と同じ三角形、同じbarycentric重みを使う。三角形のPosition、正規化した補間頂点Normalを返す。後者は現在のRaster shading Normalであり、三角形のflat Normalとは異なる。

UVは変形前格子の[0,1]で、変形後world XZをそのまま渡さない。0／1端点を含む。非finite／範囲外は安全な添字で読み、結果をnonfiniteとして既存GPU候補検査で拒否する。CPU診断`Interpolate`は同じ入力を即時拒否する。壊れたNormal、形式・extent・寿命・未定義座標spaceも拒否する。producerのGeometry guard失敗を、後続frame成功へ読み替えない。

既定`Generated`はmesh座標でsemantic None。`IdentityWorld`は作者がinstance World=identityと明示する入口で、WorldPosition／WorldNormalを返す。一般Transformは作者が公開Shader演算で変換する。APIがinstanceのWorldを探索したり暗黙に変換することはない。`Interpolate`は完了頂点を読む診断であり、Simulationの権威ある浮力queryではない。

一つの座標space使用時は共通5 Native、既存1 Buffer dependency、6texel load。追加Pass／Buffer／History／clock／通常readbackはない。同graphの呼出しはNative契約を共有する。backendの所有・依存・検査・予算を経由して実行する。

## Tidal Coveの接続と近似範囲

Geometryを同じ`CoastalSample` factoryから構成し、描画の波形を維持する。Coarse／Nearの集光sourceは現在の生成頂点からchoppy、岸taper、event、runup、filmを参照する。Sourceの細波は既存clock、係数、Nyquist／cell filterを使い、横変位後の実world点で一回評価する。微細なheightと勾配を仮想面として加える。約67×58cmのGeometryに未解像の細波を追加しない。

`run.ps1 -CausticSurface Rendered`を既定とし、`Legacy`で旧FFT-height-patch方式を明示的に比較する。品質`Legacy／Sharp／Near`、clock、receiver、色、露出、Shadow、Temporalは独立した制作選択を維持する。旧modeは旧IRの構築順を維持する。

source massは変形前parameter cellあたり1の相対flux proxy。実面積×入射cosineや保存RGB輸送ではない。receiver集中へ別の1/Jを掛けない。Coarse8cell／Near16cellの残差上限は両axis各1mを維持し、外れ値のclamp／非active化で回避しない。miss／宣言depth帯外の既存inactive方針は維持する。一般mesh first-hit、連続面積flux、波面逆写像、中間帯域、時間微分は後続。

`--inspect-source`は制作選択、cell幅、座標、細波、mass近似を説明する。実GPUの位置／Normal比較は限定Probe、実Sceneのactive／残差は必要時mapping tensor captureで確認する。Source検査だけでGPU品質を認証しない。
