# Lantern Trail：レビュー境界からWindows／Web配布へ（2026-10-17）

依頼順は、PR #6の入力・通信修正と統合、ソース不要のWindows CoreCLR配布、同じゲームのWeb実行、固定Captureによる影の調整。元のrootの未コミット611entryを保持し、独立worktreeで実装する。

## 入力・通信の追補

保持キーは集合のまま、押下／focusを受信順のイベント列に分離。KeyUp後の再押下を残し、held集合とrepeat-bitで自動リピートを抑制する。focusの最終状態も送信し、非アクティブ中の操作・JSON resumeで再開しない。Inspectは`playbackState/pauseReason/appearanceRevision/connectionState`を返し、appearance Pendingとpreview停止を区別する。

処理中はGPU操作を所有threadに残し、別の通信workerが期限付きleaseを更新する。通常無通信30秒は維持し、preparing／capture／drawingには1秒ごとの更新と10秒lease、同じ操作に5分の絶対上限を設ける。終端処理はworkerを停止してclose／退役Fence／子process終了を確認する。JSON不正、EOF、timeout、Release契約違反を切断へ統一し、Consumer終了確認より先に共有producerを破棄しない。

検証入口は`eng/lantern-trail.ps1 -Action Boundaries`。同じ受信単位の2→Enter、Space×2、Space→focus喪失、repeat、同じ見た目のPreviewを確認する。実35秒の準備待ちでは旧画素とSave・接続を保持。ハンドル採用後終了、不正JSON、Release欠落、返信欠落ではproducerの回収順を検査する。強制終了したconsumerのNative破棄receiptは捏造せず、OSによるprocess終了とproducerのNative回収を記録する。Producerだけを終了させる別検査ではConsumerが自律終了し、21／21 Native・NT9／9回収を確認した。

証拠rootは`C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/lantern-trail-delivery-20261017/`。最終`boundaries-final/run/boundary-report.json`は15条件passed、同じ製品の`normal-run/gpu-report.json`で旧22条件も確認する。Producer終了検査は`peer-exit.json`。元Showcase互換は`showcase-native-final/`のNativeAOT Publish／実4Present／回収。工具のJunctionは既存の厳密なNative Shaderガードに拒否されたため、固定Slangを私有工具dirへ同byteで物理配置した。ガードを緩和せず、失敗runも保持した。Windows配布／Web／影の進捗と最終検証は工程の完了時に追記する。

## ソース不要のWindows配布

`eng/publish-lantern-trail.ps1`でCoreCLR自己完結版を生成した。初回nullable境界と出力境界の失敗を保持し、`artifacts/lantern-trail/windows-v2/player/`が動作確認済み。205file／90,001,866byte、runtimeと昼夜のCook closureを含む。Game/Scene/Lookの作品3fileは変更していない。

移動先は証拠rootの`windows-isolation-v1/moved-player/`。同じ作業ツリーのsrc/assets/eng/.cache/.toolsを隠し、配置先だけを一時的に書込禁止にして、SDKなしPATH・存在しないDOTNET_ROOT／NuGet・空のcwdで実行した。8条件passed、入力からクリア・Save/Restore・昼夜／Revert・1080p Capture、通常208frameの画像転送0／Cook0、全資源回収を確認。配置ファイル全hashは実行前後で不変、データは別directoryだけへ保存した。別OS／別GPUでの認証ではない。所有するSourceとACLはfinallyで復元済み。

契約・通常プレイ・生成は[Windows Player](../spec/lantern-trail-player-v1.md)。ビルド時manifestへSourceと実DLL／描画payloadを固定し、通常プレイはSource走査と制作Sessionを呼ばない。制作モードは明示CLIに残す。F5／F9、JSON save／loadで保存先を分離する。

## 統合と最終製品

PR #5を先にmerge（`8a337c9`）、#6をmainへretargetして差分を確認し、追補`2b780d1`を含めmerge（`ca4c51f`）した。以降の作業は`codex/lantern-trail-delivery`。元rootのHEAD `6a2284f`、index hash、611entryのstatusが開始時と一致することを別途確認している。作品の`TrailGame/TrailScene/TrailLook`は変更していない。

最終Windowsは作業checkoutの`artifacts/lantern-trail/windows-release/player/`、205file／90,015,113byte。manifest SHA256は`dbed2bb4360a87230289d967de83196c400173a5f4283002f347888ae749e880`。証拠rootの`windows-isolation-release/`で、移動・source/cache/tools退避・配置先書込禁止の条件を再確認した。8条件passed／通常208frame／Cook0／画素転送0／全回収。直前版の実時間入力は`player-input-final.json`（Window key message→移動、JSON停止／再開、通常close）で確認。物理keyboardや長時間の安定60FPSは認証していない。最後の変更はHDR微分の実行位置とその固定hashだけで、入力hostは同一。

`windows-v3`の検証用namespace不足、`windows-v4`の旧Forward source hash拒否、`windows-v5`のPATH内git不在を保持した。旧Forwardは元byteへ戻し、修正をopt-in HDRへ限定。gitは配布生成の必須条件から外し、利用可能な時だけrevisionを記録する。各失敗を成功製品として配布しない。

