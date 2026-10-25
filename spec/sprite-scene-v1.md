# World Sprite／Atlas／2D Camera

2026-10-19。P0-17の公開API。`Engine.Assets.SpriteAtlas`と`Engine.Gameplay.Scene.SpriteScene`／`Camera2D`を既存Texture2D・SceneGraph・GPU画像quad経路へ接続する。[検証結果](../plans/instant-game-sprite-progress.md)。

## AtlasとSprite Asset

`SpriteAtlas(texture, definitions)`はTexture2Dと最大4096個の`SpriteFrameDefinition`を受け取る。矩形は左上起点のpixel、Pivotは左下起点の正規化座標、PixelsPerUnitは正の有限値。範囲外／重複名／不正UTF8／非有限値を拒否し、宣言をコピーして名前のOrdinal順に所有する。Texture2Dは既存の不変assetを共有する。Spriteのworld sizeは矩形pixel寸法÷PixelsPerUnit。

```csharp
var atlas = new SpriteAtlas(texture, [
    new("hero", new(0, 0, 32, 32), new Vector2(.5f, 0), PixelsPerUnit: 16),
    new("coin", new(32, 0, 32, 32), PixelsPerUnit: 16)
]);
var sprite = atlas.Get("hero");
```

`SpriteAtlas.Grid`は整数列／行に正確に割り切れるTextureからframe0000等を生成する。矩形切出し／回転pack／trim／自動packingは行わない。画像の読込・生成は既存Texture2D経路を使い、Atlasはpixelを再圧縮しない。

SamplerはClamp、MipCount=1。Nearestは既定InsetPixels=0、Linearを含むSamplerは既定0.5pixelの内側UVを使って隣frameの混入を抑える。1pixel幅のregionではUVが同じになることを許す。Insetは作者が明示できる。これは境界を内側へsampleする方法で、extruded gutter／mip atlasの生成ではない。Nearest／LinearとsRGB／Dataは元Textureの契約を保つ。

`ToJson`／`FromJson(texture, json)`はformat=`sprite-atlas`／schema1、texture content hash、全frameのrect／Pivot／PPU／Insetを保存する。Texture自体は別asset。最大1MiB、未知／重複field・version差・texture不一致を拒否する。ContentSha256はcanonical descriptorのSHA256であり、元TextureのSampler・色空間・pixelに依存する。

## World Sceneと表示順

`SpriteScene.Create(id, SpriteDescription)`はownerと世代を持つ`SpriteHandle`を返す。DescriptionはSpriteAsset、Matrix3x2 Transform、linear tint、SortingLayer／Order、FlipX／Y、Visibleを持つ不変record。`Update`／`SetTransform`／`SetFrame`／`Remove`、`Get`／`Resolve(id)`を使う。古いhandle、別owner、削除後の同名再生成を区別する。

`SpriteTransform.Trs(position, radians, scale)`はrow-vector S * R * T。任意の可逆Matrix3x2を保持でき、2Dのshearも保つ。`FromWorld(graph.Get(id).WorldTransform)`は実SceneGraphのXY affine成分を読む。Z=0／Z scale=1の平面を保たない3D変換は拒否し、傾きを黙って削除しない。

Flipはworld上のPivotを軸に画像を反転する。UVを反転するとともに、Pivotが中央以外なら矩形の位置も鏡映する。Pivot位置そのものは移動しない。例えば左下Pivotの2m四方をX／Y両方Flipすると、元の[0,2]×[0,2]から[−2,0]×[−2,0]へ映る。描画とhitの両方で同じ矩形を使う。

`Build(camera, width, height)`はSortingLayer→Order→idのOrdinal順で描く不変`SpriteSceneFrame`を返す。同値の順序は生成順やDictionary順に依存しない。非表示・alpha0・viewport外、float投影で面積0に潰れたquadは描画から外す。色は有限[0,1]、world座標とtransform各成分は±10^6以内、determinantの絶対値は10^-12以上で逆行列が有限。未対応の値は編集前に拒否する。

