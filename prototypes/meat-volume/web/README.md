# ワイルドクッキングのブラウザ版

## 鹿を切る

「鹿を切る」を押すと、吊るした鹿の全身が見える。「頭に寄る」「腰に寄る」で切りたい部位を大きくし、「全身」で位置を見直せる。包丁やのこぎりを持った後も、刃を入れる前なら切り替えられる。頭を切り離して岩から戻ると、吊るしたままの部分に画面が合う。

## 森で火を起こす

通常の開始と再開は `MeatStage.Home` の `--wild`。最初は手前の平たい岩と周囲の素材を使える。岩に肉を切り出す前でも火を起こせる。

1. 「調理場を作る」を押す。左の枯れ枝を枠の中へドラッグするか、枯れ枝をタップしてから置きたい場所をタップする。丸印は置き場所の一例。素材は広場のものと共通で、左に残りの数が出る。
2. 「火を起こす」を押し、画面を左右にこすって離す。どちらの向きにも動かす。足りなければ続けてなぞる。
3. 置いた物をドラッグして動かす。タップすると回転や「素材に戻す」など、その物に使える操作が右に出る。空いている地面をタップすると選択が外れる。「横から」と「上から」で視点を切り替えられる。二本指で拡大・移動・回転、マウスではホイールで拡大、右ドラッグで回転。
4. かまどは火の両側に石を置き、上に平石を渡す。石を重ねるときは真上を狙う。「穴を掘る」を選んで地面をなぞると、右に掘った土が出る。
5. 「完了」で岩に戻る。肉を選んで「火の上へ」（火がなければ「土の上へ」）を押すと調理場が拡大される。置きたい所をタップするかドラッグし、必要なら「90°回す」で向きを変える。火や平石の近くでは中心に吸い付く。緑の影は焼く部分の目安で、脚先や角は枠から出てもよい。「ここに置く」で確定する。赤なら位置や向きを変える。「キャンセル」で肉を岩に残して戻れる。岩から調理場への直接ドラッグでも置ける。
6. 「調理場を作る」から何度でも編集できる。置いた肉はタップして回転、ドラッグして移動できる。縦に収まらない長い肉は「180°回す」で前後を入れ替えられる。葉に収まる肉は葉を重ねて包める。吊るすときは長い枝を3本置き、周りに空きのある中央付近に小さく切った肉を置いて「枝で吊るす」を選ぶ。

位置を細かく合わせるときは「上から」で真上から見て、左下の「吸着 ON」を押して「吸着 OFF」にする。置いた枝は端をつかんだまま動かせる。枠の端では素材が収まる位置まで移動し、高さは下の物に合わせる。石の中心合わせや葉で包む操作には「吸着 ON」を使う。

`?make=0` は旧地中焼きの比較用。コマンドラインの `--make --check` は旧配置で組み立てと熱の共通処理を検査する。新しい開始状態と火起こしは通常のブラウザ版で確認する。

## 作り方

このフォルダで初回に `npm ci --ignore-scripts` を実行する。TypeScript と Three.js の固定版をインストールする。既存の Mac 用 Web ビルド環境と、`WEB_OUT/light` に出力済みの照明3ファイルを使う。WEB_OUT の既定はリポジトリの `artifacts/mac/meat-web/game`。

|コマンド|使いどころ|
|---|---|
|`npm run check`|TypeScript の型だけ確認|
|`bash build.sh --check`|TypeScript と Web 向け C# をコンパイル|
|`bash build.sh`|初回、C# や imports.js の変更時。WASM とページを再生成|
|`bash build.sh --page`|同じ WEB_OUT の前回の WASM で TypeScript、HTML、JS と ZIP を更新|

生成先は WEB_OUT の page と meat-web.zip。ローカルで page を HTTP 配信し、変更後はページを再読み込みする。ブラウザが使う browser.js はビルド生成物。直接編集しない。以前の入力形式を使う WASM と混ぜないよう、imports.js が前回のビルドと異なる場合は --page を中止する。C# の変更は自動検出しない。

## 担当範囲

