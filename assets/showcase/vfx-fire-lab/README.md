preview GIFはローカルのみのLLM解析用で、リポジトリには含まれない。必要時に生成し、解析後は削除してよい。記録されたパスや録画情報は参照用で、ファイルの存在を保証しない。

# 夜の森の焚き火

安定ID `vfx.campfire-volume-flow` の公開C#制作素材。立てた薪、体積炎と細い炎sprite、薄い上昇煙、火の粉、炭床、石囲い、暖色光、Heat／Bloomを組み合わせる。[AI参照metadata](ai-sample.json)／[素材索引](../ai-samples.json)／[公開制作契約](../../../spec/vfx-campfire-reference-v1.md)／[今回の進捗](../../../plans/vfx-campfire-reference-progress.md)。ユーザー指定の夜の森の焚き火へ寄せて改修した。細い炎の崩れ方と重なり、石・森の自然さには参照との差が残る。

2026-10-10の対象Buildは警告0／error0、focused20（CPU／Cook含む）、保存・bindingなしcold exact・旧版保持・回収を確認した。[preview.gif](preview.gif) は今回の実1080p Captureから作った12秒／120frameの録画。再生10fpsは実機FPSを表さない。現行C#は録画後に改行だけ整理し、再Build／Cookの132描画artifactが全byte一致した。実測入力の原本と現行raw SHAの違いは[専用進捗](../../../plans/vfx-campfire-reference-progress.md)へ記録した。

## 複製する素材

`fire.json` に列挙する9 C#と、次の2 runtime素材を同じ相対構造で複製する。runtime入力はJSONを含む12ファイル。

- `Scene.cs`、`Module.cs`、`FireAtlas.generated.cs`、`CampfireAppearance.cs`、`CampfireFuel.cs`、`CampfireScene.cs`、`CampfireVolume.cs`、`CampfireEnvironment.cs`、`CampfireTextureAssets.cs`
- `textures/soil-v1.rgba.gz`、`textures/bark-v1.rgba.gz`

`CampfireTextureAssets` はC#の `CallerFilePath` からSampleの `textures` を読む。複製先のC#を再コンパイルする。コンパイル済みDLLだけを別フォルダへ移しても新しい素材位置へ切り替わらない。namespace／entry型や監視file集合を変更した場合は `fire.json` を合わせてLive hostを再起動する。`ai-sample.json` はAI用説明で、Live source manifestではない。

土／樹皮はbuilt-in image generationの1254×1254原本を保持する。[土原本](textures/soil-v1.png)／[樹皮原本](textures/bark-v1.png)／[生成prompt](textures/prompts.json)／[provenance・hash](textures/provenance.json)。runtime gzipは同じRGBA原本をlossless保存し、C# importで512×512のSrgb／Linear／Repeat、基底を含む10 mipへ取り込む。scene-owned BaseTexture2枚はcallerが供給し、Particle atlasを含むDPV保存のowned bytesとは区別する。DPVだけで地面・薪・Scene geometryを自立復元する契約ではない。

## 制作入口

repository rootから新しい出力directoryを指定する。

```powershell
$env:ENGINE_SHOWCASE_RENDER_THREAD = '1'
$env:ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT = '1'
pwsh -File eng/engine.ps1 render showcase --watch --live-source assets/showcase/vfx-fire-lab/fire.json --output artifacts/ai-campfire/my-new-run --frames 720 --animation-step 0.016666667 --save-pipeline false
```

Liveの入口は `Module.cs` の `new CampfireLabScene(identity,volume:true,flow:true)`。今回の確認では受理済み `artifacts/line-renderer/products/live-v2` のEngine／Live DLLを再利用する。通常の制作入口からのcurrent root Buildと、この凍結製品を使う実行証拠は区別する。Engine API／Backend／ABI／保存schemaは今回変更しない。

## 調整する場所

