# G7 ゲーム所有Cook／明示Reload

2026-10-21。通常binary SDKへゲーム所有の材質・照明・影・SceneのCookと明示Reloadを接続した。[公開契約](../spec/game-cook-reload-v1.md)。エンジンSourceを持たない利用者が、生成ゲームのSurfaceRecipe／SceneDemoを変更してCook／Buildし、新世代を実行中のWindows／Webへ採用できる。C#コード変更は実rebuild／restartと保存・camera復元を使う。watcher／任意C# methodの差し替え、全game checkpoint、全templateの移行は残す。

## 配布と起動

最終製品は `artifacts/instant-game-reload-20261021/EngineSdk-v2`。33profile／971payload、878,063,449byte、参照2274file。manifest SHA256は `4f6bffa1e31a8fd54a6921f3337c57032c97e6fed0e2e8c1658ade9f3ce7af1e`。通常 `eng/engine.ps1 sdk build` から出力し、既存SDKを上書きしていない。公開Plan／Sceneを読むCook host、固定Slangとarchive／notice、Shader雛形を配布する。gameは9所有C#・7engine DLL、engine ProjectReferenceは0。

```powershell
# 確認済みの新しいWASM製品を試遊
pwsh -File eng/play-game-reload.ps1
# Windowsのbase版でRを押すと変更世代を採用
pwsh -File eng/play-game-reload.ps1 -Runtime NativeAOT

# 配布先で生成／自動Cook／Build。RuntimeはCoreCLR／NativeAOT／Wasm
pwsh -File EngineSdk/new-game.ps1 -Template browser-surface -Name SurfaceGame
pwsh -File EngineSdk/build-game.ps1 -Project SurfaceGame -Runtime CoreCLR
# 描画だけ新しい世代へ。JSON入力には -AuthoringDirectory を使う
pwsh -File EngineSdk/cook-game.ps1 -Project SurfaceGame -OutputDirectory Render-v2
```

WasmのBuildには外部の固定Emscripten3.1.56を `-EmsdkRoot` へ指定する。WindowsはRMB＋WASD／QE、F10終了。Webは近遠・影／材質切替・描画更新・状態を保存して再起動を提供する。描画更新folderはloopback site内へ置いたCook世代のURL。最新試遊は `http://127.0.0.1:8791/`。

## Sourceなし・空cacheとコード変更

`consumer-v2/report.json` が原本、整理後の実行pathは `runtime-report.json`。外部Tempへmanifest payloadだけをコピーし、src／sourcesなし・Runtime別の3空NuGet／CLI cacheと空EM_CACHEから生成・Cook・Buildした。全RuntimeでHost31＋Scene12＝43条件、9Compile／7参照DLL／engine ProjectReference0。package数4／9／4は全てSDK local feed由来。Host JSONは保存40byte／PCM8192byteを含め3Runtime全byte一致。WASMのSceneは自身のhashを検査し、CoreCLRとの数値差0、0／-0表現差を区別する。

さらに各gameのC#を変更して3製品を再Build。normal強度・発光、光色・shadow bias、箱色・capsule位置とCodeVersionを変更し、別Cook世代と実製品が生成された。CoreCLR／NativeAOTの別process、実LLVM WASMの2moduleで、同じ40byte checkpoint・tick3／shots1・eye(7,5,9)／yaw／pitchを復元した。WASMの無効camera入力も旧値を保持した。code変更をmethod hot swapと呼ばない。

## Windowsと失敗保持

`windows-v2/report.json`。CoreCLR／NativeAOTそれぞれbase版の180Presentと新しいexe／DLLへ再起動した180Present、合計720Present。各base runで更新2回、破損receipt・GPU準備中の不正camera・接続失敗の3拒否を通し、旧世代を保持して次frameを表示した。保存tick180→新製品360、保存したcamera uniformを再起動後の実captureと同byte照合した。近遠と16frameのInputActionMap mouse／key移動を含む。物理deviceによるマウス操作の認証とは分ける。

両Runtimeそれぞれrenderer1234/1234、presenter115/115、NT handle45/45を回収した。通常Presentの画像readback／CPU画像転送0。PNG・shadow depthは明示診断。各GPU producer180標本、先頭10を除くreload区間のGPU span中央値Core1.341920／Native1.346336ms。各Rendererの最大観測native allocationは223,102,784byte。複数owner合計・CPU wall／Present／compositor／driver全VRAMは別であり、全frame／安定60FPSは未認証。

## 実Chrome

`browser-v2/007-browser-selftest.json` は近遠／mouse移動・入力一度消費／focus／pause・保存／音声・実shadow・材質／Object ID／GPU測定等21条件に合格。`012-browser-reload.json` は変更画素・checkpoint／camera保持、破損拒否、2048²影の有効Cook世代の容量拒否、不正WGSLの実GPU準備拒否、旧版継続と退役回収、容量上限維持の8条件に合格。採用直後・破損拒否後・WGSL拒否後の3PNGは全byte同一。

表示1825×879から2世代同時所有に必要な寸法を計算し、実描画1480×712、更新時の論理GPU peak248,680,560byteで既存268,435,456byte以内。単一ownerだけの見積もりで容量を緩めていない。通常画像readback0と数値guardの小さなreceipt、明示PNG／ID／shadow診断を区別する。

別BuildのWASMへ同じloopback serverの配信先を切り替え、UIの「状態を保存して再起動」で実コードを更新した。旧側の `browser-restart-v2/001-browser-restart.json` はtrusted Space2回、保存3→追加4→復元3を経たshots3／tick2240／eye(16,10,24)／yaw／pitch、旧GPU0／音声closedを記録。新側 `008-browser-selftest.json` のrestartRestoredが全値一致し、新製品の21条件も合格した。`009-browser-disposed.json` はGPU resources0／logical bytes0、audio closed、cleanup errors0。再起動後製品のGPU queryは4warmup＋12標本、stage sum中央値0.458752ms／p95 0.524288ms。Nativeとの解像度／計測範囲が異なるため性能比較には使わない。

## 互換・修正・整理

`generator-compat/report.json` の旧32template294file同byte、不正descriptor8件拒否を維持。最終generatorの同byte SHAで結果を結合した。`cook-rejection-v2/report.json` では不正Planが世代を公開せず、旧receiptを同byte保持する。`completion.json` は最終SDK・3Runtime・Windows・実Chrome・34直接入力のhashを結合する。

初期の同一windowへの2Swapchain接続失敗を、候補の非表示GPU検査→直列接続→失敗時の旧Renderer再接続へ修正した。Webの2世代合計容量超過は、初回二重準備を撤去し、初期描画寸法の算出と候補の準備前容量拒否へ修正した。上限は維持する。失敗ログ・初期DPV／Planと容量拒否記録はfailures/に保持した。

整理では最新SDK・Source・実行S/G/B・最終PNG／JSON／NDJSONを保持し、旧SDK／重複製品／private cacheを削除。元の2Tempを含む論理削除は9,382,389,050byte／36,426file。共有の必要なNuGet・固定工具・Emscriptenは維持する。物理空き容量の変化とは区別する。

次はLight／LODの共通Scene API・Web接続。watcher／一般再Import、C# EnC、一般透明・cascade／motion・全template、完全game保存、近景の細かな帯状濃淡・写実品質と49カテゴリは継続する。
