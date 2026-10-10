# Camera 追従 Heightfield の非一様多段格子 v1

2026-10-10、10.90。[矩形 Camera lattice](camera-heightfield-lattice-v1.md) に続く B4 の限定実装契約。Windows CoreCLR／GPU1で公開非一様格子、現在波面reader、前成功MotionとTidal Coveの1080p共有表示を確認した。Source・Build・保存・回収と失敗原本は [制作進捗](../plans/ocean-lod-progress.md)／[verified completion](../artifacts/ocean-lod/completion.json) に記録し、一般LODや参考品質の完成と区別する。

## 実装範囲

一つの 97×97 indexed rectangle の world-XZ 配置を非一様にし、近景の密度を保ちながら外側へ cell を広げる。既存の 32 byte Position／Normal／SurfaceUV、単一 Geometry producer、前成功頂点の NumericHistory と Motion producer を使う。複数 Mesh／Pass／History を単純に足して既存容量を越えない。

これは一つの連結した矩形 topology の密度 LOD である。隣接 cell は同じ端点を共有し、独立 ring の T-junction を持たない。公開 `StitchedRings` の実装、別 topology の stitch、水平 choppy displacement の inverse、floating origin と同一扱いにしない。既存 `Rectangle` の一様配置と既存 `StitchedRings` 拒否は、それぞれの契約として維持する。

高さは作者の公開 C# factory が返す絶対 world Y、勾配は同じ高さの world-XZ 微分。非一様配置の parameter 微分を world 勾配へそのまま置き換えない。World identity・HeightOnly を明示し、未知形式や不正な配置は具体的に拒否する。

## 配置・補間・現在波面

格子の world 軸配置は有限かつ単調増加で、全 cell の幅が正である。`Lod = new CameraHeightfieldLatticeLod()` で近景／中景／外周の cell scale `.5 / 1 / 2` を明示する。既存一様配置は `Lod=null`。LOD の `Grid.Width-1`／`Grid.Height-1` は8の倍数を必要とし、不適合な宣言を `CAMERA_HEIGHTFIELD_LOD_GRID_SHAPE` で拒否する。

各軸の parameter UV の境界は `.125 / .25 / .75 / .875`。central half は最細、両側の次の quarter は基準幅、外側 quarter は2倍幅であり、全 extent は宣言した `Grid.Size` のまま。配置は各 cell 内で affine とし、隣接頂点を共有する。`CameraHeightfieldLatticeDefinition.ParameterToWorldOffset` が parameter UV から corner に対する world offset、`WorldOffsetToParameter` がその逆変換を返す。`CellSize` は最小 cell と Camera の world snap step を返す。逆変換は有限な rectangle 外 offset を extrapolate し、Motion が範囲外を Invalid にできるようにする。

世界に固定した snap 基準から Camera 配置を決め、格子の移動を波の clock、seed、泡の material 座標や terrain 領域の移動へ変換しない。

同じ layout を次のすべてへ接続する。

- Geometry producer の parameter UV → 現在 world-XZ。
- 現在 accepted stream の world-rest XZ → parameter cell と三角形。
- 前成功 stream の world-rest XZ → 前成功 cell と三角形。
- CPU 診断の forward／inverse、cell 幅、Bounds。

非一様配置に一様矩形用の `(world-corner)/size` だけを用いると、別の三角形を読んでしまう。世界から layout の逆変換を行い、実際の固定 index 列 `a,b,a+1`／`a+1,b,b+1` の補間を選ぶ。近景／遠景の transition、端点、両三角形、snap 前後を対象に照合する。

現在波面 reader は現在 Retained vertex stream から得た accepted corner を用いる。集光の source／receiver atlas は世界固定のまま、同じ world-rest 地点の現在描画三角形を読む。領域外を clamp して有効な波面として返さず、明示的に拒否する。FFT Repeat／terrain Clamp／foam Clear の境界政策は各作者 field に属する。

## Motion と History

現在 pixel の SurfaceUV は mesh の固定 parameter 座標である。非一様 forward 配置で現在 world-rest XZ を求め、前成功 corner と同じ layout の inverse から前成功 UV／三角形へ写す。current index と同じ previous index を読むだけの対応にしない。

