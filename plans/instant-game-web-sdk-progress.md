# G7 Web SDK統合

2026-10-21。[Web Host](instant-game-web-host-progress.md)を通常binary SDKへ統合する。[公開契約](../spec/browser-host-sdk-v1.md)。新しい `browser-host`／schema32は同じclientをCoreCLR／NativeAOT／WASMへCompileし、Input／Audio・小さなWebGPU例を同梱する。

通常のSDK exportから新規製品を作り、参照sourceを持たない消費SDKへコピーした。Runtime別の空cache・独立gameで生成／Buildとcompiled検証、実ブラウザー確認に合格。成功・失敗原本は `artifacts/instant-game-web-sdk-20261021`、最終照合は [completion.json](../artifacts/instant-game-web-sdk-20261021/completion.json)。G7全体・49カテゴリは未完了。

## 配布と初回修正

通常入口から `EngineSdk-v1` を出力し、Sourceなしの `consumer-v1` でCoreCLR／NativeAOT各31条件を確認した。WASMではRestoreの `-r browser-wasm` だけではproject既定のRuntimeIdentifierがwin-x64に残り、条件付きLLVM packageがRestore graphへ入らなかった。publishで通常ILLinkへ進み、Libraryのentrypointを要求するIL1034になった。元のSDK・game・assets／lock・binlogとログを保持し、Restoreにも `-p:RuntimeIdentifier=browser-wasm` を明示する修正を加えた。

修正は新規 `EngineSdk-v2` へ通常入口から出力した。出力済みSDKを直接変更していない。次の `consumer-v2` はLLVM compileまで進んだが、CLI home下の長いEM_CACHEから標準Cライブラリを作る際、Windows上の相対path長でmusl sourceを開けず停止した。原本を保持し、検証wrapperのEM_CACHEを工具に近い `.cache/e7-<fresh-id>` へ移した。SDK本体は同じv2を使用し、新規 `consumer-v3` の3Runtimeすべてを空cacheから再確認した。

NuGet／HTTP／scratch／plugin／CLI homeをRuntime別に分け、最終WASMのEM_CACHEも存在しない新規pathから開始した。system headers・標準ライブラリを実生成し、cache内12個のarchiveとcompile／link logを記録した。固定.NET／MSVC／Node／Emscripten本体は外部工具として使用する。外部工具の未導入状態からのsetupは今回の空cache検証の対象ではない。

生成器は旧30template・270生成fileを全byte一致で維持し、新descriptorのid／sources／shader／serializer／content／factory／runtime／public projectsの不正8件をgame file0で拒否した。`generator-compat-v2/report.json` が修正SDKの生成器に対する結果。

## 最終SDKとSourceなし生成

`EngineSdk-v2` は31profile／689payload・603,321,711byte、参照source 2,262file。manifest SHA256は `fe99ef020e9407da3e8c08fe864a4afabb9b85d64d183cb665eb24353c177f07`。新profileだけにWASM用DLL pathを追加し、旧profileの生成結果は維持した。WASMビルドは配布props・固定LLVM package・SDKのJS adapterから `site/` とSDK pin付きpublication manifestを作る。

checkout外の `C:/Users/tiger/AppData/Local/Temp/wh7-5d4b50c8` にpayloadだけの `S/` を用意し、`src`／`sources` が存在しない状態で独立した3gameを生成・ビルドした。各gameのCompile対象は4file、engine ProjectReferenceは0、3engine DLL参照はすべてSDK内。Restore packageはCoreCLR4／NativeAOT9／WASM4、取得元は同梱feedのみ、packageFoldersも各runtime専用cache一つに一致。WASMのILCompilerTargetsPathが専用cache内のLLVM backendを指すことも確認した。[consumer-v3/report.json](../artifacts/instant-game-web-sdk-20261021/consumer-v3/report.json)。

|対象|実行結果|
|---|---|
|CoreCLR|生成・Build・compiled C# 31条件に合格|
|Windows NativeAOT|生成・Build・native exeの31条件に合格|
|LLVM WASM|生成・標準Cライブラリ再生成・compile／link・実WASM C ABIの31条件に合格|
|3Runtime照合|trace・40byte checkpoint・最終保存・8192byte PCMを含むJSON全byte一致|

一致した生JSONのSHA256は `a51e220e38ffc9ba7c5829c9659b0563758e6b9e8c5de574d509e464677e9bd5`。CoreCLR／NativeAOTのbrowser-host例は共通clientのCPU検証であり、次のWindows描画例と混同しない。

## Windows描画と実ブラウザー

同じSDK-v2の既存 `scene-host` も、別のSourceなし消費先 `C:/Users/tiger/AppData/Local/Temp/lh7-f416cd21` とruntime別空cacheから生成・Buildした。両runtime各180Present／138更新・最終126tick、実入力4回／score4・Pause／focus・file保存復元／失敗保持・近遠／mouse移動を確認。通常画像転送0、renderer1342/1342・presenter23/23・handle9/9・Font5369/5369を回収。PNG11組とstate／trace・Font集計15組が全byte一致。[windows-consumer-v1/report.json](../artifacts/instant-game-web-sdk-20261021/windows-consumer-v1/report.json)。

実ChromeではSourceなし消費先の `B/Wasm/site` を、消費SDKのpreview serverからlocalhost:8788へ出した。13条件に合格し、compiled31条件・順序入力／zero-step・catchup、blur／focus・Pause時計、localStorage保存復元・不正保存の保持を確認。近景・遠景・mouse回転／W移動のPNG3枚を実撮影し、3形状と床の構図・視点変化を目視確認した。Windowsの近景・mouse移動2枚も実画素で確認。機能・視点の確認であり、写実的な接触光の受理ではない。

trusted Spaceを2回入力し、1回目の状態を保存、2回目の後に復元して発射数3へ戻ることを確認。AudioContextはrunning／48kHz、17block・17,408frame中15,482sampleが非zero、GPU60draw・validation error0・通常readback0。終了・解放でAudioContext closed／予約0、GPU disposed・cleanup error0を確認した。`browser-v1/004-browser-selftest.json` と `005-browser-disposed.json` に保存し、その後は再起動して試遊可能に戻した。

## 起動と残務

```powershell
pwsh -File eng/play-web-host-sdk.ps1
```

検証済みSourceなしWASM製品を開く。画面click後、右dragで視点、WASDで移動、Q/Eで上下、Spaceで発射音とcount。近景／遠景・Pause・保存／復元・終了／再起動は画面buttonから操作する。

この工程でWeb用binary SDK・生成／Build／site出力の主要経路を確認した。描画はclient-ownedのWebGPU例。次は既存描画Host／全SceneのWeb接続とtemplate展開、Hot Reload／Light／LOD等を継続する。全owner checkpoint・Gamepad／複数touch・音の聴取／latency・全GPU allocation／安定60FPS・写実画質は未認証。