## 同じゲームのWeb実行

`eng/publish-lantern-trail-web.ps1`が既存固定LLVM／Emscripten・共通WebGPU Cook／Rendererを使う。別ゲーム／別SDKは作らず、同じ作品3fileとLogic WorldをNative WASMにCompile。初期63instanceは共通Sceneの32件上限を維持して2pageへ分割し、明示`drawPages`だけ最大4pageへ対応した。通常APIの上限、Camera一致、全体でのObject ID一意、停止中・破棄後の所有権を保持する。

最終は`artifacts/lantern-trail/web-release2/site/`。51file／3,352,557byte、manifest自身のbyteは集計外。Source hashは`5bdf49e95e31676b6ac4475ca56d20a0cd6439feea41dbc0c98e71b9cbe623e0`。同版のCompile入力・Shader・scriptをSource manifest、実JS／WASM／WGSL等をdistribution manifestへ固定する。PDB／C#／Compilerはsiteへ含めない。移動済みコピーを`http://127.0.0.1:8108/trail/`から配信して実Chrome（nvidia/lovelace）で確認した。外部HTTPS、別Browser／モバイルは未実施。

Nodeで実Native WASMを動かし、CoreCLRと同じ206入力の最終状態とSaveが完全一致。不正入力／不正Saveは旧状態を保持した。Browserは18条件passed：回収・閉門の通行制限・開門・クリア・Save一致／復元、32件の通常上限、5page・重複ID・異なるCameraの拒否、GPU error0、7基本WGSL module validation。通常画素読み戻し0（数値guard receiptは別）。Canvasは実1540×866。操作後の終了でownedResources／logicalGpuBytesとも0。Enter採用・Space停止、昼夜と実Camera近景の操作も確認した。

証拠は`web-release2/nativeaot-wasm.json`、`browser-report.json`、`browser-ui-state.json`、`browser-disposed.json`、`browser-clear.jpg`と`browser-night-close-confirmed.jpg`。`browser-night-close.jpg`は反映前の画面を取得したため近景・夜の証拠には使わない。

WebのShadow／Bloom／FXAAは未対応のため、元Planの拒否診断と、作者が明示したSurface・tint・Toneの代替Planを保存し、画面にも差を示す。Windowsと同じ見た目ではない。契約・生成・操作は[Web配布](../spec/lantern-trail-web-v1.md)。汎用の任意ゲーム／任意描画機能の自動移植は主張しない。

`web-v1`のFXAA拒否と`web-release`のWGSL derivative uniformity失敗を保持。後者はHDRの微分を分岐前へ移して修正し、Guardを無効にしていない。初期化中は操作を無効化し、初期化失敗も資源を回収する。

## 影の小さな品質修正

旧影は傾斜した面でPCFの各点を中央の同じ深度と比較し、門・柱・台座側面へ細かい三角／格子状の縞が出ていた。HDRだけで受光面の勾配から各texel中心の比較深度を計算し、PCF比較結果を連続補間した。Desktopの512 shadow map・Uniform ABI・resource予算は維持、9→16tap。旧Forward reloadの固定source／binary契約は変更せず、旧HDR hashの所有packageも読める。任意sourceを通す緩和ではない。

`--verify-shadows <root> <fixed-shaders> <new-output> [old-content-directory]`で、同じゲーム・GPU・Tick0・Seed42・昼夜設定・Camera・1080p・履歴0・warmup2を用いる。旧packageと新packageを同じ新rendererで描画し、実近景／全景各2枚、近→中→遠を各25frame確認する。最終`shadow-release/`は回収passed、Shadow無効画像との差が昼243,520／夜239,600pixelに残り、遮蔽を除いて縞を消したわけではない。これは画質の自動合否ではない。

観察では門・柱・台座側面の縞と影境界の階調段差が大きく減った。実近景と全景で対象の影を保持し、Camera間も同じShadow座標を使う。512 map由来の粗い輪郭や、少数polygonの形は残る。今回の縞・段差の局所改善を受理し、一般的な高品質Shadow／全Sceneの画質／時間品質の認証にはしない。実写を目標にしたSceneではなく、スタイライズドな小型ゲームの確認。

WGSL uniformity修正前の`shadow-final/`との全60 PNGが同byte（`uniformity-pixel-comparison.json`）。昼夜の連続Camera GIFは`shadow-final/day-v1-camera.gif`／`night-v1-camera.gif`で、実GPU連番を縮小して表示したもの。実測FPSではなく、元1080p PNGとreceiptを証拠とする。NoProfileでGPU費用／安定60FPSは未認証。失敗・中間版を最終画質として混ぜない。

## 持ち出し用ZIP

証拠rootの`LanternTrail-Windows.zip`（38,647,837byte）と`LanternTrail-Web.zip`（990,156byte）を生成。全payloadをmanifestへ照合し、ZIPの全entryも同じhashへ照合した。Windowsは展開先の`Samples.LanternTrail.Windows.exe`、Webはsite全体を静的配信する。全hash・サイズ・検査結果は`delivery-artifacts.json`。これは公開Hostへのdeployではない。
