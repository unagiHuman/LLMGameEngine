# ポン出しG4 — Tilemap配置・Layer・衝突

2026-10-20。P1-27を「限定対応」へ更新。[公開契約](../spec/tilemap-v1.md)／[独立DLL例](../examples/TilemapStarter/README.md)。全49カテゴリの目標は継続。次はCamera／Tween／Sprite／Flipbook／2D Physics／TilemapのG4 SDK接続を進める。

## 公開した経路

直交XYの`TilemapTileSet`／`TilemapMap`をScene DLLへ追加。固定grid、最大65,536セル・16Layer、配置／置換／消去のatomic batch、Layerの表示順・表示／衝突の独立切替、90°回転・反転、canonical JSON保存を公開した。世代handleと画面→空cell／alpha選択も使える。

既存Atlas／UiCanvasのGPU quadを再利用し、occupied chunkからCamera近傍のcellだけを描く。512quad／32Textureの上限を維持し、超過時はframe全体を拒否する。Source保持数と同時描画数は区別する。新ShaderやRendererは追加していない。

`BakeCollision`は画面と独立に全mapを読み、full-cellの静的Boxを生成する。同じfilterの固体を8m以下の水平runへ結合し、TriggerはセルごとのUUIDを保つ。初期例の24collision cellを7Colliderへまとめ、Actorを足して既存2D Sceneへ渡す。実行中のcollision変更はhashで検出し、例ではstep停止→明示B操作で候補生成→Player初期化として再生成する。Player状態を保つlive差分編集を実装したものではない。

## 製品と直接検証

最終製品は`artifacts/instant-game-tilemap-20261020/runtime-v3`の15DLL。2D Physicsの`runtime-v4`を基準にScene1DLLだけを変更し、ほか14DLLは全byte一致。限定Build3回は29.70／7.58／27.90秒、各警告0・error0。既存Physics／Assets／Rendering／Vulkan DLLとShader・既定Materialを再利用した。SDK exportは未実施。

[集約receipt](../artifacts/instant-game-tilemap-20261020/completion.json)は15製品、15 code／project／wrapper、Build log、両runtimeの実行結果、保存13組と実PNG24枚を直接照合する。再生成は`eng/record-tilemap-completion.ps1`。

|対象|最終run|確認|
|---|---|---|
|CPU CoreCLR|`cpu-coreclr-v2`|77条件・Compile2、Engine ProjectReference0・9assembly|
|CPU NativeAOT|`cpu-native-v1`|同じ77条件、全保存・trace同byte|
|実window CoreCLR|`window-coreclr-v5`|270Present、4game source・11engine＋Silk2、ProjectReference0|
|実window NativeAOT|`window-native-v2`|同じ270Presentと操作・回収、保存と画像も同byte|
|旧compiled 2D Physics|`legacy-physics2d-v1`|既存40条件が新15DLLでpassed|

CPUでは負座標floor／共有fixed edge、3Layerのpainter順、camera culling、65,536セルの保持と小さい表示、容量拒否後の保持、hidden layerの衝突維持、画面外solidのbake範囲拒否、Trigger非結合を確認した。回転4×FlipX2×FlipY2の16通りでalpha選択とsource座標、含まれるcell端のalphaを確認。編集batch／復元の拒否、旧handle／他owner／異thread、同値no-op、Atlas参照、安定UUIDも確認した。

実Physicsへbakeした床・壁・Triggerを接続し、210固定tickでjump→landing、壁停止、Trigger Enter／Stay／Exitを確認。縦結合・Polygon・one-wayを代用実装したものではない。

各windowは配置3／消去1、装飾表示切替2、Pause切替2、Save1／Load1と完全一致、衝突stale検出2frame→再生成1を確認。実jump1／landing1、wall hit22、Trigger入1／継続51／出1。開始位置が埋まる再bake1件を拒否して旧Physics・handleを保持し、JSON不正とMap／Physicsの不一致の復元2件も旧ownerを保持した。F10はGameWindow入力adapterを通して終了した。

