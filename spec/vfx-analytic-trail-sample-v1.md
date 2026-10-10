# 連結トレイルの制作サンプル

2026-10-09。[Trail Lab Source](../assets/showcase/vfx-trail-lab/README.md)は、二つの光が台座を旋回する有限の演出。既存の公開Compute Geometry、Additive HDR、MultiScale Bloomを使い、エンジンのBackend／packet／保存schemaへ新しい分岐を追加しない。結果と確認範囲は[制作記録](../plans/vfx-trail-sample-progress.md)へ保存する。

`Samples.VfxTrail.TrailRibbonDefinition`はゲーム側の再利用可能な制作helper。固定topologyの`CreateMesh`、GPU頂点を作る`Compose`、finite timeの`WithTime`、`Bounds`／`VertexExtent`、診断用`EvaluatePath`、通常Material Surfaceの`Material`を公開する。配布engine DLLの新しいtrail APIとして扱わない。

二本それぞれ80segmentのindexed stripに、先端2quad／火花24quadを同じMeshへ置く。512頂点のうち324がstrip、8が先端、96が火花、84が未描画padding。隣接segmentは実際に頂点を共有してtriangleで連結する。前の魔法弾のbillboard残光と区別する。全体でidentity Worldの一つのAdditive instanceを使い、CastShadow=falseとする。

RGBA32Floatの固定256×4 bufferに、既存32byte vertex ABIのPosition／Normal／UVを2float4ずつ書く。1 Computeが毎frameの頂点を生成し、既存GeometryVerticesの依存／barrier／GPU guardへ接続する。空／出生前／終了後／paddingでもfinite Position、非zero Normal、finite UVと宣言Boundsを維持する。通常の頂点／画像readbackを追加しない。既存Geometry guardの16bytes検査metadata取得は維持し、CPU転送全体を0と表現しない。

有限の作者軌道は、bを軌道時刻、s=clamp((b−.45)/(4.65−.45),0,1)、a=−.75π＋2π×1.4s＋lane×πとして、`P=(1.12cos(a), .62+1.03s+.12sin(πs), .65sin(a))`。直近1.05秒の区間を80分割して後方へたどる。開始時は見える区間を短く、終了後は尾の区間を縮めて消す。幅をCameraから読める方向に置き、尾の幅を0へ絞る。先端と火花も同じ有限の軌道／clockを使う。

UV familyでstrip、先端、火花を分け、Fragmentの公開Native式から幅中央の細い白い発光、cyan／violetの縁、長手の弱い流動pulseとtail fadeを作る。外部atlasは不要。通常BuildSurfaceのEmissionへcoverageを掛けてAdditiveで合成し、opaque Sceneに対するdepth-testを使う。Premultiplied専用のsoft gapをこのSampleへ暗黙適用しない。交差する光の加算は明示した芸術的表現で、煙の吸収／透過の代替ではない。

このSampleは解析軌道の過去位置を同じclockから再生成する。未知のTransform／attachmentの移動履歴を記録する一般trail systemではない。GPU History／Temporal／前成功meshのMotionは使用せず、coldも保存したShader／Uniform／Materialから生成する。絶対時刻をmoduloで繰り返さない。

描画対象はWindows CoreCLR／HDR Forward／GPU受付容量1。一般attachment履歴、任意runtime path、Scene collision、premultipliedの自己交差sort、Temporalと前頂点対応、local shadow、GPU2／NativeAOT／SDK同梱／他Target、安定60FPSはこのSampleの確認へ含めない。
