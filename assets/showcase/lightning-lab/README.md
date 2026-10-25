preview GIFはローカルのみのLLM解析用で、リポジトリには含まれない。必要時に生成し、解析後は削除してよい。記録されたパスや録画情報は参照用で、ファイルの存在を保証しない。

# 枝分かれする落雷

上空から伸びるleader、青白い本放電と二回の再放電、着地点の放射arcと広がるring、暖色の火花を組み合わせた有限の落雷Sample。公開`RenderLineDefinition`で細い白い芯と広い青いhaloを描き、地面と石の光を放電のclockへ合わせ、明示したMultiScale Bloomを加える。

![枝分かれする落雷の実GPU録画](preview.gif)

6秒、960×540の実録画。実1920×1080 GPU Captureを50msのsimulation間隔で120枚取得し、縮小とGIF palette変換だけを行った。生成画像・補間frameは含まない。Capture間隔は実機FPSを表さない。

AI用の識別子は`vfx.lightning-strike`。[ai-sample.json](ai-sample.json)にSource、Live入口、調整点、確認範囲を登録する。Live Sourceには[lightning.json](lightning.json)を指定する。このmetadataはLive用manifestとは別。

`Scene.cs`、`LightningGeometry.cs`、`LightningAppearance.cs`、`Module.cs`と`lightning.json`を一緒に複製する。namespaceとmanifestのentry型を移植先に合わせる。`RenderLineDefinition`を含む`Engine.Rendering.Vulkan` DLLが必要。今回のSampleは受理済み`artifacts/line-renderer/products/live-v2`のエンジン／Live hostを再利用し、新しいエンジンAPIやBackendを追加しない。SDKへの同梱は別工程。

## 演出とclock

二つのeventを0.7秒と3.25秒から開始する。それぞれ0.22秒でleaderが地面まで伸び、本放電が始まる。本放電の開始から0.25秒後と0.49秒後に同じ経路を再放電する。経路はeventごとの固定seedから生成し、放電中に毎frame形を揺らさない。各eventは1.5秒で終了し、絶対時刻をmoduloで繰り返さない。

| 演出 | Sourceの既定値 |
| --- | --- |
| 主経路 | 35点、上端3.85mから着地点0.17mへ下降 |
| 枝 | 6本、各9点、主経路の中間点へ接続 |
| 主経路の全幅 | 白い芯0.018m、青いhalo0.085m |
| 本放電 | 0.14秒、その後0.075秒と0.105秒の再放電 |
| 着地点 | 水平ringと9本の放射arc、有限の減衰 |
| 火花 | 20本のballistic streak、直近0.045秒を線として描く |
| 周辺光 | 放電と同期するDirectional／PointLight |
| 合成 | HDR Forward、Additive、MultiScale Bloom、Target Tone |

leaderの伸長は主点列の途中までを切り出す。白い芯とhaloの断面coverageは公開Material Native式で評価し、`lightningGain`のscalar uniformで明滅を更新する。幅は世界mの全幅。枝は主経路より細く、先端へ幅0に絞る。主経路と火花はView alignment、接地ringとarcは固定上向き法線を使う。全てidentity World、CastShadow=falseで通常opaque Depthの遮蔽を受ける。

## 調整する場所

| 変更したい内容 | 主な入口 |
| --- | --- |
| 発生時刻、leaderの速度、再放電の間隔 | `LightningGeometry.Start`／`StrikeOffset`／`Evaluate` |
| 主経路の高さ、振れ、枝分かれ | `LightningGeometry.Paths`のseed、35点の式、branch roots／delta |
| 芯とhaloの太さ、枝の先細り | `LightningGeometry.Channel`の`RenderLineOptions` |
| ringの広がりと接地arc | `LightningGeometry.Impact` |
| 火花数、初速、重力、線の長さ | `LightningGeometry.Sparks`／`SparkCount` |
| 白／青／暖色のHDR値、断面coverage | `Scene.cs`のMaterial生成、`LightningAppearance.Emissive` |
| 放電時の周辺光 | `LightningAppearance.Lighting` |
| 構図、地面、石、Bloom | `LightningLabScene.Camera`／constructor／`Compose` |

