# 枝分かれする落雷・制作と確認

2026-10-09。ユーザーの「落雷のエフェクトを作成してほしい」へ、公開Line Rendererを使うLightning Labを追加した。[制作ガイド](../assets/showcase/lightning-lab/README.md)／[Sample契約](../spec/lightning-sample-v1.md)／[AI metadata](../assets/showcase/lightning-lab/ai-sample.json)／[実録画](../assets/showcase/lightning-lab/preview.gif)。focused16（CPU6／Cookを含む）・GPU、実Live／Profileと録画、保存・同Scene bindingなしcold・旧owner保持・全回収を確認した。

## 見た目と構成

上空から下降するleader、細い白い芯と広い青いhalo、6本の枝、同経路への二回の再放電を使う。着地点には9本の放射arcと広がるring、20本の暖色ballistic streakを加える。地面と周囲の石へ、放電と同期するDirectional／PointLightを適用し、明示MultiScale Bloomで発光の広がりを描く。

eventは0.7秒と3.25秒から開始し、各1.5秒で終了。leaderは0.22秒で地面へ到達し、本放電／再放電は同じ固定seedの経路を使う。Cameraは6秒で16度のyaw移動。絶対時刻のmodulo反復を使わず、終了後の発光は残さない。

4C#＋Live manifestを`assets/showcase/lightning-lab`へ保存する。CPUで点列・Mesh候補を作り、通常GPU uploadする。GPU粒子simulation／Historyは追加しない。全Mesh候補を先に作り、一つのScene editのdraft内でMaterial値とLightingも構成し、成功時にGeometry／Material値／Lighting／Cameraを一括採用する。同じCook済みMaterialのscalar gainを更新する。

## 凍結Sourceと製品

受理済み`artifacts/line-renderer/products/live-v2`のEngine.Core／Rendering／VulkanとLive hostを再利用するsample-only工程。今回エンジンDLLを再Buildしない。新API／Backend／ABI／保存schema／上限は追加せず、並行するroot描画閉包と他セッションの作業を維持する。

新Sampleとfocused検査を`verification-source-v5/Probe`へ凍結し、Probe-v5は受理済みEngine.Core／Rendering／Vulkan DLLを直接参照してBuildした。警告0／error0、3DLLはaccepted Live-v2とexact一致。`source-v5-before-build.json`が凍結manifest、`pdb-audit.json`はPDBの239既存Source／対象4Sourceを確認しpassed。凍結したLightningScene／Geometry／Appearanceはrootの3Sample Sourceと一致し、checker SHA256は`74e8dd2d4323c599223eccca57f35c10bafce1c704aaf6fb554ca991177992f3`。Liveの5DLLも各実行の前後でexact一致した。

既存の成功済みLine Renderer／VFX／海suiteを繰り返さず、Source／製品の実行前後hash、引数、日時と失敗原本を`artifacts/lightning-lab`へ保存する。build-v1はroot Programと凍結Probe baselineの参照不一致で失敗したため参照を修正した。video-v1の重複Object IDを修正し、video-v2の簡易stage調整前画面を保持して、最終game-source-v3／video-v3を確認した。focused-v1は開始前／終了後のRGBを0と期待したfixtureの誤りで失敗。既存native Forward clear(.02, .025, .04)を独立期待値へ明示した検査版v5／focused-v2で修正し、失敗原本を成功へ読み替えない。エンジンのclearを変更したものではない。

| 証拠 | 現在の状態 |
| --- | --- |
| Sample Source／Probe Sourceの凍結識別 | game-source-v3／verification-source-v5、PDB239既存＋対象4Source passed |
| Probe Build・accepted DLL exact一致 | probe-v5 警告0／error0、3Engine DLL exact |
| focused CPU／Cook／GPU | focused-v2 16確認passed／failed0、GPU passed |
| Material defaults保存／同Scene bindingなしcold | 225,649bytes・4gain owned・HDR／表示exact |
| 不正候補の旧owner保持・正常回収 | 負radiance候補を拒否、受理revision／defaults／画像保持・全回収 |
| 実1080p共有Live・Camera変更・通常画像転送 | video-v3 360frame／Camera359、通常画像転送0・全回収 |
| 作者Pass／Compute／Buffer／History | sample-plan.json：7／5／7／0 |
| 実GPU録画／GIF source hashとduration | 120実PNG→120GIF frame、各50ms、計6,000ms |
| Profileと費用の限定値 | profile-v1 180frame／Camera179、native span中央値1.758464ms／p95 3.8229824ms |

## 機能と所有の確認

