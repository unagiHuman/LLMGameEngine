# 水際の泡厚み・細かな気泡と同frame支持

2026-10-11。[進捗](../plans/ocean-waterline-volume-progress.md)。[先端泡帯の前工程](ocean-waterline-edge-v1.md)で位置と白い孔を接続したが、薄い膜状の見た目が残った。今回は、先端の実Geometry厚み、泡専用の細泡照明、既存輸送状態による輪郭の時間変化を制作する。仕様の記載を画質受理や実GPU成功と扱わない。

対象はTidal Coveの明示Reference／Surface／Continuous／CoastalParametric／Virtual／Spectral／Material構成。制作は標準C#の型付きShader／Geometry／Resource APIを使い、EngineにSample専用の固定描画分岐を追加しない。一般に再利用できる同frame頂点fieldとcoverage callbackを公開し、海の支持・高さ・気泡の形はゲーム側に置く。

## 高さを加える前の水際を保持する

Geometryで、rim／輸送尾部の持上げ／Continuous foldを適用する**前**のFilm水面高と同じ静的地表高からdepthを求める。depthの2→4mm立上がり、22→26mm減衰と、地表高−.12→.02m立上がり、.35→.50m減衰を掛けた有限支持を使う。後で持上げた水面のdepthから支持を作り直さない。泡の厚みで元の薄水帯を外れ、支持が自己消去される循環を避ける。

ゲーム側の`ApplyWaterlineRelief`は、この支持に二つの滑らかなlobeを掛け、最大5.5cmのworld高さを加える。支持とlobeの積微分を含む勾配を同じGeometryへ適用し、Boundsにも上限を含める。粗格子には解像できる丸い隆起を置き、cm単位の気泡をGeometryへ直接載せない。Motionは前成功頂点を使う既存経路を続け、離散更新から架空の連続時間微分を生成しない。

高さと表示に必要な値を、同じGeometry producerのFloat4 companionへ保存する。

| 成分 | ゲーム側の意味 |
| --- | --- |
| x | 持上げ前の有限水際支持 |
| y | 持上げ前のFilm depth |
| z | 今回加えたrim高さ |
| w | 同じ静的地表高 |

`OceanGeometryAuthoring.BuildWithVertexField`は、factoryから`OceanSurfaceExpressions`と`ShaderExpr<ShaderFloat4>`を受け、既存Geometryとfieldを一つのComputePairで生成する。fieldは同じ`Grid.BufferExtent`、Retained／Rgba32Float、各頂点の二つのlaneに同じ値を保持する。追加producer Pass／History／Geometry ABI変更はない。旧`Build`経路と旧Position／Normal／UVの意味を維持する。

## 実際に描いた三角形を読む

Signalは同frameの実raster `SurfaceUv`から`Field.Sample`を呼ぶ。world-XZによるfold面の逆引きや、UVの空き成分への詰込みを使わない。cell内の`fx,fz`に対し、公開index topologyと同じ三角形を補間する。

| 三角形 | 頂点 | 重み |
| --- | --- | --- |
| `fx+fz<=1` | `a,b,a+1` | `1-fx-fz,fz,fx` |
| `fx+fz>1` | `a+1,b,b+1` | `1-fz,1-fx,fx+fz-1` |

整数texelのlane0を三点読み、型付き演算で補間する。writerの追加Nativeは0、readerは安全なcell生成と有限値検査の一つのNativeを共有する。UVは有限の[0,1]、同builderのFloat2／Noneを要求し、所有者・layout・binding衝突を具体的に拒否する。不正UVは先に安全なcellへ退避してload範囲を守り、最終結果を不正として拒否する。範囲外のUVをclampして別の水面値として受理しない。

`WaterSurfaceAppearance.FoamCoverageWithVisibility`は、既存water maskを受け取る明示callbackで、`FoamCoverage`と同時指定できない。maskには現在のdepth／facing／monotonic判定が含まれる。ゲーム側は`Graph.When`でこのmaskの外のfield readerを評価せず、clearや別objectのSurfaceUvを水面のUVとして読まない。strict readerの契約を弱める方法ではない。追加mask resource／Pass／Historyは作らない。

