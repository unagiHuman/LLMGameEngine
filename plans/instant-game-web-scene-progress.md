# G7 既存Scene描画のWeb接続

2026-10-21。[Web SDK](instant-game-web-sdk-progress.md)に続き、既存Scene Graph／Primitive／RenderSceneBuilderと共通WebGPU Forward描画を接続した。[公開契約](../spec/browser-scene-sdk-v1.md)。最終SDK-v6／consumer-v3／Windows-v3／browser-v3はすべて合格。[completion.json](../artifacts/instant-game-web-scene-20261021/completion.json)にSDK pin・製品・入力source hashと結果をまとめた。G7全体・49カテゴリは未完了。

## 容量整理

終了済みG7検証のruntime別NuGet・HTTP／CLI cache、gameのbin／obj、旧SDK-v1、旧検証artifact内objと複製checkoutのcacheを削除した。最新SDK・起動製品・ソース・短い結果と必要な失敗証拠は保持した。各対象の絶対path・workspaceまたは明示Temp境界・reparse不在を検査。`artifacts/maintenance-web-scene-20261021/{cleanup-result,secondary-cleanup-result}.json` が削除記録。対象論理容量は約11.73GiB。NTFSの圧縮／共有と他processの空き容量変動があるため、これを物理回復量と同一視しない。

完了後は、この工程の候補SDK-v1〜v5・未編集を確認した旧consumer-v1／v2、最終consumer-v3のP／H・bin／objとEM_CACHEも削除した。追加約9.44GiB、合計22,726,086,440byte（約21.17GiB）の対象を整理。完了時のC:空きは95,311,777,792byte（約88.77GiB）。使用中のプレビューlog2件は保持した。`final-cleanup-result.json`／`summary.json` に記録し、最新SDK-v6とSourceなしのS／G／3Runtime製品B、短い成功／失敗結果・raw JSON・PNGを残した。

## 実装と途中検証

`RenderWebScene` と共通 `WebGpuForwardHost` を追加。browser-scene／schema33はC#8file・7公開DLLを使い、同じ4mesh／4material／4instanceとScene Graphの子Object移動・近遠／自由Cameraを両backendへ渡す。前回の専用mesh／WGSL描画例は使わず、既存Cook済みForward／HDR／Tone／PresentとScene resource ownerを再利用した。Cook済みshaderの再利用元とhashをassetsのreceiptへ保存した。

限定Compileは警告0／error0。Host31条件＋Scene8条件に合格。Scene Bindingのstate hash、明示WebGPU実行profile、Windows描画API／診断captureを整合させた。材質roughnessはFrame値なので更新可能であり、static resource変更拒否の検査はmesh置換を使う。

最初のSDK出力はsandbox内の依存復元で診断なしに停止した。固定工具とcache環境を明示した通常権限の出力はBuildへ進んだが、作業中のsource更新を検知して停止した。生成器のschema分岐のCompileエラーも修正した。短い失敗ログは保持し、再生成できる候補SDKとcacheは最終確認後に削除した。

## 最終SDKと空cache検証

通常入口 `eng/engine.ps1 sdk build` から `EngineSdk-v6` を出力。32profile／793payload・641,530,900byte、参照source 2,267file。manifest SHA256は `31fe5af2dc85abd2074460811e3ebd15195a83615be52d6170c53cab9e7fcdf8`。出力済みSDKを直接修正していない。

最終消費先はcheckout外の `C:/Users/tiger/AppData/Local/Temp/ws7-d8f0708c`。payloadだけの `S/` に `src`／`sources` がない状態で、3個の `SharedSceneGame` を独立生成した。Compileはゲーム側8C#、engine ProjectReferenceは0、7engine DLL参照はすべてSDK内。runtime別の空NuGet／HTTP／scratch／plugin／CLI home、WASMは新規EM_CACHEも使用。Restoreは同梱feedのみでCoreCLR4／NativeAOT9／WASM4package、packageFoldersも各一つ。WASMはprivate cacheのLLVM backendを使用し、system headersと12個の標準library archiveを実生成してcompile／linkした。固定.NET／MSVC／Node／Emscripten本体は外部工具として使用し、未導入OSからのsetupとは区別する。

