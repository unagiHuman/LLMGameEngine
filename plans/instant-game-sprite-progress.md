# G4 — World Sprite／Atlas／2D Camera

2026-10-19。P0-17をWindowsの限定対応へ進めた。公開APIと独立DLL例を追加し、CoreCLR／NativeAOTのCPU各57条件・実window各90Presentを確認。49カテゴリの実装目標は継続する。

## 実装

[公開契約](../spec/sprite-scene-v1.md)と[独立例](../examples/SpriteSceneStarter/README.md)。

- AssetsのSpriteAtlas：pixel矩形・Pivot・PixelsPerUnit・Inset、Grid生成、Texture契約付きdescriptor保存。元Textureは不変assetとして共有する。
- SceneのSpriteScene：実world XY transform、表示順／tint／Flip／Visible／frame差替え、owner世代handle、atomicなdescriptor復元。親付きSceneGraphのworld transformを読める。
- Camera2D：aspectを保つ平行投影と逆変換、WASD／短い右dragのPan、cursor基準Zoom、QE回転、56byte保存。
- 描画：既存のGPU画像quad経路へconvex cornersと逆向きUVを追加。Sprite→HUDのpainter合成、linear straight-alpha、viewport clip。旧axis-aligned rectangle branchと既存512quad／32Texture上限を保持。
- 選択：同じPivot・transform・Flip・表示順からalphaを含むhitを返す。古いFrameのhandleで同名再生成先を操作しない。

Flipは中央だけでなく端のPivotもworld上の反転軸として扱う。中央以外では矩形／選択範囲も鏡映する。浮動小数点のpixel投影で面積0へ潰れる遠い極小Spriteは描画から外し、Scene全体を失敗させない。

## 製品・検証

`artifacts/instant-game-sprite-20261019/runtime-v3`の15DLLが対象。Tween runtime-v2からRendering／Assets／Scene／Vulkanの4DLLを変更、他11DLLは同byte。限定Build6回（8.85／24.98／5.23／25.64／6.59／6.32秒）、各警告0error0。Shaderの変更・再Compileは0。runtime-v2は極小Spriteの投影潰れ、v3は端PivotのFlipを補った最終製品。

|検証|最終run|結果|
|---|---|---|
|CoreCLR CPU|`cpu-coreclr-v3`|57条件・2Compile／0ProjectReference／9assembly|
|NativeAOT CPU|`cpu-native-v2`|同57条件・ILC／exe実行|
|CoreCLR実window|`window-coreclr-v2`|90Present・4Compile／0ProjectReference／11engine assembly|
|NativeAOT実window|`window-native-v2`|同90Present・ILC／exe実行|
|旧compiled文字／UI|`legacy-ui-v2`|Text33・native COM86/86、UI60条件passed|
|再照合|`completion.json`|15製品・16code file・保存等11組・24実PNGの所在|

CPUはAtlasのpixel／UV／Pivot／PPU・half-texel inset・canonical復元、sampler／rect／duplicate／未知field／texture差の拒否、convex quad・逆UV・旧矩形clip・合成予算、Cameraのaspect／逆変換と実Forward ray、短drag／anchor Zoom／保存／失敗保持を確認。Sceneは表示順／透明孔のhit、端Pivot反転、実parent付きworld transform、再利用handle／復元後handleの失効、候補失敗時保持、表示範囲・投影潰れ・容量・別threadを検査した。

各windowはFlip2／表示順1／frame差替え1／保存1／復元1。Scene＋Camera＋Tweenを事前検査して復元し、復元frameで保存値をexact比較した。未知Atlasの候補失敗で旧Sceneを保持、alpha付き左clickで最前面redを選択、同名Sprite再生成と旧handleの失効、実F10入力経路も確認。自動Win32 messageによる操作であり、人間のhardware試遊とは区別する。

診断captureの実GPU画素で、青が前／赤が前のlinear alpha blendを2条件、X／XY Flipの色を2条件、計4条件assertした。CPU Frameだけの描画成功ではない。Renderer178/178、Presenter23/23、window handle9/9、Font123/123を各runで回収。通常表示の最終画像readback／CPU画像転送0。初回Textureと更新vertexのuploadは既存経路を使う。

## 見え方・費用・保存

同じ最終15runtime、Scene／照明／色処理、固定dt／操作列、Historyなし、producer1920×1080で確認。windowの1280×720 logical canvasをproducerへ投影する。両runtimeのnative等倍[近景](../artifacts/instant-game-sprite-20261019/window-coreclr-v2/gpu/near.png)・[Pan／Zoom／回転後](../artifacts/instant-game-sprite-20261019/window-coreclr-v2/gpu/travel.png)・[遠景](../artifacts/instant-game-sprite-20261019/window-coreclr-v2/gpu/far.png)を実閲覧した。Camera以外にもTweenの時刻・Sprite姿勢が進む条件。近景は四色Spriteへ寄り、遠景は4Spriteの全体を確認する。色の並び、透明孔、回転輪郭、painter順とHUD合成を観察した。Nearestのpixel輪郭は意図した校正素材で、自然物／写実画質の認証ではない。

共有overlayは最大8quad／4Texture、Texture logical bytes最大663,668。Rendererの確保peakは両方82,015,952byte。warm10以降かつcaptureなしframeのCPU Present中央値はCoreCLR1.5064ms／NativeAOT1.6692ms。producer／consumerとFence待ちを含むこの実行の値で、Sprite単独のCPU値ではない。Sprite overlayのGPU timestampを分離していないためGPU時間はnull、長期安定60FPS・大量Sprite負荷は未認証。buffer上限とpass／Shaderは増やしていない。

CPUのAtlas／Scene／Cameraと、windowのAtlas／Scene／Camera／Tween／途中保存3owner／trace、計11組は両runtimeで全byte一致。各runtimeでも保存／復元frameのexact比較をassertした。12種類×2runtimeの実PNGを保存したが、通常確認へ全画素matrixは追加していない。

## 途中の修正と次工程

CPU v1の極小fixtureはscale1e-6で既存のdeterminant下限を僅かに下回り、投影へ到達する前に拒否された。fixtureを合法な1e-5に直して目的の投影潰れを検証し、productionの下限は緩めていない。端PivotのFlipは中央fixtureだけでは確認できないため追加し、57条件と最終DLLのwindowを再確認した。旧文字回帰v1の出力引数不足を修正してv2で実行した。window v1の近景はhelpと四色Spriteが一部重なり、最終v2ではCameraを調整して近景の全矩形を見える位置へ移した。失敗／途中runは保持する。

Spriteは3D色処理後のunlit layer。3D Depth／ObjectIds／Shadow／Motionは生成せず、一般3D透明sort／Additive／OITを完了扱いにしない。新SDK、Web、Flipbook（P1-26）、2D Physics（P0-18）、Tilemap（P1-27）、全game checkpointは残る。次はこれらG4の2D部品を順次実装し、Camera／Tween／Sprite等をSDKへまとめて接続する。