|Source|主な調整|
|---|---|
|`CampfireVolume.Options/Medium`|world寸法、薪の周りの密度lane、連続3D noise、侵食、芯／外層の発光と吸収|
|`CampfireLabScene.CreateOptions(bool,bool)`|炎sprite補助層、煙と火の粉の出生・寿命・size／色／opacity、windと出生点curl|
|`CampfireAppearance.FlameDetail/SmokeWisps/Embers`|3枚のstraight RGBA Data atlas。炎128×128／16frame、煙64×64／16frame、火の粉32×32|
|`CampfireAppearance.Opaque/Lighting/Binding`|樹皮・土の応答、炭／燃料発光、暖色PointLight、弱い月光と背景|
|`CampfireFuel`／`CampfireEnvironment.Add`|先細りの立て薪5本、炭42個、不規則な石14個＋散石6個、奥の幹10本と背景板|
|`CampfireTextureAssets`|Scene textureのhash検査・import。新しい原本ではRGBA長さ／hash／素材pathを更新|
|`CampfireLabScene.Compose`|透明Temporal、体積、Heat、Bloomの接続・強度|
|`CampfireLabScene.FrameAt/Input`|Cameraと効果clockの独立観察、有限時刻の検査|

位置や寸法を変更したら煙のOrigin、fuel、PointLight、Heat領域、CameraとEmitter boundsを合わせる。細い炎を増やすときは密度の支持外への漏れ、16stepでの欠落、spriteと体積の過剰な重なりを実画像で確認する。密度と色温度のfieldを混同しない。

## 有限clockと構成

デモは0秒に炎と火の粉、.25秒に煙を開始し、4秒に炎／火の粉の生成を停止、5.2秒に煙を停止する。5.8秒に全Emitterを再開し、8秒に火の粉をburstする。停止後の粒子は寿命まで残り、PointLightとHeatは残存するflame controlsへ同期する。0〜86,400秒の有限clockから評価し、粒子ごとのCPU更新や通常Drawの画像readbackを追加しない。

共有128slotはflame64／embers32／smoke32。共通clock、現在／前shape、global sort、保守Boundsと出生点curlを使う。体積は一般 `BoundedVolumeAuthoring` の16stepで根元のy=.04〜.421mの厚みを支える。上部の炎はRate32／寿命1.1秒／上昇.35m毎秒の長いsprite sheetsを使う。Forward→透明Temporal→体積2Pass→Heat→明示multiscale Bloom→Target Toneで合成する。21作者Pass／15Compute／20Buffer／4History、1080pで公開StorageBudget128MiBを維持する。既存24Pass／4History、owned512KiB等の上限を引き上げない。

描画後 `SaveCurrent` の3 Particle atlas／Material defaultsと、同clockのbindingなしcold再生を今回の確認対象とする。GPU Historyはcheckpointではなく再構成する。scene-owned土／樹皮textureとgeometryはcoldにも同じcaller Sceneから供給する。3 atlas込みowned保存は509,446bytes、初期Live保存は478,293bytes。192×128の同Sceneから全ProgramBindingを外したcoldで、16frame warm後の粒子・体積・画面exactを確認した。実1080p共有720／Camera719変更、4History世代1、通常画像転送0、全owner／handles回収を確認した。短期Profileの36 native stage warm330中央値6.199888ms／体積2Pass1.229824ms、共有copy／Presentは範囲外。[専用進捗](../../../plans/vfx-campfire-reference-progress.md)に凍結hashと条件を記録する。

## 見た目の残りと履歴

炎の下部の厚みを体積、上部の細部を写真由来のsprite層へ配分した。白熱した根元、薪を包む連続した明るい部分、細い先端の時間連続性、暗い空隙の保ち方を参照と比較する。煙の広い渦と自然な分裂、石の面と森の自然さにも改善余地がある。

煙はbillboardと出生点curlの解析演出。燃焼／流体solver、煙と体積のjoint optics、Volume Motion／Temporal／jitter、局所光の影、一般Scene衝突は含まない。Windows CoreCLR／HDR Forward／GPU1の対象確認と、SDK／NativeAOT／GPU2／他Target・全root Build・長期安定60FPS・参照品質認証を区別する。

旧2026-10-09体積炎版のfocused118（CPU含む）／Catalog76／owned499,458bytes／720共有frame／Camera719／通常転送0／回収は[旧進捗](../../../plans/vfx-volume-flow-progress.md)の凍結Sourceの結果。[旧Volume／Flow契約](../../../spec/vfx-volume-flow-v1.md)、[旧19Pass Campfire進捗](../../../plans/vfx-campfire-progress.md)、[単一炎の品質履歴](../../../plans/vfx-fire-quality-progress.md)も保持する。旧件数と今回結果を合算しない。
