# Camera 追従 Heightfield lattice の最小契約

2026-10-10。B4 の初回単位として、公開 `CameraHeightfieldLatticeAuthoring` から有界の矩形高さ格子を Camera の XZ に追従させる。宣言・Cook・Retained Geometry・前成功 Geometry History・Motion を既存基盤へ接続する。以下の限定 CPU／GPU と Tidal Cove の確認結果を記録し、一般 LOD や描画品質の完成とは区別する。

## 範囲

- `HeightOnly`／`Rectangle` を明示的に選ぶ。現在は `Choppy` を `CAMERA_HEIGHTFIELD_CHOPPY_UNSUPPORTED`、`StitchedRings` を `CAMERA_HEIGHTFIELD_RING_TOPOLOGY_UNSUPPORTED` として拒否する。
- 固定 indexed UV と三角形 `a,b,a+1`／`a+1,b,b+1`、Position／Normal／UV の 32 byte ABI、identity World の一 instance、対象 ObjectId を既存 guard で検査する。
- 格子の密度を変える LOD、ring、stitch、morph、choppy の inverse mapping、floating origin、遠景との完全な Depth／Motion 接続は次の実装単位。海の旧 choppy 表示をこの方式へ自動で置換しない。

## 制作と Camera 更新

`CameraHeightfieldLatticeDefinition` は格子形状、許可する左下 corner の範囲、全時刻の world Y の上下限を持つ。`SnapAnchor` は世界に固定する基準点、`CameraOffset` は Camera XZ に対する格子中心の移動である。`Grid.Origin.Y` は 0。Grid の既存 Origin は初期 CPU Mesh のトポロジーを作る値で、GPU の水平位置は corner が決める。

`SnapCamera` は `(eye.xz + offset - size/2 - anchor) / cellSize` の floor を取る。corner が宣言された可動領域を越える場合は許可される整数 cell へ clamp し、`WasClamped` を返す。入力 Camera に NaN／Infinity、許可領域に整数 cell が無い場合は拒否する。CPU と GPU の f32 corner の検査を揃えるため、各軸の `(abs(anchor) + max(abs(minCorner),abs(maxCorner))) / cellSize` が 4096 を越える宣言も拒否する。corner の lattice 整列許容差は 0.002 cell。

```csharp
var definition = new CameraHeightfieldLatticeDefinition(
    new OceanGridDefinition(65, 65, new(32, 32), Vector3.Zero),
    new(-24, -24), new(-8, -8), -4, 4)
{
    SnapAnchor = new(-16, -16),
    Deformation = CameraHeightfieldLatticeDeformation.HeightOnly,
    Topology = CameraHeightfieldLatticeTopology.Rectangle
};

var lattice = CameraHeightfieldLatticeAuthoring.Build(
    c, definition, "water-mesh", "water-grid", eye,
    (b, worldRest) => new ShaderCameraHeightfieldSurface(
        b.Graph.Constant(0f), b.Graph.Constant(Vector2.Zero)));
var motion = CameraHeightfieldLatticeAuthoring.BuildMotion(
    c, view, lattice, "water-motion", waterObjectId,
    RenderResourceLifetime.FrameTransient);

// time 等を既に更新した現在の shader に重ねる。
var placement = definition.SnapCamera(newEye);
currentShader = currentShader.WithParameter(lattice.Corner, placement.Corner);
```

factory は同じ Builder に属する Float／None の **絶対 world Y** と Float2／None の **world X/Z に対する勾配**を返す。`worldRest` は WorldPosition の `(x,0,z)`。波、terrain、泡の物質座標、固定 field の位相はこの世界地点を使う。格子が動いたことを波の時間・位相・固定 field の移動へ読み替えない。固定 field の有効領域、境界外の Clamp／Repeat／Clear、patch の許可領域は作者が明示する。水面 reader 自身は境界外の代替を行わない。