```csharp
var scene = new SpriteScene();
var hero = scene.Create("hero", new(atlas.Get("hero")) {
    Transform = SpriteTransform.Trs(new(2, 0), 0, Vector2.One), Order = 10
});
var camera = new Camera2D(Vector2.Zero, VerticalSize: 10);
var frame = scene.Build(camera, width, height);
var overlay = UiLayer.Compose(frame.Layer, hudLayer);
var input = background.ToForwardFrameInput() with { Overlay = overlay };
```

Sceneは最大512Sprite。GPU display listの既存上限512quad／32Textureは、SpriteとHUD等の合計に適用する。上限を増やさず、Composeで超過を拒否する。極端な投影quadのpixel座標は±10^9まで。Scene・編集・保存は単一owner thread、不変Frameは別threadへ渡せる。SpriteScene自身はGPU資源を所有せず、Rendererが既存Fenceに従いTexture／vertex bufferを再利用・回収する。

## Cameraと入力

`Camera2D(Position, VerticalSize, RotationRadians)`はworld XY／+Y upの平行投影。VerticalSizeはworld単位の表示高で、横幅はviewport aspectに従う。`WorldToScreen`／`ScreenToWorld`はviewport左上を連続pixelの端として扱う。既存ScreenRayの整数pixel中心と比較する場合は、project結果から(.5,.5)を引く。`Apply(authoredCamera, aspect)`で同じ投影を実ForwardCameraへ渡し、照明／露出を保持する。

Camera2DControllerのDefaultBindingsはWASDのPan、右dragのpixel Pan、wheelのZoom、QEの回転、Shiftの加速。短い解放前のdragを保持し、取消を無視する。pixel Panへdtを掛けず、key移動／回転にはdtを使う。Zoomには呼出側が最後のcursor pixelを渡せ、そのworld位置を保って拡縮する。anchor省略時はviewport中央。UIによる入力所有／focus取消は既存InputActionMap／UiInteraction側で接続する。

Cameraの位置は±10^6、表示高は10^-4〜10^6、controllerの既定範囲は0.1〜100。dtは0〜0.25秒。不正な候補では旧Cameraを保持する。Cameraの`CAM2D001`は固定56byte（magic8＋float4値16＋SHA256 32）。位置／表示高／回転を保存し、長さ・version・hash・有限性を検査する。Controller settingsは別の作者定義で、Reset時にも合法範囲を検査する。

## 透過・選択・保存

Spriteは3Dの色処理後、HUDの前へunlitのstraight-alpha画像として合成する。sRGB Textureはlinearへdecodeし、linear tintとalphaを使い、既存sRGB attachment viewでblendする。3D Depth／ObjectIds／Shadow／Motion attachmentへは書かない。3D物体との前後遮蔽やAdditive／OIT／一般3D透明sortはこのAPIの範囲外。既存Premultiplied Layer契約も変更しない。

Frameの`HitTest(pixel, alphaTest, threshold)`は描画順の逆から、同じXY変換・Pivot・Flipで現在Frameの矩形を検査する。alphaTest=trueならTextureの透明孔を通す。threshold以下のalphaを除外する。結果はHandle／id、world／local／正規化座標とalpha。CPU alphaは明示LOD=0のmag filter referenceであり、GPUのderivative-selected min filterやexact raster coverageを証明するものではない。古いFrameのHitを使う際は、現在Sceneの`IsAlive(hit.Handle)`を確認する。

`SpriteScene.ToJson`／`FromJson`／`Restore`はformat=`sprite-scene`／schema1、id、Atlas hash＋frame名、Transform、tint、sort、Flip、Visibleを保存する。最大1MiB、Atlas registry最大32entry。全候補を検証してから交換し、成功Restoreでは全旧handleを失効させる。必要なAtlasの不足・破損・未知field・不正Transformは旧Sceneを保持する。

JSONは編集可能な作者／保存データ。Camera・Tween・Physics・Logic・UI等は別ownerで、全gameのatomic checkpointや全Targetのbit決定性は保証しない。Flipbook、Tilemap、2D Physics、Texture hot reloadとSDK templateは後続。[独立例](../examples/SpriteSceneStarter/README.md)、`eng/verify-sprites.ps1`／`eng/verify-sprite-window.ps1`を参照する。
