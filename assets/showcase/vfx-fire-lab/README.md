# GPU campfire

AI用の炎エフェクトSampleとして[素材索引](../ai-samples.json)へ登録した。安定IDは`vfx.campfire-volume-flow`。[AI参照metadata](ai-sample.json)にLive入口、複製するSource、調整点と品質所見をまとめた。[実録画preview](preview.gif)は`assets`内に保存し、Git管理外の検証directoryが無くても参照できる。

AIが新しい炎を制作するときは、`fire.json`と登録された7個のC#を同じdirectoryへ複製する。現在の入口は`Module.cs`の`new CampfireLabScene(identity,volume:true,flow:true)`。`CampfireVolume.Options/Medium`で厚みと密度／色、`CampfireLabScene.CreateOptions(bool,bool)`で煙と火の粉、`CampfireAppearance.SmokeWisps`で煙の筋、`Compose`でHeat／Bloomを調整する。位置と寸法を変えたら煙のOrigin、fuel、PointLight、Heat領域、Cameraも合わせる。

Liveで制作する入口（repository rootから、新しい出力directoryを指定する）：

```powershell
$env:ENGINE_SHOWCASE_RENDER_THREAD = '1'
$env:ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT = '1'
pwsh -File eng/engine.ps1 render showcase --watch --live-source assets/showcase/vfx-fire-lab/fire.json --output artifacts/ai-campfire/my-new-run --frames 720 --animation-step 0.016666667 --save-pipeline false
```

このコマンドは現在のSourceから制作する入口。下記の確認結果は凍結した製品の記録。`ai-sample.json`はAI向けの説明用であり、`--live-source`には`fire.json`を渡す。複製先でnamespace／entry型や監視file集合を変えたらmanifestを合わせてhostを再起動する。

現在の`fire.json`／`Module.cs`は、[体積炎と煙の流れ](../../../plans/vfx-volume-flow-progress.md)を明示選択する。[公開契約](../../../spec/vfx-volume-flow-v1.md)／[12秒の実録画](../../../artifacts/vfx-volume-flow/vfx-volume-flow-final.gif)。`CampfireVolume.cs`に非対称な3本の舌と3D密度を置き、一般`BoundedVolumeAuthoring`の16stepで発光／吸収を積分する。煙は128×128の裂けたwispsと`GpuParticleCurlFlowOptions`の横風・出生点curl変位を使う。煙自体はbillboardで、流体／燃焼solverではない。

新構成は21Pass／15Compute／20Buffer／4History。1080pのBuffer予算に公開StorageBudget128MiBを明示し、既定64MiB／最大256MiBを変更しない。Forward→透明Temporal→Volume→Heat→Bloom→Toneで合成する。煙opacity .24、wide Bloom32px。`CampfireLabScene`の`volume=false,flow=false`既定は旧比較用の構成を維持し、Liveだけ両方trueを選ぶ。`FrameAt`は効果時刻とCamera時刻を分けた観察に使える。

新構成の全3atlasを含む描画後SaveCurrentは499,458bytesで、全Material bindingを外したcold ownerでも復元を確認した。初期Live470,168bytesはatlasを含まない。focused118（CPU含む）／Catalog76、1080p共有720frame・通常転送0・全回収の原本は専用進捗を参照する。炎の細かい破断、煙の広い渦と自然な分裂、joint optics／体積Temporal／局所影は残務。

以下は旧19Pass版の制作・検証履歴。

`fire.json`をLive sourceへ指定する。公開C#で炎・火の粉・煙、薪と炭、周囲へのPoint Light、熱揺らぎ、広いBloomを組み立てる。[制作・検証記録](../../../plans/vfx-campfire-progress.md)／[公開契約](../../../spec/vfx-campfire-v1.md)。Windows CoreCLR／HDR Forward／GPU1を対象にする。

`CampfireLabScene`は炎64／火の粉32／煙32、総128slotを一つのGPU状態と透明meshへ収める。全Emitterの粒子を共通のdepth順へ並べ、atlas・寿命・size・色・opacityをEmitter別に適用する。粒子ごとのCPU更新や通常DrawのGPU読み戻しは行わない。`Input(elapsed)`は共通controllerをSeekする。

デモは0秒から炎と火の粉、.25秒から煙を生成する。4秒で炎と火の粉の生成停止、5.2秒で煙の生成停止、5.8秒で全Emitterを再開、8秒で火の粉をBurstする。Point Lightと熱揺らぎの強さは、有限入力から求めた残存する炎の寿命に追従する。消火後も煙と火の粉は各自の寿命まで残る。

`CampfireAppearance.cs`がPBRの床・壁・燃料材質、有限Point Light、煙と火の粉のstraight RGBA Data atlasを提供する。`CampfireFuel.cs`は丸めた薪と小さな炭の通常meshを作る。火のatlasは既存の[FireAtlas.generated.cs](FireAtlas.generated.cs)を再利用する。16コマ／64pixel tile／4×4／262,144bytesで、lossless gzipをC#へ埋めている。[生成画像とimport記録](../../../artifacts/vfx-fire-quality/generated/import-manifest.json)を維持する。外部画像ファイルのruntime読込みは不要。

粒子はsoft intersectionとbirth／death coverageを持つPremultiplied HDR sprite。直接透明ImageのTemporalを通し、有限ellipsoid内のDepthで守られた熱揺らぎ、狭広2scale Bloom、Target Toneの順に合成する。Bloomはthreshold .6、intensity1.1、狭8／広64pixel、広成分.72。煙のopacityは.16、火の粉radiusは.015m。強度や寸法は演出値であり、燃焼や煙の温度を解くSimulationは含まない。Point Lightにlocal shadowは無い。