|対象|結果|
|---|---|
|CoreCLR|Sourceなし生成／Build・共通Host31＋Scene8条件passed、実Window180Present|
|Windows NativeAOT|別空cacheから生成／Build・native exeで31＋8条件passed、実Window180Present|
|LLVM WASM|別空cache／空EM_CACHEから生成・compile／link、実WASMの31＋8条件passed|
|実Chrome|生成した最終 `B/Wasm/site` をSDKのpreviewから開き、GPU／入力／保存／音声・近遠／視点移動／ObjectIdの17条件passed|

共通Hostのtrace・40byte checkpoint・最終保存・8192byte PCMを含む生JSONは3runtimeで全byte一致し、SHA256は `a51e220e38ffc9ba7c5829c9659b0563758e6b9e8c5de574d509e464677e9bd5`。Sceneのmesh／texture／材質・Camera／Worldも数値差0。WASMだけ法線行列の0／-0に表記差があり、比較80経路で符号付きzeroの差を記録したため、生Scene JSONとそのhashは同byteとは認定しない。各packet自身のhashは検査済み。原本と `consumer-v3/scene-comparison.json` を保持した。

旧31template・280生成fileは全byte一致、新descriptorの不正8件はgame file0で拒否。最終SDK自身の生成器による `generator-compat-v3/report.json` を採用した。

## 実描画と修正

Windowsは両runtime各180Present、Camera18姿勢・移動16frame。近景／遠景／mouse移動／最終のPNG4組とScene JSON4組が全byte一致。通常画像readback／CPU画像転送0、renderer109/109・presenter23/23・NT handle9/9を回収した。入力の自動確認はInputActionMapへの決定的mouse／keyboard sampleであり、人のphysical device操作とは区別する。

最初のWindows PNGはWindowの1280×720を、1920×1080の診断画像へ誤って適用し、縞・反復のある不備画像になった。診断observationの寸法を使うよう修正し、PNG encoderにもRGBA byte長の一致検査を追加した。旧画像を不採用の証拠として残し、最終v3のnative PNGで近遠・移動を再確認した。

コード照合でObjectIdのfloat領域placeholderをそのままGPUへ送っていた点を発見し、既存ABIどおりuint bitsで上書きした。NodeのABI検査で1／4／0x80000001／0xffffffffと他float値保持・不正値拒否を確認。最終Chromeでも明示ID面readback1回で4Objectの実pixelを確認した。通常readback0とこの診断1回を混同しない。

Chromeは合成DOM入力による近遠／右mouse回転・W移動の実PNG3枚をnative surfaceで撮影。trusted Space2回とcanvas clickを別途与え、保存後の発射4→復元3を確認。AudioContext running／nonzero C# PCM、GPU validation error0。終了時はGPU owner資源／論理byteとも0、AudioContext closed／予約0、cleanup error0を確認した。`browser-v3/004-browser-selftest.json`／`005-browser-disposed.json` が最終結果。

実画像の目視は `visual-review.json`。4形状・材質と近遠の縮尺、Camera移動による構図変化を確認した。Windows native診断1920×1080とブラウザーsurfaceはaspect・既定clearが異なり、時刻も違うため、Webとのpixel一致比較ではない。箱の上下動は作者tickによるもので、影は無効。写実的な接触光・安定60FPSの受理ではない。

## 起動と残務

```powershell
pwsh -File eng/play-web-scene.ps1
pwsh -File eng/play-web-scene.ps1 -Runtime CoreCLR
pwsh -File eng/play-web-scene.ps1 -Runtime NativeAOT
```

Webの既定はlocalhost:8789。画面click後、右dragで視点、WASD／QEで移動、Spaceで発射音。近景／遠景、Pause、保存／復元、終了／再起動を操作できる。

今回はopaque default PBR、静的resourceと動的Camera／Object変換の共通接続。全Scene gameplay template、custom Material plan・影／motion・skinning、独立sampler、全owner checkpoint、Hot Reload／Light／LOD等は継続する。音の聴取／latency・全GPU allocation／全frame性能と参考海景の品質は未認証。