前成功 Rectangle との重複の外に新しく現れた strip は安全な読取座標へ限定しながら Valid=0 にする。Camera の前成功 projection validity と Geometry 対応 validity を共に扱う。対象以外の instance は既存 rigid Motion を維持する。

Geometry と Motion は一つの NumericHistory owner を共有する。候補失敗・数値失敗は既存旧版保持へ接続し、失敗した現在頂点を次回の baseline へ採用しない。色の History は View scope、world numerical History は Camera snap のたびに reset しない。最終実Sceneの4History世代は全1、720Present後の末尾Framesは各721だった。

## Tidal Cove の明示 CameraLod

新 mode は `GeometryGrid=CameraLod` を明示して選ぶ最小安全構成とする。旧 `Fixed`／`CameraHeightfield` の選択・波の係数・Geometry detail を自動変更しない。Reference Surface／Spectral time／HeightOnly を必要とし、不適合な要求を拒否する。

97×97・extent64×56mを維持し、最細 cell は基準の半分の約 `(0.333,0.292)m`、middle は従来基準の約 `(0.667,0.583)m`、最大 far cell は基準の2倍の約 `(1.333,1.167)m` とする。Camera snap は最細 cell の幅。可動 corner は `[-40,-48]..[-24,-32]`、`SnapAnchor=(-32,-40)`、`CameraOffset=(0,-14)`。同じCamera時刻のcornerとGeometry clockを一つのShader候補へ更新する。

```csharp
var definition = new CameraHeightfieldLatticeDefinition(
    new OceanGridDefinition(97, 97, new(64, 56), Vector3.Zero),
    new(-40, -48), new(-24, -32), -4, 4)
{
    Lod = new CameraHeightfieldLatticeLod(),
    SnapAnchor = new(-32, -40),
    CameraOffset = new(0, -14)
};
var lattice = CameraHeightfieldLatticeAuthoring.Build(
    c, definition, "water-mesh", "water-grid", eye,
    (b, rest) => new ShaderCameraHeightfieldSurface(
        b.Graph.Constant(0f), b.Graph.Constant(Vector2.Zero)));
Vector2 worldOffset = definition.ParameterToWorldOffset(parameterUv);
Vector2 recoveredUv = definition.WorldOffsetToParameter(worldOffset);
```

例は平面factory。callerは `OceanGeometryAuthoring.CreateGeometry(definition.Grid, "water-mesh")` の固定indexed Mesh、一つのidentity World instance、対象ObjectIdとfull-precision SurfaceUVを持つDeferred Viewを提供する。Motionは既存の同じ`BuildMotion`、現在波面は`SampleRenderedSurfaceAtWorldRest`へ接続する。

この mode の主 FFT は最小波長を **4m** にする。最長波長 24m、同じ seed、風と既存 RMS 校正を用い、同じ設定から Height／正確な Rate の両 slot と event／contact の共通波面を作る。現在高さと rate を異なる band から組み立てない。

軸ごとの 1.25 の Nyquist 余裕を用いると、最大 cell に必要な最小波長は `2*max(cell)*1.25 ≈ 3.333m`。4m はこの線形 FFT band 条件を満たす。既存 2m 最小波長を粗い cell へ無条件に載せ、Geometry の拡張を anti-alias filter 完成としない。

これは CameraLod 全域で共通の 4m cutoff であり、近景 2m band と遠景 4m band を連続的に交換する局所 spectral LOD ではない。局所 filter・transition の height／勾配 product rule は次工程へ残す。

## 細波・残余と水の照明

CameraLod の Geometry detail は明示 **Virtual** とする。現行 [Geometry detail](ocean-geometry-detail-v1.md) の `GeometryRippleCell`／Gaussian／mask は一様格子用であり、これを外周へそのまま使わない。既定 Bands の有限 8 mode、world 位相、同 clock と宣言 exposure は Normal／反射／屈折／集光へ残す。

この限定構成では represented analytic Geometry detail を `G=0` とし、要求細波を `P`、残余を `R` とすると `R=P`。producer の細波 height 追加と残余の `A*G` 差引きを共に無効化し、片側だけを変更しない。既存の白波 shell・現在 Coast relief はそれぞれ別の実 Geometry 成分として維持する。泡のclockが存在するだけでGを追加せず、`usesGeometryDetail && clock`を条件とする。最終実Geometry IRには`tidalGeometryRippleTemporal`が無く、`tidalWhitewaterLobeMode`とCoast reliefのNativeは保持されている。