CPU用`Field.Interpolate`は同じ三角形と二laneの一致を検査する診断入口。GPUへの不正値注入や、一般の権威あるsimulation queryの代わりにはしない。

## 泡の厚みと細泡の照明を分ける

先端の光学coverageはproducerから受けた支持に従い、既存owned atlasによる孔を最後に掛ける。一定入力coverage.65を同じdetailで読み、正規化後のSmooth(.08,.5)と最大.98で白い密部と空の孔を分ける。旧輸送泡の表示を先端支持で抑える扱いを保ち、孔を旧泡で埋めない。

細泡は75mm／32mmの二帯域、相当高さ4mm／1.5mmの閉じたcapで作る。cell境界より内側で高さと勾配が零へつながるC2形状を使う。既存Bandsと同じfootprint推定政策で未解像成分を減らし、勾配とbounded cavityを**FoamRadianceだけ**へ接続する。同Sun／Sky／geometry Shadowと現在の泡coverageを使い、coverageは一回だけ合成する。

これは泡の細部照明であり、水の共有Normal、Snell屈折、SSRの法線を変更しない。細泡のcapを実Geometry気泡やgeometry Shadow rayの自己遮蔽と呼ばない。world-XZの局所近似であり、fold面の一般surface basisに沿う細部や独立した泡体積は別工程。

`WaterSurfaceAppearance.SurfaceCoverageFromFoam`は、現在positionと既に解決した最終光学foam coverageを受ける公開callback。ゲーム側で`max(旧Film coverage, foam coverage)`を返し、持上げ後の水深で先端を再分類せずに表示する。追加texture／Normal依存／隠れたcontact queryは0。`SurfaceCoverage`、`SurfaceCoverageFromPosition`、`SurfaceCoverageFromFoam`のうち二つ以上の指定は`WATER_SURFACE_COVERAGE_CONFLICT`で拒否する。数値の有限性／[0,1]検査と、inactive／diagnosticの既存規則は維持する。

## 出生と時間変化

新しいedge出生は、Coast simulation側で持上げ前のFilm／地表支持と符号付きflowから作り、既存Coast Historyのcoverage・mean age・material coordinateへ接続する。今回のrim高さを出生へフィードバックしない。flowによる既存advectionは続ける。

先端detailは、生きている輸送materialの平均年齢と座標を使う。coverageが既存のlive閾値を下回った座標は現在の局所UVへ戻す。年齢erosionは.25〜4秒・最大loss.35、split応答は.25〜3.5秒・最大loss.30。保存される状態は既存mean cohortで、個々の気泡identity、複数cohortの厳密な出生時刻、gas量は追加しない。

細泡半径はglobal clockによる連続したbreathingを使う。cell切替でcapが不連続にならない構成だが、粒子の出生・合体・破裂をHistoryに保存するモデルではない。長時間の固定孔、ちらつき、移動時の細部消失は実動画で確認する。

## 容量・上限と受入

Continuous＋Materialで未使用だったflow **export**だけを省く。simulation内部のflow／輸送を削除しない。97×193のcompanion fieldは599,072 logical bytes、export削減は524,288 bytesで、差は+74,784 bytes。これは論理容量であり、native allocationや実GPU peakと区別する。

24作者Pass／4History、Native32／nodes4096／resources8、Graph96の既存上限を維持する設計。新しい実GPU候補で実際のCook・実行・回収を確認するまで、全Shaderの認証や性能維持を主張しない。[進捗](../plans/ocean-waterline-volume-progress.md)に最終製品・凍結Source・測定条件と結果を記録する。

受入対象は、動く実水際の丸い厚み、cm気泡の明暗と孔、前進・後退時の年齢変化、泡と水の光学応答の整合、移動Cameraでの継続表示、通常画像転送0と資源回収。限定Windows CoreCLR／GPU1のEngine v2・stage-v5を900Frame／Camera899変更で実行し、通常転送0・全回収を確認した。CPU29確認と実動画・性能は[進捗](../plans/ocean-waterline-volume-progress.md)へ記録。細泡の規則的配置と薄膜状の区間が残り、参考動画全体の品質、60fps時間品質、gas／流体solver、spray、一般connected-front分類、安定60FPS、完全owned8MiB、全root／SDK／NativeAOT／他Targetの認証は含めない。