`FrameAt(effectTime, cameraTime)`は演出時刻とCamera時刻を分けて与えられる。`Frame`では両方へ同じ経過時刻を渡す。時刻は有限の0〜86400秒。点列から全Mesh候補を先に作り、一つの`Scene.TryEdit`のdraft内でMaterial値とLightingも構成し、成功時にGeometry・Material・Cameraを一括採用する。点列変更とscalar gain／光の更新は、同じCook済みMaterialを使う。HDR色や断面式を変えたときは新Material候補をCookする。

このSampleはCPUで点列・Meshと有限のballistic streakを生成し、通常のGPU Mesh uploadを行う。GPU particle simulation／NumericHistoryは使わない。火花が作者の水平面より下へ落ちると線をcollapseするが、Sceneの物理衝突を計算するものではない。周辺光は簡素な地面と石を照らし、局所光の影や電気的な放電solverは追加していない。

`SaveCurrent`は受理済みShader／Material defaultsとuniformを保存する。CPUの点列やScene MeshはPipelineへ自動保存されないため、cold復元には同じcaller-supplied Scene Meshを与える。

## 実画面と確認記録

同じ受理済みエンジン製品／凍結4Sourceで、NoProfileの`video-v3`は360frame／Camera359変更、`profile-v1`は180frame／Camera179変更を確認した。実1920×1080 producerから1440×810共有Presentへ描画し、History0、通常画像転送0を確認した。CPU Meshの通常GPU uploadは行っている。作者Planは7Pass／5Compute／7Buffer／0Historyで、既存上限を維持する。

凍結したWindows CoreCLR／Forward／GPU1製品でfocused16確認passed（CPU6／Cookを含む）、GPU passed。2,379clockの独立double放電式との最大差は2.37488748×10⁻⁷。実Forward HDRはactive最大30.938745、clearを除いた発光和2,864.618910845369。opaque照明を除いた検査Sceneでは、開始前と終了後の全RGB画素がnative clear(.02, .025, .04)へ誤差0で戻り、同clockのHDR／表示画像がexact一致した。

描画後のSaveCurrentは225,649bytesで既存512KiB内。現在の4個のgainとMaterial／light defaultsを所有し、同じcaller-supplied Scene Meshを渡したbindingなしcoldでHDR／表示をexact復元した。負のradiance候補の拒否後も受理済みowner／revision／defaults／画像を保持し、accepted／rejected／cold ownerの全native資源を回収した。Probe-v5は警告0／error0、受理済みEngine.Core／Rendering／Vulkan DLLの直接参照とPDBの凍結239Source／対象4Sourceを確認した。全root Buildへ拡張しない。

Liveのproducer資源5,124／5,124、consumer25／25、共有export handle9／9、NT handle9／9を回収した。producer native peakは302,975,712bytes。Live初期のShader／Plan保存は256×144設定で225,377bytesで、focusedの描画後保存と別構成。Scene Meshの自動owned保存を意味しない。

実録画は120PNGから120GIF frame、各50msで総6,000ms、1,322,835bytes。Source PNGのhash、変換手順、duration列と最終GIF hashを原本へ記録した。Profileのwarm seq31〜180の150frameでnative13stageのfirst-startからlast-endは中央値1.758464ms／p95 3.8229824ms。Bloomのstage delta和の中央値は0.547328ms、Toneは0.294912ms。共有publication copyとconsumer Presentは範囲外で、群の中央値を足して全GPU中央値とせず、安定60FPSの認証へ読み替えない。

対象はWindows CoreCLR／HDR Forward／GPU受付容量1。GPU2、NativeAOT、SDK同梱、他Target、安定60FPS、Temporal／前頂点Motion、一般Scene collision、電気的な放電solverは今回の確認に含めない。詳細は[Sample契約](../../../spec/lightning-sample-v1.md)と[制作記録](../../../plans/lightning-sample-progress.md)を参照する。