BRDF の消失 power は従来どおり `fullSlopeVariance-targetPSlopeVariance`。Geometry detail を止めたことを追加の lost power・反射光量へ変換しない。Near／Coarse 集光も要求 source filter の細波を一度だけ評価する。

後で近景 G を復活させる場合は、同じ現在 layout／corner の `W_LOD` を producer とすべての residual reader へ接続し、`h=A_shore*W_LOD*G`、`grad h=A*W*grad G+G*(W*grad A+A*grad W)` を使う。height だけの fade、cell ごとの不連続 mask、負の残余を 0 へ clamp する実装は行わない。

## 診断・容量・限定受理

Inspect は mode、非一様 layout、最小／最大 cell、extent、FFT cutoff、Geometry detail の解決、最大 cell の Nyquist 余裕、HeightOnly／Choppiness0、境界政策を返す。[現在のCPU Inspect-v5](../artifacts/ocean-lod/inspect-lod-v5.json)から制作選択を確認でき、作者Passと実GPU producer、vertex HistoryとMotionの対応を辿れる。

[診断だけの修正](../artifacts/ocean-lod/metadata-fix-v1.json)では、stage-v3の誤表示`whitewaterLobeModeCount=0`を3へ直し、FFT4〜24mとVirtualでも白波shell／Coast reliefを保持する説明を明示した。CPU Compile／Inspectはpassed。他のscalar／metadataは全一致。現在診断の[frozen stage-v5](../artifacts/ocean-lod/stage-v5/freeze.json)と実GPUのstage-v3／live-v4を区別する。Module.csの`SourceInspection.Describe`だけの変更で、他23game入力とFrame／Compose／Parametersは不変、追加GPU runは行っていない。

確認は変更した契約へ絞る。CPU forward／inverse、cell 単調性、Bounds、実現在 vertex、両三角形の現在 reader、前成功 world 対応、new strip invalid、旧 Rectangle 経路、失敗旧版保持、保存の cold restore と owner 回収を区別して記録する。旧全 suite の再実行や件数の合算を完成条件にしない。

LODはGeometry／world readerへ各1、Motionへ2つのNative forward／inverseを追加し、追加Pass／Historyは0。nested式を既存64括弧上限内で扱うため型付きgraphの独立callに分け、上限を緩和しない。旧`Lod=null`の実Geometry／Motion CanonicalJsonと生成function.slangは10.89原本へbyte完全一致した。

[CPU15確認](../artifacts/ocean-lod/cpu-v1.json)／[独立17格子GPU17確認](../artifacts/ocean-lod/gpu-v1/report.json)はpassed。全289頂点、3段の実pitch、現在world7queryと実三角形の差最大`2.384185791015625e-7`、前成功855画素の三角形＋Cameraとの差最大`4.470348358154297e-8`を確認した。new strip141画素は全Invalid。cold Motion、owned cold restore、有限Bounds外candidateの旧save／画面／revision保持、全owner回収を含む。旧null比較はGPU17の内訳であり、過去suiteの再実行や件数合算ではない。

同一[frozen stage-v3](../artifacts/ocean-lod/stage-v3/freeze.json)／Product-v2の[最終実Scene](../artifacts/ocean-lod/live-v4/live.json)／[集計](../artifacts/ocean-lod/summary-v4/summary.json)は1080p producer／共有1440×810 scaledの720Present、Camera719変更、通常画像転送0、正常回収を確認した。24作者Pass／4History、Native32／nodes4096／resources8を維持し、今回実node最大3256。warmupとCapture frameを除く632queryのGPU stage中央値18.795984ms、Draw wall中央値22.41445ms。stageは共有copy／Presentを含まず、Capture近傍の影響が残る。旧runとの条件は異なり速度pair比較ではなく、安定60は未達。

4m の線形 FFT cutoff は、非線形 runup／Film／whitewater smoothstep の高調波、急な terrain edge、Coast relief、全時間の可視 alias を保証しない。一般 choppy LOD、独立 ring stitch／morph、局所 spectral filter、遠景 clear 海と完全に連続する Depth／Motion、参考映像の品質、全 Scene owned8MiB、安定60、SDK／NativeAOT／他 Target は残務である。
