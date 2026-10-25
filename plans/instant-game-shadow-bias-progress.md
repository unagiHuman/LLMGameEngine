# G7 床の縞状自己影／Receiver-plane深度補正

2026-10-22。床／箱に見えていた縞状の自己影を修正した。[公開契約](../spec/receiver-plane-shadow-v1.md)。成果物は`artifacts/instant-game-shadow-bias-20261022`。

## 実装

比較補間PCFへ、幾何法線を明示的に渡すShadowVisibility／DirectLightingのoverloadを追加した。各Shadow texelの中心で本来の受信面深度を求めて比較するため、cascadeの投影・解像度・Camera refit後の画素サイズに追従する。既存の固定bias 0.0008と1024／512／256のmapを維持している。

Deferredは同じObject IDの隣接Depthから幾何法線を復元する`ShaderGraphBuilder.GeometricNormal(gbuffer)`を使用する。BRDFには従来の法線mapを使い、影の面補正とは分ける。透明面にも幾何法線を渡す。Fragment／Computeで共通の投影計算を使い、画面微分を必要としない。Shadowの80／384byte ABI・GPU画像・所有layoutは変えない。

旧引数だけの呼出しは従来の比較を使う。新overloadはInterpolated filterのopt-in。Web CookはIRに従って1／2種類の関数のLoad数を厳密に検査し、単一／cascade・材質／汎用Color／Computeを同じarrayへ変換する。

## SDKと独立Build

- 最終SDKは`EngineSdk-v2`。33profile／995payload・参照2306file。manifest SHA256は`f6642c97f0d3e2f86743d32b37f832d7ea18d2c1e742e1384805e84807484f4a`。全payloadのサイズ／hash、変更した9engine sourceのsnapshot一致、旧33template303file同byteを確認した。
- Sourceなしの最終consumerは`consumer-v3/consumer-runtime-ws7-e8729a86`。Sにはsrc／sourcesがなく、9game C#・7engine DLL・ProjectReference0。3つの新しい空NuGet／CLI cacheと空EM_CACHE、SDKのlocal package feedからCoreCLR／NativeAOT／実LLVM WASMを生成・Build・実行した。
- 各形式Host31＋Scene76＝107条件。40byte保存／8192byte PCMを含むHost JSONは全byte一致。Sceneの最大数値差はCoreに対してNative 3.31e-6／WASM 7.87e-6で、既存のabs3e-5＋rel3e-6以内。許容値は変更していない。raw JSON・binlog／logを保持した。

## 画質と動作確認

床だけをcasterにした画像と、全casterを無効にした画像のLinear HDRを比較した。床の影生成を有効にした状態で、次の全領域が完全一致した。次に通常のcasterを戻し、物体から落ちる影が存在することを別途確認した。

|視点|Windowsの床pixel／各Runtime|Chromeの床pixel|自己影の誤差pixel|通常casterによる床の影pixel：Windows／Chrome|
|---|---:|---:|---:|---:|
|近景|19936|330936|0|1049／15848|
|遠景|4201|59884|0|171／2630|
|移動後|18459|299740|0|2050／20740|

- 両Windowsの256×144診断では、接地点の3pixel以内に影が19／30／9pixel存在することも確認。3視点とも床のself-shadow HDR差は厳密に0。両Runtimeで同じ結果だった。
- 両Windowsは各180Present・19Camera／16移動frame。1920×1080の近景／遠景／反転／mouse・透明／加算／照明／影切替、拒否／復帰を確認。renderer324/324・presenter23/23・handle9/9、通常readback0。PNG16組は全組同画素。不透明Depth／IDは16組すべてで両Runtime間・修正前の製品と一致した。
- 実Chrome headlessは53条件＋公開C#Scene76条件。Intel gen-12lp・fallback=false、1144×544。3視点の床計690560pixelでself-shadow HDR差0、実際の物体の影を保持。DOM右drag／W移動・cascade追従、材質／照明／影、GPU拒否後の値／HDR保持と復帰、保存復元も確認。通常readback0・終了GPU資源／byte0・audio closed。
- 追加の公開API／実Slang→WGSL試験17条件を通過。法線の型・所有者・Nearest拒否、80byte ABI、単一／cascade×Color／Compute×従来／補正／混在の12Shaderを含む。実配布module／manifest／C#packetで48契約も通過した。
- 保存された[Windows近景](../artifacts/instant-game-shadow-bias-20261022/windows/CoreCLR/near.png)・[遠景](../artifacts/instant-game-shadow-bias-20261022/windows/CoreCLR/far.png)、[Chrome遠景](../artifacts/instant-game-shadow-bias-20261022/browser/009-far.png)・[移動後](../artifacts/instant-game-shadow-bias-20261022/browser/010-mouse-move.png)を目視し、床／箱の縞の解消と影の表示を確認した。

追加のGUIブラウザー起動は`trusted Node process exited unexpectedly; kernel reset`で利用できなかった。headlessの実Chrome／DOM経路を確認済みだが、物理マウスのハードウェア試験は行っていない。`browser-ui.json`に記録し、driverに固定されていた過去のCUAエラー文は今回の結果から除いた。

取得済みの短期計時も`performance.json`へ集計した。Windowsは1920×1080・近遠／移動を含む180frameの先頭10を除いた170標本で、記録されたgeometry／lighting＋Post GPU合計中央値Core 6.753344／Native 10.575424ms、p95 24.814592／23.797088ms。CPU Draw wall中央値8.7439／13.3453ms、主renderer割当288795104byte。共有Shadow producerはこの合計で個別計時していない。Chromeは4warmup＋12固定frame、記録stageSum中央値4.58752／p95 7.143424ms、通常論理126512004byte。計時用65536byteは別。異なるadapter／計時範囲で、速度順位や全frame60FPSを認証する測定ではない。Windowsの尾部時間と一般Sceneの性能は継続課題とする。

## 修正経過と整理

最初は透明材質で幾何法線入力を二重定義して拒否され、既存入力を共有する形に直した。次にWeb変換が従来のLoad数1を前提にして拒否したため、宣言されたoverload数を検査する形へ修正した。最終SDKは新しい3空cacheで全形式を再確認している。SDK pinや数値許容値を緩めていない。失敗したgame source／authoring入力・最初のWeb変換source／manifest・logを保持した。

今回専用の不採用SDK／重複S・Cook／Build中間物・Chrome profile等を整理した。workspace 3192822850byte、3回のTemp 5226712552byte、計8419535402byte（約8.42GB論理）。最終EngineSdk-v2・SourceなしS/G/B・Source／必要なbinlog／実PNG／JSONとShader証明WGSLを保持。共有cacheと他タスクの製品は変更していない。

## 起動と範囲

`pwsh -File eng/play-shadow-bias.ps1`。Windowsは`-Runtime CoreCLR`／`NativeAOT`。試遊は http://127.0.0.1:8805/ 。右dragで視点、WASD／QEで移動できる。

低解像度の遠景の輪郭、非常に細い面／急な曲率での幾何法線fallback、ほぼ光と平行な受信面などの制限は残る。全Sceneの旧呼出しを暗黙に置き換える実装ではない。透明Shadow生成・屈折／OIT等と[49カテゴリ](instant-game-capability-roadmap.md)は継続する。写実品質／全frame60FPSの認証ではない。
