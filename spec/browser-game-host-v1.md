# 共通Game HostのBrowser adapter v1

Windowsと同じ `Engine.Gameplay.GameHost` へBrowserの整数時刻・入力・surfaceを渡す。公開型は `Engine.Gameplay.Browser.Runtime` の `BrowserGameHost`、`BrowserHostPacket`、`BrowserHostControl`、`BrowserHostPointer`。既存の描画proposal／commitを持つ `BrowserRenderHost` は別契約として維持する。

## 時計・所有と入力

`BrowserGameHost(client, bindings)` は成功時にclientを所有する。時計は1,000,000Hz、64Hz更新・最大8catchup、pending 64frame／4096pointer。時刻は0以上・単調増加・JSのexact integer上限9,007,199,254,740,991以下。DOM側は `floor(performance.now()*1000)` を渡す。`requestAnimationFrame` は観測と表示の契機であり、JSでsimulationのtickを進めない。

一つのsurface、各InputSourceにつき一つの集約deviceを扱う。Action名は任意の既存bindingへ結線できる。packetのControlはenum Source／Control名／int Value、Pointerは単調Sequence／Source／Id／Kind／float X・Y／Button。enumは既存Gameplayの数値。位置はCSS pixelからdrawing surface pixelへ変換する。Control最大1024・Pointer最大4096。未binding Controlは既存ActionMapと同じく無視する。

packet全体の時刻・surface・個数・enum・数値・範囲・pending容量を、ActionMapやHostを変更する前に検査する。後半の不正sampleによって前半の押下が残らない。64pendingが満杯でも停止packetで破棄できる。callback失敗はHostをfaultにし、clientの整合性を復元してから `Reset(timestamp,tick)` を呼ぶ。Resetは入力・wall debt・faultを破棄し、clientのdomain保存は変更しない。owner threadとDisposeは既存Hostに従う。

`Active=false`、`Paused=true`、0×0surfaceは停止。片方だけ0のsurfaceは拒否する。入力保持と壁時計を破棄し、復帰はrebaseする。0surfaceはPresentもしない。`ReadPacket` はJson source generationを使用し、必須field・未知field・nullを検査する。C ABI入口ではstrict UTF-8最大1MiBとする。

## JavaScript adapter

`eng/webgpu-sdk/game-host.mjs` の `BrowserHostInput` はDOM key／pointerの順序を保持し、repeatを無視する。blur／hidden／pointercancel／capture喪失でheldとpointerを取消す。queue超過時も取消してboundedに戻す。最小例ではkeyboard、mouse、単一touchのFireを接続する。複数Gamepad／複数touchの独立device管理は未実装。

Page側はblur／hiddenを受けた時点でinactive packetを送り、backgroundでrAFが止まっても以前の入力・時間を持ち越さない。canvasからbuttonへfocusが移る場合も同じ。Pauseはpacketで明示する。入力がない0step frameもHostへ渡す。固定更新はInputsを最初の成功stepで一度だけ受け取り、後続stepはheld値だけを使う。

`WasmGameHost` は例のC ABIへの所有wrapper。`host_init`／`host_advance`／`host_state`／`host_save`／`host_restore_at`／`host_audio`／`host_view`／`host_dispose` を使用する。initは二重起動を拒否。文字列は次の文字列exportまで、PCMは次のmixまで有効。JSはawait・次のexport前にコピーする。`host_alloc` の確保bufferだけを `host_free` へ返す。self-test専用 `host_verify` の結果bufferも呼出側が解放する。例以外のclientは同じ公開adapterを使い、独自の境界・描画・保存を実装できる。

## Audioと描画の境界

`BrowserHostAudio` は既存C# `AudioMixer` のPCM16 stereoをコピーし、Web AudioのBufferSourceへ渡す。48kHz、1024frame／block、最大4blockの補充で約85ms以内のqueueを保つ。user gestureでAudioContextをresumeし、停止時は予約sourceをstop／disconnect、復帰時はdevice時刻をrebaseする。DisposeはAudioContextもcloseする。device clockはsimulationを進めない。offline PCM一致と実AudioContextのrunning／nonzero PCMを区別し、人の聴取・device latencyは認証しない。

`examples/BrowserHostStarter` の同一clientをCoreCLR／Windows NativeAOT／NativeAOT-LLVM WASMへCompileする。例の描画はclient-ownedの小さなWebGPU adapterで、Box／Sphere／Capsuleと床・cameraを表示する。CPU画像生成や通常frameのGPU readbackはない。診断PNGだけ明示的にcanvasをcaptureする。既存Sceneの全機能・材質・Physics・GLBや既存render-authoring executorのWeb移植を完了した意味ではない。shader／pipeline・device喪失等の失敗と通常終了の両方で、入力listener・observer・Audio・Host・GPU資源を順に解放する。

例の `WEBHOST1` はtick／PositionRaw／Shots／PointerDownsと64bit検査値、40byte。先に全検査してHost Resetと状態交換を行う。camera／UI／wall clock／音声voice cursorを保存する形式ではない。localStorageの失敗や不正saveは現在のsimulationを保持する。一般gameの全owner checkpointやstorage quota対策は別工程。

## Build・公開

`eng/build-browser-host.ps1 -Runtime CoreCLR|NativeAOT|Wasm -OutputDirectory <new>` を使う。Wasmは `-EmsdkRoot` に固定3.1.56を渡す。固定.NET10.0.403、LLVM10.0.0-rc.1.26357.1とlockを使用する。通常はlocked restore、意図した依存変更時だけ `-UpdateLocks`。既存配布SDKのCore／Gameplay DLLを使い、変更したBrowser.Runtime一つをCompileする。例のgameは3DLL参照・engine ProjectReferenceなし。通常Windows SDKへのWeb profile追加・独立したWeb SDK配布は次工程。

`eng/publish-browser-host.ps1` は実WASM製品とJS／HTMLを新しいsiteへコピーし、hash manifestを作る。`eng/play-browser-host.ps1` は127.0.0.1だけにpreviewを起動する。`/evidence` は同origin・12MiB以下・限定labelの診断JSON／PNGを、新規採番して受け取る検証専用sink。一般の外部公開用serverではない。外部の秘密情報や認証は使わない。