- **ui.ts** は読み込み、通知、エラー、描画復帰の案内、全画面と16対9の表示領域を担当する。画面サイズが変わったときに親指用の調理札の文字サイズを計算する。C# が web_card_font から取得し、位置決めと描画に同じ値を使う。
- **hud.ts** と **page.html** は本編の操作ボタン、道具、配信中のコメント、案内、調理札・焼き加減の目盛り、評価を表示する。文字や配色の調整は `--page` だけで反映できる。WebGL の解像度を下げても文字はブラウザの表示解像度で描く。
- **browser.ts** は起動オプション、ブラウザの描画タイミングとアルバム中の一時停止を扱う。`?rows=540` で描画の高さを制限できる。`?make=0` で組み立て場所を省き、`?woods=1` から `4` で森を指定できる。`?thumb=1` ならマウスでも親指用の配置を確認できる。
- **input.ts** はマウス、指、キー、ホイールをゲーム用のイベントに変換する。Canvas 内の座標を0〜1に変換し、範囲外の判定を済ませてから渡す。ポインターは左・右・中ボタンが順に -1、-2、-3、指は0始まり。イベントの順序は Engine.cs の PointerEventKind、キー番号は Window.cs の PhoneWindow.Key と合わせる。
- **imports.js** は Emscripten がリンクする受け渡し口。起動時に WebMain.Start が表示設定を読み、ステージの準備後に複数指と画面外キャンセルの可否を返す。次のステージでも同様に設定し直す。web_run で渡すポインター関数は識別子・種別・横座標・縦座標の4引数。
- **Window.cs** はゲームの座標系（1920×1080）と入力キューを管理する。WebMain.Frame の戻り値は -1 が停止、0 が通常、1 が場面切り替え、2 が音の準備中。時間の早送り、焼き加減、調理道具の動き、ボタンが押せる条件は共通の C# が決める。
- **render-bridge.ts** の MeatPage は C# から届く描画データを読み、転送量・描画数の記録、写真の受け渡し、描画復帰時の再開を担当する。
- **renderer.ts** は描画に渡す型と生成関数を定義する。**draw.js** の WebGL2Renderer は WebGL2 の描画、画像の読み出しと描画資源の復元を扱う。両方とも browser.js にまとめる。HTML は読み込みと各部の接続を担当する。ネイティブ版には web 以下を組み込まない。

## 共通の調理画面

|変更したい内容|変更先|
|---|---|
|道具を選んだときに何ができるか|[MeatCookingFlow.cs](../MeatCookingFlow.cs) の Yard と Pit|
|専用画面の配置と案内、素材の選択と設置|[MeatCreateUi.cs](../MeatCreateUi.cs) の Workshop、CreateHint、DrawGuide と [MeatMakeInput.cs](../MeatMakeInput.cs) の BeginPalette、Begin、Stroke|
|調理ボタンの位置・文言、熱や焼き加減の札|[MeatCookingUi.cs](../MeatCookingUi.cs) の Button、Plate、CookingReadout|
|組み立て場、地中焼き、竿、早送りの実行|[MeatCookingFlow.cs](../MeatCookingFlow.cs) の Apply。視点と肉の移送は [Program.cs](../Program.cs) の Cook7 がつなぐ|
|盛り付け状態の取得と操作|[MeatPlateInput.cs](../MeatPlateInput.cs) の PlateOptions、TipPlate、JoinPlate|
|盛り付け後の提案、完成演出の時間、評価、再開、森の選択|[MeatGameProgress.cs](../MeatGameProgress.cs)。Resume は皿の個数を保持し、Reset は新しい鹿のために個数も消す|
|完成後の表示と場面の切り替え|[MeatWords.cs](../MeatWords.cs) の FinishKeys で表示し、Program.cs の FinishAction13 で撮影・音・次の場面を接続|

Buttons7 は現在の操作一覧を作る。表示と入力が同じ領域を使い、離したときに有効な操作と押したときの ControlId が一致した場合に実行する。「のぞく」は押している間だけ開け、範囲外、キャンセル、操作の失効でも閉じる。表示名に依存して処理を選ばない。

皿の完成提案が出せるかは PlateOffered7 が返す。早送りを続けられるかは HuntStep が確認する。ボタン一覧を作る回数や画面の描き直しに依存させない。

## Web からの進行操作

[progress.ts](progress.ts) の BrowserProgress がブラウザの入口。起動後に `window.meatPage.host.progress` から参照できる。マウスや指と同じ操作一覧を C# に問い合わせるため、TS で焼き加減や完成条件を再判定する必要はない。

- `available()` は今使える操作名の配列を返す。読み込み、アルバム、ポインター操作中、別の操作の予約中は空になる。
- `request(name)` は次のフレームに1件だけ予約できたときに true を返す。実行時に対象・場所・操作の ID と有効状態を再確認する。割り込みや対象の変化で取り消されることがある。
- `cancel()` は予約を破棄する。フォーカスを失ったときも破棄し、鹿を替えたときは C# の受付先ごと作り直す。

|操作|API の名前|キーボード|
|---|---|---|
|調理場、鹿、作る場所へ移動|bench、deer、visit|B で作る場所へ|
|横から、上から|side、overhead|V|
|吊るす、高くする、低くする、下ろす|hang、raise、lower、untie|H で吊るす・高さ変更|
|ひとつ戻す|undo|U|
|早送り、通常速度|fast、normal|画面ボタン|
|選択中の肉を皿にのせる|plate|P|
|これで完成|finish|Shift + Enter|
|まだ続ける、この鹿を続ける|continue、resume|C|
|評価を開く、閉じる|review、closeReview|I|
|同じ森でもう一頭、別の森へ、もう一度さばく|sameForest、otherForest、restart|画面ボタン|

長押しやドラッグは従来の input.ts を使う。操作を追加するときは [WebCommands.cs](WebCommands.cs) の Bit と progress.ts の commands の同じ空きビットを使う。web_run の末尾に command を追加したので旧 WASM とは組み合わせず、初回は全体をビルドする。

