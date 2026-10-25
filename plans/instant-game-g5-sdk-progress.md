# G5 SDK統合

2026-10-20。Skeleton／Skin／Clip、Mixer／Event、Animation State Machineを3つの独立ゲームtemplateとして通常binary SDKへ統合した。checkout外・エンジンSourceなし・新規空NuGet cacheからCoreCLR／NativeAOTの全6gameを生成・Build・実Window実行した。G5のWindows SDK接続の主要経路であり、全49カテゴリやWeb等の完了ではない。

契約は[scene-g5-sdk-v1](../spec/scene-g5-sdk-v1.md)。通常入口 `eng/engine.ps1 sdk build` で出力した最終SDKは `artifacts/instant-game-g5-sdk-20261020/EngineSdk-v3`。24profile／603payload、参照snapshot2,210file。manifest SHA256は `b24cba029d11f7f8890e409ec0507d4ab357c826d713a1f22bcae67ffd6843ab`、source fingerprintは `8c99d6000ee68e7ff3647769c51ba91c9ba65fb5fe39e034ad4c6d3c5d17a3ca`。出力後のSDKは編集していない。SDK内sourcesは出力時のsnapshotであり、この最終結果はcheckout側へ記録する。

生成器はschema23〜25のid／source／Content／Shader／公開assembly列、factory／serializer／migrationを検査する。共通factoryは`SceneGame.Create`。既存schema1〜22の生成経路を維持し、旧G4生成器との21template・185生成fileが全byte一致。不正な新descriptor18件はgame file0で拒否した。`generator-compat-v3/report.json`。

配布には新しいエンジンAPIや保存形式を追加せず、既存の15DLL閉包を通常入口でBuild／reuseした。前回の限定State runtime-v3に対しAssets／Scene／Rendering／Vulkanの4DLLが異なり、他11同byte。今回のCPU／GPU確認はSDKの実DLLを対象とする。v1〜v3のScene Window DLL30組は同byteであり、CPU151条件×2runtimeの実行結果はhash照合して再利用した。

モデルと原文ライセンスは各templateのContent5fileとして同梱し、生成ゲームから製品へCopy／Publishする。CesiumManは©2017 Cesium／CC BY4.0とロゴLegal Mark。FoxはPixelMannenのモデルCC0、tomkranisのRigging／AnimationとAsoboStudio／scurestのglTF変換はCC BY4.0。全て前回の未改変ファイルを使用し、manifestと製品のContent hashを照合した。起動時はAppContext.BaseDirectoryから読み、checkoutのassets pathを使わない。

## ソースなしの生成・Build・実行

消費側は `C:/Users/tiger/AppData/Local/Temp/lg5-f249aaa2`。SDKのmanifest対象binary payloadだけを`S/`へコピーし、src／sourcesを置かず、新規空`P/` cacheとoffline feedを使用した。`G/`がゲームC#、`B/`が両runtimeの製品。固定.NET hostとVisual Studio C++は外部工具として使用し、エンジンC#はCompileしていない。

`consumer-v3/report.json`へ全27command、ゲーム内だけのCompile列・ProjectReference0、SDK内11engine assemblyのruntime別解決先、game binding、実製品を記録した。NativeAOTはエンジンILとゲームの全体ILC／linkを実施する。

|Template|各runtime CPU条件|各runtime Present|主要動作|各renderer／Font回収|
|---|---:|---:|---|---|
|scene-skeletal|49|120|19Joint／57channel・2体独立、Pause／Seek／速度、保存再開と不正候補保持|1082/1082・1713/1713|
|scene-animation-mixer|49|150|24Joint／3Clip・Crossfade3／event11・footstep8、切替途中の復元|1290/1290・2509/2509|
|scene-animation-state|53|180|4状態／10遷移・単発3／cut1、待機Trigger・終了復帰・保存再開|1522/1522・4051/4051|

各runtime計151CPU条件・450Present、全6game Build／Publish成功、warning／error診断なし。全runでpresenter23/23・NT handle9/9とrenderer／Fontを全回収、通常最終画像readback／CPU画像転送0。CPU skinningのvertex uploadと診断PNGのreadbackは別。F10はWindow adapter／ActionMapへ送った実Window messageから検査し、人間の物理keyboard／mouseによる手操作認証とは区別する。

CPU binary6組・Window binary12組・event／遷移3組の計21組はruntime間で全byte一致。全450frameの時計／state／fade等のtrace列も一致した。Pose JSONとPose hash付きtraceにはpresentation float由来の差を残しており、同byteに書き換えていない。CPU全12比較の10組、Window全25比較の16組が同byte。PNG37組は18同byte／19不一致、今回は全画素の網羅比較は行っていない。`completion.json`に原本hashと比較結果を保存する。

## 近遠・移動と確認範囲

全3templateのNativeAOT実1920×1080を直接閲覧した。Skeletalは近80／移動88／遠96、Mixerは110／118／128、Stateは128／136／146frame。同じSDK／各game source・Scene・照明／色処理、外部Temporal Historyなし。右dragとDの移動をWindow入力へ接続する。

再生は継続するためCamera以外にも時刻差がある。Skeletal左は1.823→0.090→0.357秒、右は1.233→1.367→1.500秒。Mixer左Surveyは1.033→1.300→1.633秒、State左Idleは0.367→0.633→0.967秒。近景の左個体は頭から足まで確認し、遠景・移動でも大きなmesh破綻／欠落は観察しなかった。右個体は近景HUDで一部が隠れる。

単純な床と公式素材の機能例であり、自然な足の接地／接触影・Root Motion・写実品質の受理ではない。DashはRun Clipの単発再生で、物理移動や攻撃判定ではない。SDK接続自体で描画方式・draw量は増やしておらず、今回は新しいGPU性能測定や60FPS認証は行っていない。海の泡の画質未受理も継承する。

## 失敗の保持と起動

最初のconsumer-v1はClipの両runtime成功後、Mixerのキー切替・F5保存が到着せずBUSY_ACCEPTEDで停止した。v2は各frameの保留messageと実foreground確認を加え、Windowsがforeground取得を拒否する状態を検出して停止した。起動時focusだけで自動入力の到着を保証できないことが分かった。

最終v3はself-testに限り、対象Windowへのforeground取得中だけWin32入力threadを接続し、finallyで解除する。実foreground／focusが確認できなければ失敗する。通常playの入力取消やエンジン側のfocus判定は変更していない。hold移動も各frameで入力し直す。独立したCoreCLR Clip120／NativeAOT Mixer150の補助検証を経て、新しいソースなし／空cacheのconsumer-v3で全6gameをやり直した。古いSDK／消費環境・失敗画像を保持している。

補助NativeAOTの初回linkはtoolhost PATHにSystem32／where.exeがないため失敗し、既存Native経路と同じ固定工具PATHで修正した。失敗ログ／製品はfocus-probe-v2へ残す。SDKの検査条件や旧状態保持条件を緩めていない。

```powershell
pwsh -File eng/play-g5-sdk.ps1 -Game animation-state
pwsh -File eng/play-g5-sdk.ps1 -Game animation-mixer -Runtime NativeAOT
```

選択はskeletal／animation-mixer／animation-state。検証済み消費側製品を起動し、新しいrun出力を作る。F10終了。生成・BuildはSDKのnew-game.ps1／build-game.ps1を使い、前述Temp環境が削除された場合も最終SDKから再生成できる。

次はG6のNavigation／NPC等を既存実装と照合する。GPU Skinning、階層state／blend tree／additive／非zero割込み、Root Motion／物理結合、Web・全game checkpoint等は[49カテゴリ](instant-game-capability-roadmap.md)で継続する。