GPUはAtlas内の赤いmarkerを4つのquarter-turn／反転配置から読み、同じ位置のalpha選択も照合。物理から同期するCharacter中心色を壁際・近景の2画像で検査した。Sourceは初期800セル、主領域は約30quad、遠い768セルの検証領域で最大350quad。512上限を上げて通したものではない。

通常の最終画像readback／CPU転送0、各renderer2242/2242・presenter23/23・NT handle9/9・Font5618/5618、終了live数・bytes0。Texture／vertex uploadが0という意味ではない。GPU時間／60FPSは未計測。

CPUのMap／TileSet／Atlas／Physics／trace5組と、windowのMap／Atlas／Physics／Camera／trace／保存Map・Physics・Camera8組、合計13組が両runtimeで全byte一致。PNG12組も全byte一致。画像の厳密比較はこの代表例に限り、すべてのcamera／入力の一致を保証しない。

## 近景・遠景・Camera移動

最終CoreCLR／NativeAOTの実1920×1080で`near`、`far`、`travel`、`remote`を閲覧した。Nearは実Camera高さ4mでfloor／壁とPlayerの接触部を確認。主領域のFarは高さ12mで全幅20cellの床、3cell壁、Trigger、装飾を確認。近景はCamera範囲のため壁・装飾の上部を含まず、全景の証拠には用いない。Remoteは離れた装飾領域へのCamera移動で350quadを表示する。全800セルを同時に見た扱いにはしない。

同じSource・15DLL・Scene作者・Shader・色処理・ambient1／direct0・1920×1080 producerを使用。Near frame204はtick196・Far frame212はtick204で、どちらも同じ799セル・7Collider、Playerは壁で停止中。時刻とHUDは異なる。Travel frame230はtick13で、G／B後の800セル・8ColliderとPlayer初期化を含むため、Farとの純粋なCamera差分ではない。そのScene内で右drag・wheel・回転を実行した。Remote frame256はtick39。History付き海Sceneの検証ではない。

[近景CoreCLR](../artifacts/instant-game-tilemap-20261020/window-coreclr-v5/gpu/near.png)／[遠景CoreCLR](../artifacts/instant-game-tilemap-20261020/window-coreclr-v5/gpu/far.png)／[移動CoreCLR](../artifacts/instant-game-tilemap-20261020/window-coreclr-v5/gpu/travel.png)／[遠隔領域](../artifacts/instant-game-tilemap-20261020/window-coreclr-v5/gpu/remote.png)。[近景NativeAOT](../artifacts/instant-game-tilemap-20261020/window-native-v2/gpu/near.png)／[遠景NativeAOT](../artifacts/instant-game-tilemap-20261020/window-native-v2/gpu/far.png)／[移動NativeAOT](../artifacts/instant-game-tilemap-20261020/window-native-v2/gpu/travel.png)。Artworkはcell境界・UV／alphaの検証用pixel artで、自然画質の受理ではない。

## 修正した不備と残務

- 回転／反転でcellの含まれる端がSource UV=1になる場合を検討し、GPUと同じowned矩形内へalpha参照をclamp。16通りの端で確認した。cell面積・Physicsを丸めて隠していない。
- 最初のwindowは説明用Text幅が既存1024上限を超え、次はHUD高さが文字行高に足りず失敗した。幅と高さを訂正し、clip許可や予算増加で隠していない。原本logを保持した。
- 遠隔領域まで背景planeが届かずclear色へ切り替わる不備を修正。最終の両runtimeで画像を再確認した。
- MapとPhysicsが異なるcheckpoint、開始位置が埋まる再bakeを明示検査し、候補失敗時の保持を確認した。
- 新SDK template／Sourceなし配布・Web、isometric／hex、autotile／animated tile・外部format、Polygon／one-way、状態を保つlive物理差分、一般3D深度混在・自然画質／60FPSは残る。2D Physicsの1Character等の制限も継承する。

次はG4の新API群を通常SDKの生成・Build経路へまとめ、SourceなしのCoreCLR／NativeAOTゲームから利用・保存・実操作できる経路を整える。全49カテゴリは未完了。
