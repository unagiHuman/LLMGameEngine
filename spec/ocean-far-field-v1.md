# 水面を水平線までつなぐ（Ocean Far Field）v1

2026-11-06。有限の水面（`OceanGridDefinition` の網目）の外側に、何重かの輪の水面を足して遠くまで続ける。網目の外に水面が無く、端がまっすぐな線として見える問題への汎用の対策。

経緯：tidal-cove では水面と地形が x=±32 で終わり、浜から端の線が見えた。ゲーム側では範囲の外に岩の岬を置いて隠した（ゲームの `78fbc61`）。網目そのものを広げるのは、網目の上限（`OCEAN_GRID_SHAPE`）に近く、細かさが下がるので採らない。

## 公開 API（`Engine.Rendering.Vulkan`）

| 型 | 役割 |
|---|---|
| `OceanFarFieldDefinition { Grid, Rings, FirstDistance, OuterDistance, BlendDistance }` | 輪の数（1〜32）と、網目の端からの距離。輪 r の距離は 0、`FirstDistance` から `OuterDistance` まで等比で増える。頂点は最大 65,536 |
| `Distance(ring)`、`BoundaryVertex(k)`、`RestPosition(ring, k)`、`FarWeight(ring)` | CPU の参照 |
| `OceanFarFieldAuthoring.Build(composer, near, definition, meshId, id, bounds, farSurface?)` | 近くの水面（`OceanGeometryComposition`）の後に、輪の頂点を Compute で作る |
| `OceanFarFieldAuthoring.CreateGeometry(definition, meshId)`／`OceanFarFieldComposition.CreateGeometry()` | 輪の平らな初期メッシュ（近くの網目と同じ巻き方） |

## 形

- **輪 0:** 網目の外周の頂点を、近くの水面の GPU の頂点バッファから位置・法線・UV ごとそのまま写す。2 つのメッシュは同じ辺を共有するので、すき間はできない（GPU でビット一致を確認）。
- **輪 r:** 網目の長方形を距離 d だけ広げた長方形の上に置き、外周に沿った相対位置は輪 0 と同じにする。位置は「輪 0 の頂点＋平らな位置の差」から作者の沖の水面へ、`smoothstep(0, BlendDistance, d)` で移る。法線も同じ重みで混ぜて正規化する。
- **沖の水面:** `farSurface(builder, restWorldPosition)` で作者が指定する。省略すると `Grid.Origin.Y` の平らな面。FFT などの周期的な場を world 座標で読めば、沖のうねりを続けられる。
- **UV:** 近くの網目の UV をそのまま [0,1] の外へ線形に延ばす。

## 使い方（ゲーム側の最小例）

```csharp
var near = OceanGeometryAuthoring.Build(c, grid, "water", "water", nearBounds, factory);
var farDefinition = new OceanFarFieldDefinition { Grid = grid, Rings = 8, FirstDistance = 2, OuterDistance = 400, BlendDistance = 40 };
var far = OceanFarFieldAuthoring.Build(c, near, farDefinition, "water-far", "water-far", farBounds);
// Scene：輪のメッシュを登録し、近くの水面と同じ水の層の選択に入れる（背景の層からは外す）。
builder.AddMesh(far.CreateGeometry()).AddInstance("water-far", "water-far", "water", Matrix4x4.Identity, farObjectId, false);
```

水の見え方（反射、屈折、泡）は、水の層の画面処理がそのまま輪のメッシュにも掛かる。地形が網目の外で終わるゲームでは、輪の下に地形が無いので、屈折は背景（空など）を読む。浜が範囲の外へ続く場面では、地形も広げる必要がある。

## 検査と確認

- 拒否コード：`OCEAN_FAR_FIELD_DEFINITION`（輪の数、距離、頂点数）、`_VERTEX`（範囲外の頂点）、`_GRID`（近くの水面と網目が違う）、`_NEAR_LAYOUT`（近くの頂点バッファの形式）、`_SURFACE`（別の graph の沖の水面）、メッシュ名が近くの水面と同じなら `GEOMETRY_BUFFER_MESH_ID`。
- 確認：`eng/verify-ocean-far-field.ps1 -OutputDirectory <new> [-ShaderDirectory <fixed shaders>]`。9×7 の変位した網目と 5 重の輪を GPU で作り、輪 0 の全成分がビット一致、外側の輪が CPU 参照と一致（相対誤差の上限 2e-5）、法線が単位長、GPU 資源が全回収であることを見る。

## 対象外

- 網目の外での波の計算、海岸の効果、泡の場（輪は見た目の続きで、計算範囲は広げない）。
- 地形の延長。カメラ追従の輪。距離に応じた輪の細かさの自動調整。
- 実ゲームでの見え方と速度は未確認（tidal-cove へは SDK 公開後に組み込んで確認する）。
