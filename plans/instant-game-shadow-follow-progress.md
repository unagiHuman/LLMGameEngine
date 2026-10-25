# G7 カメラ追従cascade refit／Web Shadow値更新

2026-10-22。表示Cameraに対する既存Refitを、NativeとWebの同じフレームへ接続し、主要経路を確認した。[公開契約](../spec/shadow-follow-v1.md)。成果物はartifacts/instant-game-shadow-follow-20261022。

## 実装と配布

- RenderAuthoringPlan.WithDirectionalShadowValuesによる同一レイアウトのCPU intentコピーと、RenderWebScene.Update(scene, values)を公開。Web frame.shadow.valuesへ既存Shadow schema1〜4の完全な宣言を送る。省略時は元のCook宣言、明示nullは拒否する。元のpacket／manifestと所有hashは維持する。
- map ID／size・段数・順序・filter・Light ID／方向等を固定し、選択View・投影・split・bias／PCF・blendを検査する。caster map、lighting、透明材質の全Shadow uniformを段階的にuploadし、GPU成功時に値と画像を受理、失敗時には前の全uniform値へ戻す。caster cullingとcached／uncached generic computeも同じフレームの投影を使う。
- 例のlive HostがFollowShadowsを明示的に有効化し、近遠／反転／右drag／WASD・QEで表示Cameraへ3段をrefitする。初期Cookは固定の所有宣言を使い、追従計算のRuntime間丸め差を所有hashへ混ぜない。Shader再Cook／GPU ownerの作り直しは不要。
- 限定Buildは警告0・error0。通常SDKはEngineSdk、33profile／995payload・879225723byte・参照2303file。manifest SHA256はfaad4dd1983b0a4d47adcd3b7f9755f1f4746e79522a52cb1c750e768572ca10。エンジン27source・両Web profileの配布module一致、旧33template303file同byte。
- 最終SourceなしSDKはconsumer-v2/consumer-runtime-ws7-2c45d455/S。9game C#／7engine DLL・ProjectReference0からCoreCLR／NativeAOT／実LLVM WASMを生成・Buildした。runtime別3空NuGet／CLI cacheと空EM_CACHE、SDK内package feed限定。report／runtime-report／binlog／logに保存している。

## 動作確認

- 各形式はHost31＋Scene76＝107条件。40byte保存・8192byte PCMを含むHost JSONは3形式全byte一致。初期所有hashは一致し、refit値の最大数値差はCoreに対してNative0.00000331／WASM0.00000787。既存のabs3e-5＋rel3e-6以内で、比較値は緩めていない。Scene raw JSONは異なり、原本を保持。Core／Native742117byte、WASM742450byteで1MiB ABI内。
- 両Windows各180Present・19Camera／16移動。近景／遠景／反転／mouse経路、透明位置と照明切替を確認。通常画像転送0、renderer324/324・presenter23/23・handle9/9。GPUの全資源を回収した。
- 両Windowsの256×144診断でカメラ移動後の3mapが594280／158480／3913pixel変化。GPU割当を維持し、layout拒否後も受理HDRを保持。独立した透明receiverのShadow受信はglow179／red288／cyan187pixel、復帰HDR全値一致・GPU0。
- 16組のPNGを保存。跨Runtimeは15組に差があり、最大55pixel／18階調。1組は同byte。各Runtime内の透明・加算・影の復帰／拒否後画像は完全一致。不透明Depth／IDは全16組で一致し、各Runtimeの11切替でも同一だった。
- 実Chrome headlessは52条件＋公開C#Scene76条件。Intel gen-12lp／fallback=false、1144×544。3map深度503287／119918／1732pixel、Camera移動で503287／133768／3094pixelが変化した。同じCameraのまま投影値だけを更新して32903HDR pixelが変化し、GPU資源数／byteは増えていない。
- Shadow値upload後に、診断用の不正な透明Radianceで実GPU拒否を発生させた。受理Shadow値・HDRを保持し、次の正常フレームでHDR全値と3影mapを完全復帰。診断だけで材質UBOを一時変更し、元のbyteを戻している。製品APIの検査を省略する入口は追加していない。
- DOM右drag／W移動と受理Shadow宣言の同期、保存復元、nonzero PCM／AudioContext running→closedを確認。通常画像転送0、終了GPU資源／byte0。Computer UseはCreateProcessSecurityEnvironment HRESULT 0x800705AAで起動できず、物理device入力の追加確認は未実施。音声autoplay overrideは隔離した試験profileだけに使用した。
- 最終製品のmanifest／packetと配布moduleで48契約を確認。値のlayout／ID／方向／map順／非有限値・選択View・null拒否、全7uniformの事前準備とrollback、cached／uncached computeの投影再取得を含む。旧cascade32条件も通過。

## 代表計測と見た目

Windowsは1920×1080、10warmup後170標本。記録されたgeometry／lightingと5post passの合計中央値Core2.82784／Native2.856736ms、alpha1.449024／1.447232ms。主renderer割当288795104byte。共有Shadow producerはこの合計で個別計時していない。

Chromeは4warmup後12標本、stageSum中央値10.878976ms・p95 12.386304ms。GPU論理126512004byte、peak240571952byteで既存256MiB予算内。adapter／解像度／計時範囲が異なり、Windowsとの速度順位や全GPU frame／60FPSは認証していない。

近遠・移動後の実PNGを目視し、物体と影・透明receiverの表示を確認した。床／箱の縞状の自己影と遠景の粗い影は残り、写実品質は未受理。visual-review.jsonに画像と判断を保存した。

## 修正と整理

最初の独立3形式では、refitの小さなRuntime差を初期宣言に使ったため材質所有hashが変化し、WASM比較で拒否された。初期宣言を固定し、live Hostだけで明示的に追従値を送るよう修正した。同じSDK・新しい3空cache／空EM_CACHEで全形式を再確認した。hash照合も数値の許容値も変更していない。最初のWASM／JSとgame source・原本Scene JSON・log／binlogを保存し、整理後も失敗Scene出力743857byteを同byteで再現できることを確認した。

先行CompileのToJson API名／nullable、fixtureの初期refit冪等性、Cookに渡す配布Shader path、ブラウザー試験の変数scopeも修正し、失敗logを保持している。

今回専用のtool／obj／build／Chrome profile・重複失敗SDK／製品・Tempを整理。workspace4581file・1184096742byte、Temp6865315088byte、計8049411830byte（約8.05GB論理）。最終SDK・SourceなしS/G/B・実PNG／JSON／trace／logと失敗WASM原本を保持。共有tool／engine cacheは変更していない。

## 起動と継続

pwsh -File eng/play-shadow-follow.ps1。Windowsは-Runtime CoreCLR／NativeAOT。ローカル試遊は http://127.0.0.1:8804/ 。右drag・WASD／QEと近景／遠景で、Cameraとcascadeの投影が追従する。

自己影のbias／cascade画質改善、透明Shadow生成、Light方向のlayout変更、Cube／環境光・屈折／OIT、交差Mesh・History／変形と[49カテゴリ](instant-game-capability-roadmap.md)は継続する。
