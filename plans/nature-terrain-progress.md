# N0代表課題／N1 Terrain・地表・接地歩行

2026-10-24。[自然環境ロードマップ](nature-world-expression-roadmap.md)のN0を固定し、N1の基本経路を受入。
公開範囲は[契約](../spec/nature-terrain-v1.md)、固定値は[scene profile](../assets/showcase/nature-terrain/scene-profile.json)。
自然環境の地形制作の最初の基準であり、森林・湖面・参考作品相当の写実画質の完成ではない。

## 実装

- 256m四方、65×65の整数mm高さ、4m間隔、64m patch×16。地形の単位・seed・起点・近遠Camera・品質／計測条件・素材の由来を固定。
- portableな`TerrainHeightfield`／`TerrainMeshBuilder`／`TerrainGroundWalker`を`Engine.Rendering`へ公開。既存Vulkan側の`WorldTerrainHeight`とWTH1は変更しない。
- Meshと足元はh10-h01対角線の同じ三角形平面。LOD0／1が全境界knotsとglobal normalを保持。2048個の境界頂点を照合し、位置・法線の差0。
- coarse内部のpiecewise-linear overlay誤差は最大0.22750044m（予算0.3m）。足元のpatchと4mの隣接bandはLOD0を維持する。遠景の切替はhard switch。
- 草地の色、土の道、傾斜の岩、東の落葉色、低地の岸の土。world-space macro変化と、自作64²／7mipのData normal・grainを使用。初期の正弦格子を廃止。
- 64Hz・47mm／tickの接地歩行、斜面650‰・境界300mmの内側まで。移動線分をgrid／対角線で有理数分割し、途中の急斜面も拒否する。
- THF1の高さ保存、TGW1の76byte歩行保存、gameの148byte checkpoint。terrain hash・XZ・mode・視点を保存し、破損／不正support／不正render候補は旧状態を維持。
- 1,413,455byteのSceneは6pageへ分割。1回1MiBの既存ABI上限を維持し、4MiB／最大16pageの境界と全体SHA256を確認する。通常frameでMeshや画像を再送しない。

歩行は**静的な一枚のheightfieldへの足元点の拘束**。境界の300mm余白を、障害物に対するcapsule接触と解釈しない。
ジャンプ、壁・overhang、動く床・dynamic body、一般capsuleとの接続は残る。

## 配布と確認

最終SDK pin: `1c4928aed60dcc4ff39994d78e1171880b3dfa8b0f17453353cef92fdb3af368`。
33 profile／1130 payload、参照Source2357file。通常SDKに`new-nature-terrain-game.ps1`を追加し、既存browser-surface-v1の7DLL／9game C#を使用する。
旧33 templateとSSGI presetの421payloadは同byte。

エンジンSourceを除いたSDKを、runtime別の3空NuGet／CLI cacheと空EM_CACHEへ配置して生成・Build。
CoreCLR／NativeAOT／実LLVM WASMは各64条件（Host31＋Terrain／Scene33）、保存／PCMを含むHost JSONは全byte一致。
Sceneの全Mesh・材質・Camera／frame等は198005数値を照合して最大差0。owner GUIDは全単射、generationは一致を要求する。

両Windowsは各180Present、61移動frame、z=0のpatch端と高さ変化、近景／遠景・mouse相当のInputActionMap入力を確認。
8組のPNGはCoreCLR／NativeAOTで全byte一致。不正GPU frameの後も色／Depth／IDを保持。
renderer各287/287、presenter各23/23、NT handle各9/9回収、通常画像readback0。

実Chrome／Intel Gen12LP、fallback falseで、13条件＋Scene33とtrusted Input12条件を確認。
右drag、W/Sで同じpatch端を往復、近遠の実LOD変更、保存復元、歩行時Q/E無効、遠景Q/E移動、Pauseを実施。
browser-generated `isTrusted`のkey7／pointer9、DOM dispatchEventなし。OS物理device入力の確認ではない。
終了GPU resource0／logical byte0、起動したAudioContextはclosed、未処理例外0。

## GPU時間

4 warmup＋12 sample、近／遠それぞれ固定Camera。clock・他アプリ負荷は固定しない。
同じ画面内容と同じShaderを各Runtime内で確認し、解像度やGPUが違うRuntime間の速度比を改善率にしない。

| 製品／GPU | Render extent | 近景stage中央値 | 遠景stage中央値 |
|---|---|---:|---:|
| CoreCLR／RTX 4070 Laptop | 1920×1080 | 1.967488ms | 2.504640ms |
| NativeAOT／RTX 4070 Laptop | 1920×1080 | 1.697312ms | 1.707168ms |
| 実Chrome／Intel Gen12LP | 1207×579 | 7.208960ms | 7.733248ms |

Windowsはproducer stageでpresenterを除外。Webはcommit Resolve／Presentを含むtimestamp stageでcompositorを除外。
全frameの60FPS認証ではない。CPU Present wall、producer wall／frame span、各pass、p95／p99／worst・raw samplesは[集計](../artifacts/instant-game-nature-terrain-20261024/completion.json)へ保存。
Webの論理GPU byteは103976872、観測peak106793128。既存256MiB transaction枠、数値64MiB、shader1MiB枠は保持。
3製品ともCook SPIR-V16file、最大31628byte。

## 不具合修正と記録

初回の実入力で、PCM callbackの引数、検証後のtimestamp更新、描画queueを待つ前のWASM host解放を検出した。
Web側を修正後、公式SDKを新規出力し、別の3空cache／空EM_CACHEで全3形式を再生成・Buildして最終確認した。
初回のlocked AudioContextだけを見た自動試験は受入に使わず、trusted canvas／Space／検証／終了を通した。
最終結果に診断用のJS差替えsiteを含めない。失敗ログ・元のWeb sourceは保持する。

最終記録は`artifacts/instant-game-nature-terrain-20261024/`の`consumer-v2`、`accepted-windows-final`、
`accepted-browser-final`、`trusted-input`、`scene-comparison-v2`、`accepted-source-audit-final`。
専用cache・重複SDK・古い試作製品と中間物を、正規SDK／製品／Source／証拠を保存してから整理した。
論理10035073371byte（専用領域3095699440＋leased Temp6872667208＋専用profile66706723）。共用install cacheと過去のexport領域は変更しない。
試遊は`http://127.0.0.1:8843/`、最終WASM siteをSDK pin照合して配信。起動記録は同タスクの`preview-server.json`。

## 起動と次の段階

`pwsh -NoProfile -File eng/play-nature-terrain.ps1`で、固定済みSource-free WASM製品をpreviewする。
Windowsは同じscriptへ`-Runtime CoreCLR`または`-Runtime NativeAOT`。
右dragで視点、WASDで接地歩行。browser近景／native Nで足元へ、遠景／native Fで自由移動、Q/Eは自由移動時の上下。

次はN2の植生・風・cutout／両面・影・密度／距離LOD。N3の物理Sky／天候／水面／森林GI、N4のstreamingも継続する。
地形編集、一般Controller接続、LODのhysteresis／crossfade／geomorph、遠景の輪郭・外周の見え方、素材の写実品質と全frame性能は引き続き評価する。