`WithCorner`／`WithCameraEye` は初期 Geometry Shader から新値を作る便利な入口。clock 等の他の更新を保持する場合は上記のように現在の Shader へ typed parameter を重ねる。低水準 `WithParameter` で許可領域外の finite corner を渡しても、GPU producer の検査が非有限 sentinel を返して失敗させる。

## History と Motion

Geometry の `Build` が作る **一つの NumericHistory** に現在頂点を保存し、`BuildMotion` がそれを共有する。旧固定 Geometry＋Motion と比べて History を増やさない。vertex buffer と Motion producer も対応する旧宣言を置き換える。履歴の owner が異なる組み立ては拒否する。

Geometry の corner は `NumericHistoryInputUniform`。前成功 stream の最初の Position と Normal／UV の 2 lane を実際に読み、cold の全 8 float ゼロ、または finite な前成功 corner、許可高さ、normal 長、UV=(0,0)、同じ世界 lattice の整列を検査してから現在頂点を作る。Uniform を warm 扱いにするための捨て読みではない。全ゼロは初期化状態であり、Position=(0,0,0) と正常 normal を持つ頂点は warm と判定する。

Height-only のため最初の頂点の XZ は前成功 corner そのものになる。Motion は現在の SurfaceUV を `(currentCorner - previousCorner)/size + currentUV` へ写し、前成功の三つの頂点を補間する。corner が同一の場合は UV をそのまま用いる。以前の格子の外に新しく現れた strip は安全な読み取り座標へ clamp しつつ **Valid=0** とする。clamp した端を有効な対応として使わない。

previous Camera、previous Geometry、対象 instance identity は既存 owner／Fence／guard が成功したフレームだけを基準にする。View の射影 validity と矩形の重複 validity が共に成立した対象水面だけが有効になる。対象以外は既存 rigid Motion を維持する。これは前成功地点の対応であり、遮蔽・disocclusion・履歴の色一致を保証するものではない。

`NumericHistoryInputUniform` を含む Plan では色の History を `RenderHistoryResetScope.View` に明示する。Camera 移動で保持する world numerical History と、同じ画面 UV を保持する History を同一に扱わない。NumericHistory の更新入力を採用しただけで色の Temporal が正しくなるという契約ではない。

## 現在波面の読取と失敗

`lattice.SampleRenderedSurfaceAtWorldRest(b, worldRest, prefix)` は現在 Retained stream の corner を読み、世界 XZ をその実格子の UV へ戻して既存 triangle reader を使う。同じ accepted stream を読んで Position／補間 Normal を得る。第二の CPU corner と同期する必要を作らない。Compute のみ、identity World。現在矩形の外側は非有限結果による拒否であり、暗黙の terrain や水面の繰返しはしない。

現在／前成功 corner と全高さは宣言 bounds 内で検査する。高さ／勾配の NaN、bounds 外の高さ、無効な前成功 metadata、許可外 corner は sticky numerical guard と Geometry guard の対象。候補の失敗は既存 candidate／旧版保持／所有回収の経路へ接続し、失敗を新しい History の baseline として採用しない。旧固定モードと既存 `OceanGeometryAuthoring.Build`／`GeometryDeformationMotionAuthoring.Build` の署名・Source は変更しない。

Native／nodes／resource、Pass／Buffer／History の既存容量を引き上げない。現在波面の world reader は origin 読取用の resource binding と 1 Native を追加するため、作者 Plan の既存容量内へ収める。複数 ring の単純な追加で容量を越える構成を完成扱いにしない。

CPU fixture は `artifacts/camera-heightfield-lattice/checks`。finite domain、snap／clamp、旧 CPU interpolator と 37 共通 UV の成分 bit 一致、格子移動・新露出・cold・metadata 不正を確認するためのもの。GPU guard、実 Draw の再投影、旧版保持、Scene の全予算は親工程が actual product を使って別に確認する。

## Tidal Cove の明示選択と限定確認結果

