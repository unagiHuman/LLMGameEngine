# 日本語Text・Button・Focus・Anchor

`new-game.ps1 -Template scene-ui -Name MyUi`で作成する。BuildはSDKの`build-game.ps1 -Project MyUi`。CoreCLR DLL／NativeAOT exeへ`<EngineSdk/shaders> <new-output> [--self-test]`を渡す。

クリック・Tab／Shift-Tab／上下・Enter／SpaceでButtonを操作する。EscはFocus解除、Qは終了。右dragで視点、WASD／QE／ShiftでCamera移動。UI外の3D形状の選択と加点、説明Panelの表示切替、resize時の右下HUDを含む。

Programは公開UiDocument／UiInteraction、TextAssetCacheとAssetCache、LogicWorld、Scene／Window／Presenterの組合せである。日本語headerはWindows system fontからCookし、TEXTA001保存・共通cacheへのImport／hitを確認して表示する。Fontが変わる場合はparagraph cacheをClearする。LabelとUI設定はProgram、物理／ECSの構成はSceneGameを編集する。

`--self-test`は実Win32 messageで40Present、Button／Focus、取消、3D選択、resize／AnchorとCameraの近遠／移動を検査し、7PNGと状態を保存する。各ownerの保存は全game checkpointではなく、UI transient state／完全再生はこのtemplateの契約に含めない。既存の入力記録・再生例は`scene-window`。Windows x64以外、実Touch／Gamepadと高度UIは別確認。
