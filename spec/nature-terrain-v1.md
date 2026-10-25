# N0代表シーンとN1 Terrain／地表／歩行 v1

2026-10-24。自然環境表現の最初の制作基準を、[固定profile](../assets/showcase/nature-terrain/scene-profile.json)と
[ゲーム所有の制作コード](../assets/showcase/nature-terrain/SurfaceRecipe.cs)へ固定する。
[自然環境ロードマップ](../plans/nature-world-expression-roadmap.md)のN0／N1の限定実装。
theHunter: Call of the Wildは、森林・草地・水辺へ移動する体験の参考であり、素材・画像・音声を複製しない。

## 代表課題

- 256m四方、X/Z = -128〜128m、+Y上、1world unit = 1m。65×65の整数mm高さ、間隔4m、seed 0の固定整数式。
- 64mのpatchを4×4、計16。草地の地表・土の道・傾斜の岩・東側の落葉色・低地の岸の土を連続させる。
- 近景は地面上の(-12m, 2m)、目線1.7m、yaw .45／pitch -.16。遠景は(-100,70,110)m、yaw .68／pitch -.36。FOV60度、clip .1〜650m。
- 初回の徒歩範囲は256m内。z=0とx=0のpatch端を往復する経路を評価する。1kmの移動・streamingはN4。
- 地形と64²の法線／grain textureはプロジェクト所有の手続き素材。Data／Linear／Repeat／7mip。groundDetail seedは0x6724ab13。外部画像・rig・alpha・wind素材なし。
- 植生密度と動物数は明示的に0。N2で木・低木・草の株を追加する。N1の草色を植生機能完成とはしない。
- N1は固定Sun、簡易な空色／遠景色。物理Sky・時刻・天候・森林GI・湖面・水際の波はN3。

## 公開データ・描画

`Engine.Rendering`内のportable C# APIをCoreCLR／NativeAOT／WASMで共用する。Vulkan DLLを高さ計算の依存先にしない。
既存`WorldTerrainHeight`のAPI・WTH1データ・GPU制作入口は変更せず保持する。

`TerrainHeightfield`はimmutable。2〜129 knots／axis、spacing100〜10000mm、origin各±1000000mm、height各±100000mm。
入力とSaveはcopy、THF1 little-endian／reserved 0のstrict Load。Sha256は全保存データのhash。
CPU採取とMeshはh10-h01対角線の同じ2平面。採取は負数を含めmm単位で切り下げ、描画平面との差は1mm未満。
範囲外はReject。境界をClampして架空の歩ける床を増やさない。

`TerrainMeshBuilder.Patch`は2〜32偶数cells、LOD0／1。LOD0は全knots、LOD1は2cell内部fan。
両levelが全境界knotsを保持し、fine／coarse／coarseのどの隣接でも辺にT字の穴を作らない。
法線はpatchを切る前の全高さのcentral gradientから取得し、位置・境界法線を共有する。
coarse内部には近似誤差がある。N0 profileは30cm以下を予算とし、実測の条件・値を別途記録する。
歩行位置を含むpatchと4mの隣接bandは必ずLOD0。それ以外はpatch中心の水平距離115mを境に切り替える。
このpresetはcrossfade／hysteresisを適用しない。遠景の切替やgeomorph品質は継続項目。

地表はworld位置・global normalによるlayer、低周波macro変化と、ddx／ddyによる明示mipのgrain／法線を使う。
高周波の正弦格子を地面に直接繰り返さない。TextureのRGBはnormalのData、alphaはgrain。

## 歩行・保存・失敗

`TerrainGroundWalker`は**一枚の静的heightfieldへの足元点の拘束**。汎用CapsuleControllerの置換ではない。
足元の地形高さ＋1.7mをEyeとし、入力のXZだけを64Hzで整数mmに進める。対角入力は正規化、毎tick47mm。
XZの線分をgrid線とcell対角線の交点で有理数分割し、通過する各三角形の勾配を確認する。
最大rise／run650‰（約33度）、edgeの300mm内側まで。境界の余白はcapsule障害物接触の証明を意味しない。
上限1000mm／axis／Move、勾配・範囲の失敗は移動全体を保留。Replaceも現在の足元が成立してからcommit。
ジャンプ・重力落下・段差乗越え・壁・overhang・動的body・動く床の衝突は対象外。これらには既存物理Controllerとの後続接続が必要。

TGW1の76byteはterrain hash／XZ／SHA256。別高さ・破損・不正supportは旧poseを維持して拒否。
ゲームの148byte checkpointはtick／入力の結果／足元／歩行・自由移動mode／Camera／checksumを含む。
保存復元はhostのclock／入力を明示resetし、実時間の持越しを歩行へ加算しない。
近景button／native Nで歩行開始、遠景button／native Fで自由移動。右dragが両modeの視点、WASDが移動、Q/Eは自由移動時の上下。

## SDK／Web公開

通常SDKに`new-nature-terrain-game.ps1`を含め、既存browser-surface-v1の7DLL／9game C#を使用。
`build-game.ps1 -Runtime CoreCLR|NativeAOT|Wasm`のゲーム所有Cookへ接続する。既存template／SSGI presetは保持する。
新presetの`host_scene`は`nature-scene-chunks-v1` descriptor、`host_scene_chunk(index)`が262144 UTF-16文字以下のページ。
全体4MiB／最大16page、各呼出しのUTF-8上限は既存1MiBを保持。ASCII境界で固定の自作Sceneを転送する。
受信側は文字数・byte数・全体SHA256を照合後、従来のScene／Cook receipt検査と256MiBのGPU transaction予算へ渡す。
ライブframeは従来の`host_scene_frame`、地形は再送しない。通常の画像readbackは行わず、画像検証は明示診断のみ。

## 評価条件

Sourceを除いたSDK・runtime別の空NuGet／CLI cache・空EM_CACHEから3ゲームを生成・Build。
CPU参照、保存とPCM、地形の同一性、地形端・傾斜・patch境界・LODの辺を確認する。
両Windowsは有限180Present、Chromeは実GPU／右drag／W/S／近遠／保存復元と終了解放を確認する。
実測するGPU／driver／extent／Scene hash／製品hash／4warmup＋12sampleの近遠固定Cameraを記録する。
producer GPU stage、Web commitを含むGPU stage、CPU Present wallの範囲は区別する。
clockと他アプリは固定しない。1080p60や参考作品相当の画質は、この短いstage測定だけでは認証しない。
