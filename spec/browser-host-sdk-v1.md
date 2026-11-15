# G7 Browser Hostのbinary SDK

`browser-host`／template schema32／`browser-host-v1` を通常SDKへ追加する。同じ4game sourceと3web sourceを生成し、CoreCLR／Windows NativeAOT／NativeAOT-LLVM WASMへビルドする。公開APIはCore／Gameplay／Gameplay.Browser.Runtimeの3assembly。描画はclient-ownedのWebGPU例であり、既存Scene全APIのWeb移植とは区別する。[Host契約](browser-game-host-v1.md)。

## 配布境界

通常の `eng/engine.ps1 sdk build` がWindowsの既存familyに加え `lib/browser-host/{coreclr,nativeaot,wasm}` を準備する。Core／Gameplayの配布ILを再利用し、Browser.Runtimeだけを限定Compileする。3Runtimeへ同じportable ILを配り、NativeAOT／WASMはgame＋engineの全体ILC／linkを行う。

manifestのglobal win-x64基準と既存profileを保ち、Browser Host profileだけに `binariesPathWasm` を加える。3つのpathすべてに公開DLLが必要。WASMを別profileへ追加するmanifestは拒否する。新しいprofile専用propsでのみbrowser-wasmを許可し、既存profileのTarget制限は維持する。旧SDK／生成gameを上書き・自動更新しない。

固定 .NET10.0.403／net10.0、Windows側runtime10.0.14、LLVM10.0.0-rc.1.26357.1を同梱local NuGet feedで固定する。MSVC、Node、Emscripten3.1.56は外部工具。消費wrapperはdownloadしない。engine source snapshot `sources` は参照用であり、削除しても生成・ビルドは同じDLL契約による。gameはengine ProjectReferenceを持たない。生成した `Directory.Build.props/targets` で上位checkoutの設定も遮断する。

## 生成とビルド

```powershell
pwsh -File ./EngineSdk/new-game.ps1 -Template browser-host -Name MyGame
pwsh -File ./EngineSdk/build-game.ps1 -Project ./MyGame -Runtime CoreCLR
pwsh -File ./EngineSdk/build-game.ps1 -Project ./MyGame -Runtime NativeAOT
pwsh -File ./EngineSdk/build-game.ps1 -Project ./MyGame -Runtime Wasm -EmsdkRoot <fixed-emsdk>
```

各出力は新規dir。Runtimeごとに `packages.binary-{coreclr,nativeaot,wasm}.lock.json` を作り、存在すればlocked restoreを使う。生成NuGet.ConfigはSDK feedだけを使う。WasmはPublishAot=falseと固定LLVM packageを使用し、Windows用PublishAot=trueとの併用を拒否する。WASMの結果には `site/` を同時生成する。

CoreCLR／NativeAOTの例は新しいverification JSON pathを一つ受け取る。WASMはSDK内 `tools/browser-host/verify-game.cjs <product> MyGame <CoreCLR result> <new-output>` で実行し、compiled C#の結果をbyte比較できる。`tools/browser-host/preview.cjs <site> <new-evidence> 8787` で実ブラウザーへ出す。previewはlocalhost・限定診断sinkであり、外部公開用のserverではない。

SDKの入力／音声JSは `web/browser-host/game-host.mjs`。game側web sourceから直接複製せず、公開時にSDK payloadからコピーする。出版manifestはgame名・固定SDK manifest hashと各site fileのhashを持つ。公開fileにはengine sourceもcompiler packageも含めない。

## 受入と範囲

Sourceを置かないcheckout外の消費先、Runtime別の空NuGet／HTTP／CLI cacheで3gameを独立生成・ビルドする。解決packageの取得元と単一cache、Compile／engine参照、SDK pinを照合する。共通31条件・state／checkpoint／PCM、実ブラウザーの13条件とtrusted入力・保存復元・near/far／mouse移動・音声／終了を別々に記録する。生成器の旧30template互換と新descriptorの拒否も確認する。

既存描画Host／全Scene接続、全template移行、Gamepad／複数touch、全owner checkpoint、音の聴取／latency、全GPU allocation／60FPS、Hot Reload／Light／LOD等は今回の配布統合から自動認証しない。
