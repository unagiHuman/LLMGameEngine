# Orthogonal Tilemap v1

2026-10-20。P1-27の限定対応。[進捗](../plans/instant-game-tilemap-progress.md)／[独立DLL例](../examples/TilemapStarter/README.md)。既存Atlas／UiCanvas／GPU quad／Camera2Dと[2D Physics](physics2d-scene-v1.md)を接続する。新しいRenderer・Shader・Solverは追加しない。

## データと編集

`TilemapTileSet(id,definitions)`は最大1024種。各`TilemapTileDefinition`はID、SpriteAsset、linear色、None／Solid／Trigger、CollisionLayer1bit／Mask32を持つ。最大32Atlas・32Texture、canonical JSON上限1MiB。画像・Atlasは別ownerで保持し、descriptorはAtlas hashとframe名を参照する。

`TilemapMap(grid,tileSet,layers,initialCells?)`はXY直交グリッド。OriginはQ32.32の各±1024m、CellSizeは各1/4〜8m・偶数rawとし、Box半寸法を正確に表現する。X／Y整数indexは±65,535、非emptyセルは全Layer合計65,536、Layerは1〜16。負indexを許し、`WorldToCell`は固定座標の符号付きfloorを使う。セルは[min,max)で所属を決める。

`TilemapLayer(Id,Order,Visible,CollisionEnabled)`の表示と衝突は独立。非表示でもCollisionEnabled=trueなら衝突する。Layer変更は既存名の更新に限り、実行中のLayer追加・削除は未対応。全Layerは同一gridを使い、親Transform／parallaxは持たない。

`SetCell`／`Apply`は配置・置換・nullによる削除を行う。1batch最大4096、同じcellを複数回指定するbatchは拒否。初期配置は最大65,536。`TilemapCellTransform`はSource画像のFlipX／FlipY後に反時計回り0〜3quarter-turn。Artworkは常にcell全面へfitし、SpriteのPPU／Pivotで配置範囲を変えない。矩形cellでも範囲を維持してUVを回す。衝突は画像のalphaや向きによらないfull-cell box。

全batchの検査・容量・canonical encoding・chunk index構築を終えてから公開する。失敗時はcell、handle、revision、保存bytesを維持する。同値の再設定はno-op。変更されたcellの世代だけが変わり、削除・再配置では旧handleを再利用しない。`Resolve`／`Get`／`IsAlive`で現在のcellを扱う。Mapは作成threadで使用する。

## 表示と選択

`Build(camera,width,height,maximumQuads=512)`は16×16セルのoccupied chunkを画面のworld範囲で絞り、Layer.Order→Layer.Id→Y→Xでpainter描画する。回転Cameraも考慮した保守的cullingであり、厳密な最少描画集合ではない。空chunkを巨大な画面範囲に沿って走査しない。occupied chunk自体は全件をbounds検査する。`OccupiedChunksTested`／`CandidateCellsVisited`はその実費を区別する。

表示用quadは既存UiCanvasから作り、Camera／gridの共有edgeを投影する。公開の512quad／32Texture上限を変えない。`maximumQuads`はほかのSprite・HUDのための予約に使い、0〜512。超過時はframe全体を拒否し、tileを黙って落とさない。Sourceの65,536セルがすべて同時に表示できるという契約ではない。Callerはほかのoverlayと合成する総予算も守る。

`TilemapFrame`はimmutableなCamera／Viewport／Layer／Draw列。`HitTest(pixel,alphaTest,threshold)`は同じUV回転・反転とpainter順で前面を選ぶ。alphaは既存Spriteの明示LOD0 CPU参照で、GPUの一般的なderivative一致を保証しない。回転後のcell端がsource画像の1端になる場合も、同じowned pixel矩形内にclampする。返した古いhandleはmap.IsAliveで照合する。

`ScreenToCell(layer,camera,pixel,viewport)`は空セルも選択できる。画面選択にはCameraのfloat逆投影を使い、出力は整数cell indexに限る。物理の位置・寸法はその後もfixed gridから生成し、float位置をsimulationへ取り込まない。画面外は拒否する。

## 衝突のbake

`BakeCollision(scope,maximumColliders=63,mergeSolidRows=true)`はカメラと独立に全Sourceを読む。Solid／Triggerをfull-cellの静的`Physics2DCollider`へ変換し、Actor1体を足して既存64body上限に収める。Source LayerのCollisionEnabled=falseとNone tileだけを除外する。単なるVisible=falseや画面外を除外理由にしない。

同じSource Layer・行・CollisionLayer／Maskの連続Solidを、幅8m以下の水平runへまとめる。縦方向の矩形結合はしない。Triggerはセルごとのidentityと通知を保つため結合しない。`mergeSolidRows=false`は各cell1box。Box半寸法1/8〜4m、center各±1024mを既存物理に合わせて検査し、範囲外・数超過は全bakeを拒否する。描画Sourceとして合法でも、物理へbakeできない大きいmapは存在する。

scope／grid／Source Layer・行・開始X・run長・filterから安定したUUIDを作り、`TilemapColliderRegion`でEntityを元のcell範囲へ解決する。Tile IDやArtwork変更だけでは物理UUIDを変えない。`Colliders`／`Regions`はimmutable。`SourceSha256`は全map、`SourceCollisionSha256`はgridと有効なcollision cell／filterだけのhash。`IsCurrent(map)`は後者を照合し、色・向き・表示順・Visibilityだけの変更では再bakeを要求しない。

結果は作者用の明示snapshotであり、既存Physics ownerを自動編集しない。Sampleはcollision変更を検出したらstepを止め、Bで新しいPhysics ownerを候補生成して切り替える。この操作はPlayer位置・速度・Trigger履歴を初期化する。現在のv15 ownerを保った任意構造編集、状態を維持したTile Collider差分交換の公開APIは未実装。

## 保存と対象

`ToJson`／`FromJson`／`Restore`のschema1はtileset参照descriptor、raw grid、Layer、全cellのtile／turn／flipを保存する。map上限16MiB、重複／未知field・欠落参照・不正enum等を拒否し、成功時はcanonical順へ戻す。runtime token／世代・revisionは保存せず、復元成功時は全旧handleを退役させる。失敗時は前ownerを保持する。

一般Map保存はPhysics／Camera／Input／UIを含めない。SampleではMap・Physics・Cameraを明示保存し、復元前にbakeと物理のUUID／全Terrain定義・Actor設定を照合してから新ownerを公開する。誤ったMapとPhysicsの組合せや、開始位置が埋まる再bakeは旧Physicsを保持する。全gameのcheckpoint APIではない。

Windows CoreCLR／NativeAOTを対象に直接検証。SDK template／Sourceなし配布・Web、isometric／hex、autotile・animated tile、Tiled等の外部format、Polygon／半cell・one-way衝突、状態を保つlive物理差分、一般3D深度との混在、自然画質／GPU時間・60FPSは残務。2D Physics側の1Character・小段差等の制限も継承する。