共通particle NumericHistory2本と、透明Surface／HDRのView History2本で計4本。`AppearanceScope=TransparentLayer`を明示し、透明layerの実依存を照合する。opaque照明と後段Heat／Bloomの値更新はView Historyを毎frame resetさせない。透明atlasの変更はViewだけをresetする。旧AllAppearanceの保守的な既定動作は維持する。

現在のSampleは19Pass／14Compute／19Buffer／4History。共通particle8Compute、透明Temporal3Pass、Heat1、Bloom6、Tone1。Sampleだけ`MaximumPrefilterLevel=1`を明示し、2×2のbright prefilterからlevel2／3へ段階縮小する。Bloom helperの既定2は維持する。Materialはatlas3＋field4、sampled resource7／上限8。Extended24Passと既存Shader・保存上限を維持する。Target Profileには新しい透明appearance scopeのCapabilityを明示する。Target側の追加Bloomは使わず、recipeのBloomを一度だけ実行する。

初期Live `Create`は`build.MaterialPrograms`を使い、そのMaterial-ID `Defaults`は空で、所有するatlas textureは0枚。最終Liveの256×144初期DPVは451,510bytes。Shader／Plan／有限入力は保存するが、3atlasを自立復元する経路は描画受理後の`SaveCurrent`である。`SaveCurrent`は3atlasと受理されたMaterial-ID別の材質・照明値を所有し、新ownerは全game bindingなしで有限入力からcold再開始する。GPU粒子状態のcheckpointは保存しない。

保存には既存の`--reflection-encoding compact`を明示する。19Passの明示prefilter選択とstate Shaderの情報保持compact化により、最終`campfire-v6`では受理初期ownerの`SaveCurrent`520,410bytes、描画後520,409bytesが既存512KiB内に収まった。両packageが3atlasと全Material-ID Defaultsを所有し、それぞれ新ownerへ全game bindingなしで復元して独立粒子状態・実GPU atlas／材質・HDR一致・通常転送0・回収を確認した。GPU checkpointは使わない。Effect input snapshotの最大1MiBとowned DPV512KiBは別の制約。

`campfire-v5`はHeat検査oracleの正射影向きの誤りで停止した原本を保持する。production Heatを変更せず独立inverse projectionに訂正し、`heat-v2`はGPU41確認passed、最大誤差2.98e-5。最終probe-v15の[`campfire-v6`](../../../artifacts/vfx-campfire/campfire-v6/report.json)は116確認passed。`legacy-fire-v1`は34確認と旧11生成Source hash保持、`composite-v2`は67、`bloom-v4`は84、`catalog-v8`は76確認passed。

最終live-v7の[`video-v2`](../../../artifacts/vfx-campfire/video-v2/live.json)は実1080pで720frame完了、Camera719変更、4History世代1保持、通常画像転送0、正常回収を確認した。[最終実GIF](../../../artifacts/vfx-campfire/vfx-campfire-final.gif)は60枚×200msの12秒、768×432、8,083,608bytes。実キャプチャのresize／palette変換だけで作り、生成frameや補間は使わない。[PNG hash・再読込検査manifest](../../../artifacts/vfx-campfire/vfx-campfire-final.gif.manifest.json)／[GIF再現script](../../../artifacts/vfx-campfire/encode-vfx-campfire-gif-v2.py)を保存した。

同じProduct／実行時Game Sourceの`profile-v2`180frameと`no-profile-v2`600frameでも、4History世代1・通常転送0・回収を確認した。[性能原本集計](../../../artifacts/vfx-campfire/performance-summary-v2.md)／[全原本hashと数値](../../../artifacts/vfx-campfire/performance-summary-v2.json)／[解析再現script](../../../artifacts/vfx-campfire/performance-analyze-v2.py)。Profileのwarm150frameで34 native Graph query span中央値4.963ms／p95 7.302ms、19 authoring Pass合計中央値2.618ms。共有publication copyとconsumer PresentはこのGPU測定範囲外。Bloomはlogical7／physical6 Buffer、518,400bytes再利用、producer native peak727,986,608bytes。Profileの約3秒とStop／restartを含むNoProfileの約10秒は異なる時間範囲で、性能比や安定60の認証には使わない。

focused検査の入口は[verify-vfx-composite.ps1](../../../eng/verify-vfx-composite.ps1)と[verify-vfx-campfire.ps1](../../../eng/verify-vfx-campfire.ps1)。固定製品／Source条件、途中失敗と実画面の結果は[進捗](../../../plans/vfx-campfire-progress.md)を参照する。共有rootの別工程の未完Sourceを含む全体Buildと、凍結した検証SourceのBuildを区別する。

旧`FireLabScene`／`Scene.cs`は単一炎の数値fixtureとして維持する。[単一炎の品質記録](../../../plans/vfx-fire-quality-progress.md)／[旧実画面GIF](../../../artifacts/vfx-fire-quality/vfx-fire-improved.gif)。旧単体の初期DPV368,777bytesと現在Campfireの初期Live DPVはいずれもatlasを含まず、描画後の`SaveCurrent`が受理Material-ID Defaultsを所有する。

volume smoke、燃焼流体、local-light shadow、大量粒子／indirect、GPU2、魔法弾／ribbon、NativeAOT／SDK／他Targetと安定60は後続。
