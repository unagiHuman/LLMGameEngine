# 海Sceneの空気感・大気と沿岸霞

2026-10-08、10.66。ユーザーの「空気感がありませんね」への対応。[公開C#制作と所有契約](../spec/coastal-air-v1.md)。海Sceneの空は大気Sourceを使っていたが、地物までの空気の減衰・散乱は接続されていなかった。数十mのSceneでは通常の大気の減衰も小さく、50mのRGB透過率は約.99964／.99925／.99828だった。

## 今回の制作

`assets/showcase/tidal-cove/AirRecipe.cs`で、同Viewの最前面Depthから物理大気のRGB輸送と、明示の低層沿岸mistを1 HDR Color Passへ構成した。水面の後、既存Temporal／Bloom／Tone／FXAAの前へ接続する。mistは海抜0でextinction .0045/m、scale height5m、8〜14mでfade、最大96m・8step。太陽方向のphaseと同Sun Shadow、同Sourceの上向きDiffuse Cubeによるambient近似を使う。大気の係数を地球全体で濃くする制作とは区別する。

`run.ps1 -AirMode Off|Physical|Coastal`で比較でき、既定Coastal。Source inspectionは係数・距離・近似範囲を返す。特殊な影／水光学診断と水中は従来の専用構成でAirを通らない。24 Color Pass／4History、32 Native・96Resource／48Pass・既存保存／容量上限を維持する。通常Camera変更でSky／IBLを再Bakeしない。

## 実行基盤の訂正

新しい公開Colorから既存Sun Shadowを読むと、Material-ownedの同じmapがDeferredとgeneric Colorの異なるGraph名で重複し、初回は`GRAPH_BOUNDS`で実Renderer候補が失敗した。`MergeDeferredGraph`で既存exact Scene／ID／hash検査を通し、Resourceと全Accessを実depth producer名へ統一した。mapの再生成や上限の拡張はしない。異なる宣言を名前だけで統合しない。

focused `deferred-material-shadow`の既存独立PCF／depth oracle、owned保存／cold／失敗旧版保持の判定を維持し、公開ColorのShadow read・単一producer／writer・独立HDR期待値を4stageに追加した。**41確認passed、failed0**。3ownerの回収観測は76／76、291／291、241／241、全live／allocation0。[原本](../artifacts/coastal-air/shadow-alias-regression-v1/report.json)。

## 実画面・時間・回収

- 最終Sourceは15fileの`source-v2`。初回.008/mは濃すぎたため.0045/mへ調整し、旧Sourceと画面を保持した。CPU inspection passed、現在Sourceとのhash差分0。ゲームSourceだけで表現を制作し、エンジン変更は一般Graphの同Shadow alias訂正と診断Dataに限定する。
- 同Camera／固定Time6の[実GPU比較PNG](../artifacts/coastal-air/air-comparison.png)。左は空だけの旧Scene、右は最終Coastal。画面から遠い島のcontrastが減り、太陽周辺と地物の色がつながる。これは実共有Game View Captureの縮小比較で、生成画ではない。
- 最終`coastal-video-v1`は180frame／animation step1/60、Camera179変更、1920×1080 producer→1440×810縮小共有Present。4History世代は1のまま各181frame。180Present完了／pending0、failure／cleanup failureなし。通常画像readback／CPU転送0。明示Capture30frameごとの[3秒GIF](../artifacts/coastal-air/coastal-video-v1/preview.gif)は6枚の実画面で、連続60FPS録画や性能計測ではない。
- 最終producer709／709、consumer23／23、NT9／9、live／allocation0・retired ALC0。producer native peak857,786,768bytes。Offの824,608,784bytesから33,177,984bytes（約31.64MiB）増える。追加HDR出力とnative管理費用を含む実値で、256MiBの論理数値Buffer上限と同じ指標ではない。
- Engine Live Buildはtargeted CoreCLRの警告0／error0、61.01秒。fixtureだけのBuildは警告0／error0、43.56秒。Live／ProbeのRendering・Vulkan DLL hashは一致。GPU suite全体、SDK、全solutionは繰り返していない。

## 短い費用比較

同じ`live-v1`、最終`source-v2`、Beach、animation step1/60、各180frame、Profile有効・Capture無し。GPU runは逐次、Build／他GPU runとは重ねず実行した。初回32frameと最終Captureを除く各147sample。

|測定|Air Off|Coastal|
|---|---:|---:|
|全GPU区間中央値|13.2660ms|17.0376ms|
|全GPU区間p95|15.5043ms|18.8533ms|
|host Draw中央値|17.0661ms|19.3633ms|
|host reply span throughput|50.7264FPS|46.9929FPS|
|16.67ms超のreply間隔|131／146|146／146|

追加Air Pass単体は中央値**2.0429ms**／p95 **4.2493ms**。全GPU区間の差には既存Passの変動も含むため、3.7716ms全てをAir Shader固有費用としない。queryの無い共有copy、consumerと物理scanoutは全GPU区間に含まない。短い各1runで、長期安定60の測定ではない。追加後はGPU中央値も16.67msを超えており、費用削減が必要。[Off原本](../artifacts/coastal-air/profile-off-v1-stats.json)／[Coastal原本](../artifacts/coastal-air/profile-coastal-v1-stats.json)。

## 残る範囲

見た目の接続と実動作を確認した初回制作で、参照動画品質全体の完成ではない。次は公開構成から選べる低解像度輸送／再利用LUTと、薄層・動くCameraの時間品質。24Pass上限へ達しているため、別Passを単純追加する前に既存資源・合成を整理する。Shaderだけの存在を高速化成功としない。

物理大気とmistは順に合成する局所近似で、同時混合mediumの厳密積分ではない。薄層の8step精度、反射／屈折の続く光路、雲とのjoint transport、風で動くmist、multiple scattering／一般高度・広域Scene、連続水中、全Console／NativeAOT／SDK／他Target、LLM制作評価は未認証。高品質Sceneの大容量owned保存は以前からの残務で、今回未実行。

Source495fileの確認は現在checkoutの描画overlayで、pure mainや全依存snapshotではない。[completion.json](../artifacts/coastal-air/completion.json)へ範囲・Product hash・最終Source一致・回収・費用を保存する。初回失敗`coastal-beach-v1`／dense lookdev `coastal-beach-v2`の原本を上書きしない。
