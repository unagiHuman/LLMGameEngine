# 物体で波が弱まる場（World Obstacle Field）v1

2026-11-06。ゲームが置いた岩などの物体の足元から、エンジンが 2 つの場を作り、シェーダーから地形の高さと同じ書き方で読めるようにする。波の作り方（どんな波を作るか）はゲームが持ち、エンジンは「どこが物体の陰か」「物体までどれだけ離れているか」を公開する。

経緯：tidal-cove で砕ける波を海岸全体へ広げたところ、波と白い塊が岩を素通りした。ゲーム側では岩を波の通り道から動かして直した（ゲームの `78fbc61`）。この仕様は、配置で避けずに済むための汎用の仕組みである。

## 公開 API（`Engine.Rendering.Vulkan`）

| 型 | 役割 |
|---|---|
| `WorldObstacleFootprint(Center, HalfExtents, Yaw)` | 物体の足元の楕円（world X/Z）。Yaw は `Matrix4x4.CreateRotationY` と同じ向き。`FromWorld(world, localRadius)` で配置行列から作れる（傾きは無視する近似） |
| `WorldObstacleShelter` | 波の進む向き `Direction`、陰が元に戻る距離 `Length`、陰の広がり `Spread`（m/m）、陰の底 `Floor`（0〜1） |
| `WorldObstacleFieldDomain` | 場の world X/Z 範囲。外側は端の値で clamp し、外側の軸の傾きは 0 |
| `WorldObstacleField.Create(width, height, footprints, domain, shelter)` | CPU で場を作る。2〜129 点/軸、物体 1〜4096 個 |
| `WorldObstacleField.Save/Load`、`Sample(Vector3)`、`Bake(...)`、`ContactSupport(distance, band)` | 保存（`WOF1`）、CPU 参照、焼く前の正確な値、接触の帯 |
| `WorldObstacleFieldAuthoring.Bind(shader, field)`、`Sample(binding, worldPosition)`、`ContactSupport(graph, distance, band)` | Compute と Material/Color の Fragment で読む |

`Sample` は `ShaderWorldObstacleSample(Distance, DistanceGradient, Transmission, TransmissionGradient)` を返す。

- **Distance:** 一番近い足元までの符号付き距離（m、内側が負）。楕円の正規化座標で f=|q|-1 とし、f/|∇f| の一次近似。円では正確。
- **Transmission:** 波の通しやすさ（`Floor`〜1）。物体の内側は `Floor`。物体の下流で、物体の奥行きの間に `Floor` 側へ下がり、`Length` m 先で 1 に戻る。陰の幅は下流へ `Spread` m/m で広がり、広がった比の分だけ弱まる。複数の物体の陰は掛け合わせる。
- 傾きはどちらも双一次補間の (d/dX, d/dZ)。

## 使い方（ゲーム側の最小例）

```csharp
// 岩の配置から足元を作り、波が +Z へ進む海岸の場を焼く。
var footprints = rocks.Select(r => WorldObstacleFootprint.FromWorld(r.World, new(1, 1, 1))).ToArray();
var field = WorldObstacleField.Create(97, 97, footprints,
    new() { Origin = new(-32, -40), Size = new(64, 64) },
    new() { Direction = new(0, 1), Length = 12, Spread = .15f, Floor = .15f });

// 波の Compute／Fragment で：高さに Transmission を掛け、傾きには積の微分を足す。
var obstacle = WorldObstacleFieldAuthoring.Bind(b, field).Sample(worldPoint);
height = g.Multiply(height, obstacle.Transmission);
gradient = g.Add(g.Scale(gradient, obstacle.Transmission), g.Scale(obstacle.TransmissionGradient, waveHeight));
var contactFoam = WorldObstacleFieldAuthoring.ContactSupport(g, obstacle.Distance, .6f); // 岩の際の泡の発生源に使う
```

泡を実際に見せるかはゲームの泡の仕組みによる。tidal-cove の浜の泡は薄い水の上にしか描かれないので、深い所の岩の際では別の泡の表現が要る。

## 形式と検査

- テクスチャは Width×(2·Height) の Data、Nearest、Clamp、mip なし。上半分が距離、下半分が通しやすさで、各 f32 を 4 byte に詰める（地形の高さ `WTH1` と同じ詰め方）。
- 読み出しは 4 点を復号して双一次補間。位置が有限でない、または復号値が壊れていれば NaN を返し、エンジンの GPU 検査が候補を拒否する。
- 拒否コード：`WORLD_OBSTACLE_FIELD_DOMAIN`／`_SHAPE`／`_FOOTPRINT`／`_SHELTER`／`_VALUE`／`_PAYLOAD`／`_POSITION`／`_CONTACT`／`_STAGE`／`_MEANING`、別の graph の位置は `SHADER_GRAPH_OWNER`。

## 確認

`eng/verify-world-obstacle-field.ps1 -OutputDirectory <new> [-Gpu]`。

- CPU：円の距離、物体の内側、下流だけの陰、回復、複数の掛け合わせ、向きの反転、配置行列からの足元、節点の再現、clamp、`WOF1` の往復、拒否、Compute／Fragment の生成。
- GPU：8 点で CPU 参照と一致（相対誤差の上限 2e-5）。陰、上流、内側の値と、GPU 資源の全回収。

## 対象外

- 回折、屈折、反射、波の数値計算。陰は作者が決める形で、物理の解ではない。
- 物体が動く場合の更新（場は不変。変えるには作り直す）。
- 足元は楕円だけ。メッシュの輪郭から正確な足元は作らない。
- Vertex stage での読み出し。
