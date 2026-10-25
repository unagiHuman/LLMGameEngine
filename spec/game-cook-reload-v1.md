# G7 ゲーム所有CookとReload

対象はWindows x64のbinary SDKとbrowser-surface。ゲーム所有のSurfaceRecipe／SceneDemo、または公開Plan／Scene JSONを入力とし、配布済みILと固定SlangでWindows DPVとWebGPU製品を生成する。配布先のsrc／sourcesやエンジンProjectReferenceを読まない。既存のopaque Surface、単一GBuffer→照明→Tone、方向光shadowの範囲を維持し、未対応PlanはCook前に拒否する。

`cook-game.ps1 -Project <game> -OutputDirectory <new>` はゲームの2所有C#を小さなCoreCLR exporterでCompileし、Plan／Sceneを出力する。`-AuthoringDirectory <directory>` は既存JSONを使う。世代は新規dirへ出力し、全製品の長さ／SHA256を含むreload.jsonを最後に発行する。途中失敗は現行世代を変更しない。SDK自体のmanifest／pinは変更しない。

実行中のReloadはCPUの全製品検査、Scene／Plan検査、候補GPU描画の成功後に採用する。候補失敗は旧版・カメラ・tick・ゲーム保存を保持する。GPU ownerは成功時に旧版、失敗時に候補を回収する。Windowsは明示R操作、Webは明示Reload操作を提供する。watcherの自動監視や任意C#のmethod差し替えは対象外。

Windowsの候補は非表示DrawPipelineを済ませ、旧Swapchainを切断してから新接続を作る。失敗時は旧Rendererを保持したまま再接続する。Webは単一Canvas／device上の既存applyScene transactionを使う。2世代と8MiBの作業余裕が既存256MiB以内になるよう、初期の表示面の縦横比を保って描画寸法を計算する。上限を引き上げず、さらに大きい更新はGPU準備前に拒否する。native pixels／actual pixels、通常画像転送、数値guard、明示診断、論理GPU容量を別々に記録する。

C#コード変更はCoreCLR／NativeAOT／LLVM WASMとも新製品へ再Buildする。Hostの40byte保存とカメラを明示的に復元して再起動する。全Gameplay／GPU Historyの完全checkpointを意味しない。

通常確認はソースなし・空cacheからの3Runtime生成／Cook／Build、材質・影・Scene変更の成功、壊れた製品／未対応Planの拒否と旧版継続、近遠／視点移動、状態復元、関連GPU回収と代表短時間計測に絞る。画像転送と数値guard診断を区別する。全49カテゴリ・長期60FPS・一般画質の受入とは分ける。