## ブラウザの調理 HUD

- [WebHud.cs](WebHud.cs) は共通の 1920×1080 座標と状態を渡す。フレームごとに表示内容を比較し、変わった項目だけを imports.js 経由で更新する。使い終わったボタンや札はフレームの最後に外す。動作を実行する関数は保持しない。
- 操作ボタンは HTML の button。ボタン以外は背後の Canvas に入力が届く。対象が変わったボタンは要素ごと交換する。のぞく操作は押している時間が必要なので、表示だけを HUD に置き、押下と解除は従来の Canvas に通す。
- [WebCommands.cs](WebCommands.cs) が受け取る正数は名前のある操作、0 は照会、-1 はキャンセル。-2 以下は表示中のボタンに限り使える一時番号で、保存や次の場面への持ち越しはできない。C# が対象と有効状態を確認し、マウスと指とキーで同じ操作を実行する。
- C# は肉の位置・温度、焼き加減、札とボタンが重ならない配置、採点を担当する。切り線と選択中の肉の輪郭は WebGL に残す。撮影では従来どおりゲーム内の写真用描画を使う。Mac と iPhone のネイティブ版は共通の C# 描画を使う。
- WASM の取り込み口に web_hud_button、web_hud_label、web_hud_timer、web_hud_trim を追加した。初回は必ず全体ビルド。新しい操作の C# 定義、入力範囲、転送項目を変更した場合も全体をビルドする。

## 描画の差し替え

[renderer.ts](renderer.ts) の GameRenderer を実装して createRenderer で選ぶ。標準は WebGL2Renderer。比較用の Three.js 版とは入力・HUD・調理判定と GLSL を共有する。

- [Engine.cs](Engine.cs) の ForwardWindowPresenter が渡すアドレスは [render-bridge.ts](render-bridge.ts) で型付き配列に変換する。配列と各描画項目は呼び出し中だけ有効。メッシュは両方式ともその場で GPU に転送する。復元用の画像など後で CPU から読むものは描画側が持つ配列へコピーする。
- MeshUpload の頂点は位置3、法線3、UV2。インデックスと頂点色は変化したときだけ届く。色の利用は tinted で切り替える。SceneFrame の各物体の行列は transforms の worldOffset から16要素を使う。オフセットの単位は float。物体や文字の描画順を保つ。
- 描画が中断したらフレームを止める。復帰時は描画資源を作り直し、C# の Forget でメッシュの再送を予約してから再開する。写真は1920×1080の RGBA で下の行が先頭。アルバム用はそのまま渡し、C# の読み出し用だけ上下を入れ替える。

## Three.js 版の起動と計測

- 初回は web で再度 `npm ci --ignore-scripts` を実行する。既存の WASM と照明データがある場合は `bash build.sh --page` で更新できる。three.module.js、three.core.js とライセンスを ZIP に同梱する。
- `?renderer=three` でのみ Three.js 本体を読み込む。[three-renderer.js](three-renderer.js) が影・深度・不透明物・半透明物を描く。2D 画像には ExternalTexture、環境マップには CubeTexture を使う。draw.js が描画先、色調補正、FXAA、文字と写真を受け持つ。
- メッシュのスロットが WebGLBuffer を所有する。Three.js r188 では WebGLAttributes が InterleavedBufferAttribute の data を参照し、WebGLBindingStates は GLBufferAttribute の itemSize をストライドに使う。位置・法線・UV は同じ8要素のバッファを参照する。CPU 配列を使う法線計算、境界球の計算やレイ判定には使えない。Three.js 更新時はこの解釈と、描画順の並べ替えと視錐台カリングを無効にしていることを確認する。
- サイズ変更時も同じバッファの記憶領域を更新する。転送のない色とインデックスは保持し、色の有無に合わせて属性を着脱する。解放時は属性とインデックスを外してから geometry.dispose() で VAO を破棄し、スロットが各バッファを1回ずつ削除する。コンテキスト復帰時は C# から全データが再送される。
- 比較は `?woods=1&thumb=1&rows=390&stats=1` と末尾に `&renderer=three` を追加した URL で行う。rows は上限なので、画面左下の実際の解像度も照合する。通常は計測表示なし。
- [render-stats.ts](render-stats.ts) は開始時、ポインターを離した時、表示状態やサイズの変更時に計測をリセット。120フレームを除き、180フレームごとに画面とコンソールへ出力。RAF はフレーム間隔、frame は同期処理、draw は mesh と draw 呼び出しの合計。いずれも中央値／p95 の ms。続いて間隔20 ms超の件数、送信バイト数と描画項目数の中央値、登録中の CPU メッシュコピー、JS ヒープ参考値、WASM 確保容量の順に表示する。メモリの単位はバイト。取れない値はハイフン。
- Three.js の末尾の meshBuffer は登録中の頂点・インデックス・色の WebGL バッファのデータ量。要素数と型から算出し、共有する頂点を1回だけ数える。meshCopy は描画側が保持する CPU 配列。いずれもドライバーの内部確保やプロセス全体の使用量は含まない。