既定は引き続き `Fixed`。旧 choppy 波面と固定格子の Motion を維持する。`CameraHeightfield` は `run.ps1 -GeometryGrid CameraHeightfield`（ゲーム入力は `TIDAL_GEOMETRY_GRID=CameraHeightfield`）で明示選択する。Surface／Reference／Grid detail／Spectral time を必要とし、不適合な組み合わせは拒否する。

```powershell
.\assets\showcase\tidal-cove\run.ps1 -Mode Surface -CoastalQuality Reference `
    -GeometryGrid CameraHeightfield -GeometryDetail Grid -SurfaceTimeModel Spectral
```

この mode だけで `Choppiness=0` を明示し、97×97・64×56m の一矩形を使う。`SnapAnchor=(-32,-40)`、`CameraOffset=(0,-14)`、許可 corner は `[-40,-48]..[-24,-32]`。同じ Camera 時刻の `CameraEyeAt` から corner を求め、Geometry clock の更新と同じ Shader に重ねる。heightfield の `worldRest` を直接共通波面へ渡し、choppiness0 で不要な horizontal blend の登録を避けることで Native を3個減らした。helper Product-v1 と既存上限は維持し、Native32を越えた先行 v5 の失敗原本は残している。

集光の source／receiver 領域は世界に固定する。現在波面は `SampleRenderedSurfaceAtWorldRest` で同じ world rest 地点を実格子へ逆変換して読む。固定原点の UV を移動後の格子へそのまま使い、集光 source の世界地点だけを移動させない。FFT の周期、Terrain の Clamp、泡の Clear 領域は世界固定のままであり、格子が可動域端へ達すると clamp する限定構成である。

[CPU26確認](../artifacts/ocean-followthrough/lattice-cpu-v1.json)と[独立64×48 GPU fixture の12確認](../artifacts/ocean-followthrough/lattice-gpu-v3/report.json)は passed。GPU で完了した前成功三角形と前 Camera による独立 oracle は854画素、最大誤差 `4.470348358154297e-8`。新露出138画素は全て Motion Valid=0、現在289頂点の位置／勾配 normal／UV を確認した。corner＋clock 更新後も単一 NumericHistory の generation は維持され、owned cold restore、有限だが高さ bounds 外の候補の旧版保持、全 owner の回収を確認した。

[凍結 stage-v6](../artifacts/ocean-followthrough/stage-v6/freeze.json)／[実行条件](../artifacts/ocean-followthrough/recording-lattice-v6/run-conditions.json)／[実共有表示の131確認](../artifacts/ocean-followthrough/recording-summary-lattice-v6/summary.json)は、Windows CoreCLR／Vulkan・CoastSun／CoastalDay の限定結果。1080p producer／共有1440×810 scaled の480 Present、Camera479変更、`animationStep=.05` による24秒分の clock を進めた。24作者Pass／4Historyを維持し、全Historyの generation は1のまま、末尾 Frames は481。通常表示の画像 readback／CPU画像転送は0、producer／consumer／共有 handle は全回収した。Geometry NumericHistory と世界固定 Coast History を Camera snap ごとに reset する構成にはしていない。

同 run の実 Cook は Geometry `31 Native／1239 nodes／5 resources`、集光 map `31／988／5`、Motion `8／44／4`。Native32／nodes4096／resources8の上限内。[末尾の集光 map](../artifacts/ocean-followthrough/map-summary-lattice-v6.json)は全65,536 floatが finite、active11,318 cell、active residual 最大5.987563 cellで既存8 cell包絡内だった。末尾一枚の診断であり、全時刻の包絡 proof や除外光束の保存を示さない。

Profile の warmup／Capture frame を除く440件では GPU stage 中央値19.044224ms、Draw wall 中央値23.3074ms。Capture は近傍 frame へ影響し得る。24秒分の animation clock、共有 Present と warm History の確認を安定60FPSや参照動画の画質達成へ読み替えない。ring／stitch／morph／密度LOD／choppy格子／完全な遠景Depth・Motion、他Target／NativeAOT／SDK／全Scene保存容量は未確認または未実装のまま後続へ残す。