focused-v2の16確認passed／failed0、GPU passed。CPU6確認は35点主経路と6本の9点branch、branch先頭の主経路へのexact接続、最短segment約0.06041495m、event別seedの区別とowned点列再生成、有限入力拒否を確認した。2,401clockで有限eventの開始前／終了後と非negative gain、2,379clockで独立double pulse／afterglow／impact／spark式を確認し、最大差2.374887483336252×10⁻⁷。float branch boundaryの2µs以内はdouble比較から除外する。

CPU Meshは有限32byte頂点・unit Normal・実面積を持つ693triangle／4Additive instanceで、後のScene変更後も旧Frameのowned入力が変わらない。GPUではopaque照明を除いた192×128検査Sceneの実Forward HDRを比較した。放電時の最大30.938745、native clearを除いた発光和2,864.618910845369。開始前／終了後は全RGB画素が(.02, .025, .04)へ誤差0で戻り、alpha差0、同clockのHDR／表示画像もexact一致した。Bloomを含む制作画面とCamera移動は実Live録画で確認する。

受理Draw後の`lightning.dpv`は225,649bytes、SHA256`df96310cc4bf3d06c2dab649ea01b2ad926e443a5cbe0358bcf0a4bd3eacf2dc`、既存512KiB内。現在の4個のgain、Material／light defaultsとShaderを所有する。新ownerへincoming Material bindingを渡さず、同じcaller-supplied Scene MeshからHDR／表示をexactにcold復元した。CPU点列やScene MeshはPipelineへ自動保存しない。

負radianceの不正候補を`MATERIAL_NONFINITE_RESULT`で拒否し、受理済みowner／revision／defaults／HDR／表示を保持した。accepted／cold／rejected ownerの正常回収を確認。focused原本の4teardown観測は76／76、278／278、98／98、326／326で、いずれもlive0／allocation0／poisoned false。観測を独立した寿命総数へ合算しない。原本は`focused-v2/report.json`、`execution-focused-v2.json`と`lightning.dpv`。

通常画像転送0の確認と、CPU点列／Meshの通常GPU uploadを区別する。GPU粒子simulation／NumericHistoryの保存やcheckpointは存在しない。

## 実GPU録画と費用

同Product／凍結した`game-source-v3`の4Sourceで、`video-v3`は360frame／Camera359変更、Profile無効。固定animationStep1/60で、3frameごとの120実Captureを取得した。`profile-v1`は180frame／Camera179変更。producerは1920×1080、共有Presentは1440×810。両runのHistory0、通常画像転送0を確認した。CPU Meshの通常GPU uploadはある。

実GPU PNGを960×540へ縮小してGIF paletteへ変換し、[Sample内preview](../assets/showcase/lightning-lab/preview.gif)へ保存した。120GIF frame、各50ms、計6,000ms、1,322,835bytes。SHA256は`87ca576bddd59cb313e3f55f282594c02df9fe2e1c43ab826e466daad0abf464`。生成画像／補間frameを使わず、Source PNGのhash、変換手順、実frame duration列を`video-v3-final.gif.manifest.json`に記録した。GIF cadenceは実機FPSを表さない。

最終videoのproducer資源5,124／5,124、consumer25／25、共有export handle9／9、NT handle9／9、process handle1／1を回収し、live資源0／未完了slot0を確認した。Profileのproducer2,704／2,704、consumer25／25、export／NT各9／9も回収。producer native peakは両run302,975,712bytes。Live初期のShader／Plan保存は256×144設定で225,377bytes。focusedの描画後Material保存と別構成で、CPU点列やScene Meshの自動owned保存を意味しない。

Profileのwarm seq31〜180の150frameで、native13stageのquery metadata／順序／delta合計を確認した。first-startからlast-end GPU spanは中央値1.758464ms／p95 3.8229824ms。Bloom6のstage delta和中央値0.547328ms、Tone0.294912ms。共有publication copy／consumer Presentを含まず、群の中央値を足して全GPU中央値としない。安定60FPSの認証ではない。`performance-summary.json`と`execution-video-v3.json`／`execution-profile-v1.json`へSource・Product識別と原本の限定値を保存する。

## 再利用と品質の範囲

AI素材索引の`vfx.lightning-strike`からSource、Live入口、調整点と実録画を探せる。`LightningGeometry`のseed／枝／clock／幅／ballistics、`LightningAppearance`のHDR色・断面coverage・周辺光、`Scene`のCamera／Stage／Bloomを調整する。

火花の地面判定は作者の水平面を下回る線をcollapseする限定処理。一般Scene collision、局所Shadow、Temporal／前頂点Motion、電気的な放電solverではない。Windows CoreCLR／HDR Forward／GPU1の限定Sampleで、GPU2／NativeAOT／SDK同梱／他Target、一般制作品質、安定60FPSの認証は別工程。今回のcommit／pushは依頼対象外。
