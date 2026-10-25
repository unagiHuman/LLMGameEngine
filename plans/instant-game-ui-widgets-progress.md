# UIのButton・Focus・Anchorとゲーム入力

2026-10-19。[49カテゴリの実装目標](instant-game-capability-roadmap.md)のG2を継続し、P0-08／11へ汎用UIの階層・layout・選択・操作を追加した。[公開契約](../spec/ui-widgets-v1.md)／[独立ゲーム](../examples/WidgetUiStarter/README.md)。Windows CoreCLR／NativeAOTの主要経路を確認した限定対応。

## 変更

Engine.Gameplay.Sceneへ`UiDocument`と`UiInteraction`を追加した。親子Panel／Image／Button、正規化Anchor／pivot＋pixel offset、clip／Visible／Enabled継承、不変layoutとpaint順、世代handleを持つ。Game固有のButton判定を例の中へ閉じず、任意の名前・階層・Action／Pointerで利用できる。

入力はtopmostの矩形を選択し、UIが所有するprimary gestureを最後のUpまで保持する。領域外への移動、無効化／削除／世代交換・layout／viewport変更で誤実行させない。global cancelはworldにも渡す。Tab／Shift-Tab／上下、Enter／Space、Escと明示Focusを同じeventへ接続し、hover／pressed／disabledとFocus輪郭を既存UiCanvasで描く。

例のScoreはgame-owned LogicWorldが所有し、UIのActivatedとUI外の実3D選択を入力countへ接続する。物理は従来Primitive Sessionが所有する。右drag CameraとWASD／QE／Shift、実Window resize、説明Panel切替、右下AnchorのHUDを同居させた。各ownerの保存は全game checkpointと区別する。

## 最終製品と証拠

保存先は`artifacts/instant-game-widgets-20261019/`、最終DLLは`runtime-v4`。前工程の15DLL閉包からEngine.Gameplay.Sceneだけを限定Build（6.23秒・警告0error0）、残る14DLLを同byte再利用した。Rendering／Vulkan／Assetsの再Build・shader変更は0。新SDK exportは行っていない。

|検査|最終保存先|実結果|
|---|---|---|
|UI CPU|`cpu-final-coreclr-v2`／`cpu-final-native-v2`|各60条件passed、同じ最終Scene DLL。1fixture／ProjectReference0／9 engine DLLを独立queryで確認|
|CPU input replay|同上`state/`|新しいtree／controllerを作り、保存Action／Pointerを同じ順で再生。input.json／trace.txtがruntime間で全byte一致。trace SHA `5ed405658d8a2f6a64ef412b921c3c1999df9003fe17877b657ba87bc100cd9c`|
|独立ゲーム|`window-coreclr-v3`／`window-native-v2`|各3Compile／ProjectReference0／11 engine DLL。CoreCLR Build・警告0error0、NativeAOTは実ILC／exe|
|実GPU／Win32 message|同上`gpu/`|各40Present、Button実行3（加点2＋説明切替1）、world Click1、押下中無効化の取消1、UIのDown遮断2、Score3。Tab／Shift-Tab・Enter／Space、resize／Anchor、Camera移動をassert|
|旧compiled CPU|`legacy-cpu-v2`|Picking53、Input／Camera36、入力／Logic71を新DLLでpassed。fixture再Compile0|

CPUは階層Anchor、縮小時のcollapse、clipとhit領域、無効／非表示の継承、不変frame、他owner／退役handle、重なり、UI／worldのgesture境界、複数Touchのsemantic sample、Focus移動・保持・取消・負のTabIndex、記録再生を含む。far outsideの有限座標がscale時にoverflowしないことと、負のsubpixelがhitしないことも検査した。

両GPU runは通常画像readback／CPU画像転送0、7診断Captureを明示。renderer206/206、presenter24/24、consumer handle9/9、native text69/69、live／allocation0を確認した。新UI自体は同期GPU合成を使用し、前工程の色処理／資源契約を継承する。性能／60FPSは計測・認証していない。

両runtimeのSession6,542byte（SHA `7ee0ae3a474b8176c5d14efd9d88dabc3356c16cc50636a77626706bd112231d`）、Logic864byte（`bb664bf4a43838f57bf96fe60c211383a496c0ec4e1930d3da24281f127934b2`）、UI event trace453byte（`82c1c75a510fa26e6d894adb94bc2df8b0a9debb9302e75719c98eefbd33eb26`）は全byte直接比較で一致した（[data](../artifacts/instant-game-widgets-20261019/data-comparison-v2.json)）。process固有のdocument Guidを保存した比較ではなく、game状態と名前付きevent順序の比較である。

## 実画像と条件

native1920×1080のhover／pressed／近景／keyboard Focus／resize／移動途中／遠景の各7PNGを保存した。最終CoreCLRの近・遠・移動、Nativeの押下・近・遠・移動を実閲覧し、日本語Label、押下色、Focus枠、disabled状態、Score、Anchorの維持を確認した。初期client1280×720を実SetWindowPosで拡大し、UIは現在client extentで再layoutするため、固定1920×1080のCapture上のUI scaleはresize前後で変わる。

同じProgram／Scene／最終runtime、影なし・Ambient.35／同じdefault Material、同じ40frameの物理・Camera入力を使用。self-test dtは通常1/60秒、後退Cameraのframe25〜30は各.1秒。Captureはframe1／2／4／8／19／28／40で、近と遠の時刻・物理tickは異なる。History／LODを新たに使うsceneではない。

runtime間はhover／pressed／近景／Focus／resize／移動が各2pixel・最大1階調、遠景は1pixel・最大26階調、background boundary差0（[pixel比較](../artifacts/instant-game-widgets-20261019/image-comparison-v2.json)）。float評価／rasterizationは原因候補で、特定済みとしない。3Dは影なしのPrimitive校正sceneで、写実・接触陰影・海の参考画質はこの工程の受理対象にしていない。

## 途中失敗と次工程

最初のScene Buildはlocal変数名のscope衝突2件で失敗し、誤って先行したfixtureも旧参照からUI型を見つけられず失敗した。修正した限定Build後にfixtureを再実行した。最初のreplay fixtureは同frameでpointerが先にFocusを交換する入力を作り、旧FocusのEnter-releaseでの実行を誤って期待した。同じ処理順を保ち、release完了後の次frameにpointer操作を記録する検査へ修正した。境界外座標とButton共通tintの反映を追加し、最終60条件・両runtimeのGPUと旧compiled回帰を再実行した。失敗artifactと先行runtime／receiptは保持する。承認レビューの拒否はない。

再実行は`eng/verify-ui-widgets.ps1`と`eng/verify-widget-ui.ps1`。hash・DLL閉包・CPU／GPU・byte比較の集約は`eng/record-ui-widgets-completion.ps1`／[completion.json](../artifacts/instant-game-widgets-20261019/completion.json)。

次はFont cacheとText／UI APIのSDK同梱・Source不要の使用例を整え、G2のAudio Assetへ進む。Modal Focus scope、自動stack/grid、scroll、IME／編集、accessibility、UI状態保存、Web／実Touch／Gamepadは残る。基本Button／Focus／Anchorの確認を、これらまで完了した証拠へ拡張しない。49カテゴリ全体を引き続き実装する。
