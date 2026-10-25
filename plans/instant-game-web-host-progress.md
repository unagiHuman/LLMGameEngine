# G7 Web Game Host／WASM・Input・Audio

2026-10-21。前段階の共通HostをBrowserへ接続し、同じclientをCoreCLR／Windows NativeAOT／NativeAOT-LLVM WASMで実行した。[公開契約](../spec/browser-game-host-v1.md)。G7全体・49カテゴリの完了ではない。

## 整理

ユーザーの整理依頼に従い、`.cache`／`src`／`tests`／`examples`内の再生成できるMSBuild objだけを削除した。96directory・3,391file・論理2,210,473,613byte（約2.21GB）。削除前に絶対pathとworkspace内への包含・reparse不在を検査。source／bin・起動製品／SDK／worktree／固定工具・NuGet／PNG・save・trace・log・binlogを保持した。`artifacts/maintenance-20261021/cleanup-plan.json`／`cleanup-result.json` が全対象記録。初回集計のPowerShell OrderedDictionaryのMeasure-Object誤集計は、保存済み個別entryから訂正した。削除自体の対象と結果は変更していない。NTFS圧縮を含むため、記載byteは空き容量増分ではない。

## 実装と製品

`BrowserGameHost` と型付きpacketを `Engine.Gameplay.Browser.Runtime` へ追加した。既存GameHostの整数時計を1MHz／64Hz／catchup8で使い、順序入力保留・一度消費、全packetの事前検査、Pause／focus／0surfaceと明示復旧を結線した。任意Action binding、一surface・source別一集約device。旧描画proposal Hostの契約は変更していない。

JSの `BrowserHostInput` はkeyboard／mouse／単一touch、CSS→surface座標、取消とbounded queueを担当する。`BrowserHostAudio` は既存MixerのPCM16をgestureで開いたWeb Audioへ渡し、停止時に予約音を破棄する。サンプルclientのlogic・40byte checkpoint・PCMは3runtimeで共通。描画は専用の小さなWebGPU adapterであり、Scene Windowの全APIをWeb移植した製品とは区別する。

最終製品は `artifacts/instant-game-web-host-20261021/{core-v3,native-v3,wasm-v3}`、公開siteは `site-v6`。3個のengine DLL参照のgameでengine ProjectReference0。Core／GameplayはG7 SDK-v1のDLLを再利用し、Browser.Runtime一つを各閉包で限定Buildした。AOT互換解析を有効にし、最終Wasm／Nativeはlocked restore。Coreは変更したhost専用lockを確定してBuildした。すべて警告0／error0。SDK-v1自体とそのsources snapshotは変更していない。

固定Emscripten3.1.56を既存 `artifacts/worktrees/webgpu/.tools/emsdk` から利用した。LLVM packageは同worktreeのoffline NuGet feedから現在のcacheへRestore。工具の生成cache以外に同worktreeのsourceは変更していない。出力ごとに新規dirを使用し、以前の製品は保持した。

## 検証

各runtimeの同一C# clientで31条件。0stepの入力保留、複数stepのedge／pointer一度消費、held移動、不正packet後半・逆時計・pointer逆順・surface拒否の状態保持、focus／Pause／0surfaceと復帰、catchup cap、保存再開・不正保持、callback失敗・明示復旧、pending満杯と取消、Disposeを確認した。生成したtrace／checkpoint／final保存／8,192byte PCMを含むverification JSONが3runtimeで全byte一致した。WASMは実LLVMのJS＋wasmをNodeで実行し、C ABIのinit／Advance／save／restore／失敗保持／PCM／Disposeも検証した。

`adapters-v1`でDOM／Audioのmock境界13条件。repeat無視・順序・座標・blur・2種overflow・listener解除、gesture前の音声停止・bounded scheduling・二重mix防止・suspended中の取消・復帰・一度だけのcloseを確認した。実ブラウザーの確認とは分けている。

Chromeの実WASM／WebGPU／AudioContextでも13条件を実行した。合成DOMによる0step入力・catchup、pointer順序、blur／Pauseの停止復帰、localStorageの書込→読込→復元・不正保持、近景／遠景、右mouse回転とW移動、実running AudioContextへのnonzero PCM、GPU validation error0を確認。PNG3枚をnative surfaceで保存し、近遠・移動の構図を実画像で目視した。さらにブラウザー操作APIからtrusted Space入力2回とcanvas clickを与え、発射増加と保存button／復元buttonを確認した。マウス移動の再現は合成DOMであり、人のphysical device操作を認証したものではない。

通常frameはGPU readback0・CPU画像転送0。明示PNG3枚だけを診断captureした。終了時はlistener／observer、Mixer voice／Host、予約Audio source・AudioContext、GPU buffer／depth texture／context／deviceの解放経路を通す。異常終了でも同じ処理を使う。既存Windows rendererの全allocation counterを今回Webで計測した意味ではない。

## 修正と残務

最初のNode比較helperのWindows絶対path importをfile URLへ修正した。サンドボックス内のpreviewはWindows Chromeから到達できず、作成したserverだけを通常権限の127.0.0.1で起動し直した。元の製品と検証記録を保持した。AudioContextがsuspendedでもinactive時に予約sourceをstopするようfixture検証で補強し、異常時の解放も共通化した。

起動は `pwsh -File eng/play-browser-host.ps1`、http://127.0.0.1:8787/ 。既存Source不要のWindows Host SDKは引き続き `eng/play-host-sdk.ps1`。

次はWeb Hostの配布SDK・生成／公開経路と既存描画Host／Sceneとの接続を進める。全templateの共通Host移行、全owner保存、Gamepad・複数touch、AudioWorklet／streaming・fade／3D音、Hot Reload、Light／LOD等と49カテゴリを継続する。人の音声聴取・device latency、全GPU frame／60FPS、自然な材質・接触光と海の参考品質は未認証。

最終証拠は "completion.json"、Chromeは "browser-v5"。停止したrAFを待たずに復元／Camera切替を表示する処理と、終了診断stateの最新化を補強した。旧site・PNG・保存・結果も保持した。
