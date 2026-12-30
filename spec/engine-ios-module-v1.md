# iPhone 用モジュール v1　Apple Silicon Mac から js-three を自分の端末へ

2026-12-31 ｜ 調査対象 `engine` の `aeb2a35d`。以下は設計案。現行・既報・実測には出典を添える。今回は資料とコードの照合のみ。外部資料は提供された公式文書の抜粋・採寸表・差分の行番号で示す。

- 公開版の Mac コアに同版の `ios-arm64` を加える。Mac 製品用 ZIP は不要。
- `engine dev` は今のまま。`engine release -Target ios-arm64` で開発署名済みの `.app` を作る。
- 実機への導入と起動は `-Run` を付けた時だけ。通常の作成結果には「実機未確認」と書く。
- 収集器は Mac 用バイナリで渡す。端末用は DLL と固定ひな形から利用者の Mac で NativeAOT 化する。
- JS はシステムの JavaScriptCore（JSC）で動かす。固定シェーダーは配布側、ゲーム固有分は作者の Mac で変換する。
- 作者が場面と操作を列挙し、同梱分だけで全行を再生する。未訪問の分岐までは保証できない。
- 部品は ZIP 約6〜13 MiB と仮置き。Xcode、別の .NET 一式、Node、追加の復元ファイルは別勘定。
- 既存の開発署名を使う。無料アカウントで本手順が通るかは未確認。
- 失敗しても Mac 上の前の製品を残す。端末への上書きは巻き戻しを保証できない。
- 最初にソースを読めない環境で小さなゲームを実機起動する。提出、TestFlight、C# 作品、署名資産の作成・変更は対象外。

## 1　今はどうやって動かすか

**現行。** 公開版 Mac の手順は[導入・作成・開発](../eng/mac/core/QUICKSTART.md#L3-L9)まで使える。`ios-arm64` は[明示的に拒否](../eng/mac/core/modules.ps1#L89-L96)される。現在の iPhone 手順はエンジンのソース一式（checkout）から始まる。

1. **手作業。** Mac に Xcode 26.3（iOS 26.2 SDK）、.NET SDK 10.0.403、Mac 用 MoltenVK、Slang 2026.19、Node 24 以上と Python 3 を用意する。既存の開発署名とペアリング済みの実機も要る（§5）。[Node の条件](../src/Engine.Js/bundle/bundle.mjs#L1-L4)・[版の記録](../plans/engine-ios-port-progress.md#L45-L60)・[固定コンパイラ](../eng/ios/compile-shaders.sh#L4-L18)・[Mac の読込順](../src/Engine.Rendering.Vulkan/SystemVulkanContext.cs#L30-L43)
2. **checkout。** `eng/ios/setup.sh` が Xcode の版を検査。iOS 版 MoltenVK 1.4.2 を SHA-256 照合して展開し、申告を追加する。checkout の `.tools/dotnet` を `.tools/dotnet-ios` に複製し、専用側に [workload 26.2.10233](../eng/ios/workload.json#L1) を入れる。[専用 .NET が既にあると workload を再検査せず終了](../eng/ios/setup.sh#L6-L24)する。
3. **初回の手作業。** 先に iOS アプリの依存パッケージを一度復元する。梱包中の[表示文作成](../eng/ios/write-notices.sh#L2-L25)が Python 3 で別の作例の lock を読み、NuGet キャッシュの iOS NativeAOT と workload の許諾文を開く。[進捗の2コマンド](../plans/engine-ios-port-progress.md#L447-L452)だけでは空の環境に足りない。
4. **手作業。** `eng/ios/build-js-game-package.sh artifacts/ios/js-game-package --game Game/src --query '?scene=boss'`。入力は `index.html` のある場所。作者が素材、追加の表示文、場面と時間を指定する。既存の出力先は拒否される。[引数と既定値](../eng/ios/build-js-game-package.sh#L1-L32)
5. **checkout。** Slang で固定9本を作り、HDR と effects の2本を除く。通常の .NET で収集器をビルドし、既定材質を作る。[Tool](../eng/ios/js-game-tool/JsGameTool.props#L9-L15) は本体を ProjectReference し、PNG 用ソースも読む。[梱包の前半](../eng/ios/build-js-game-package.sh#L33-L53)は r174、ゲーム、必要時は compute 変換器・npm 依存を配置し、Node で `page.bundle.js` を作る。
6. **Mac。** 収集・再走・画面検査（§4）で `shaders.pkg` と `pipelines.txt` を作る。`game/` に固定材質、`jsc/web.js`、HTML と素材も入れ、隣に表示文を置く。[梱包の後半](../eng/ios/build-js-game-package.sh#L54-L86)
7. **checkout と手作業。** `eng/ios/run-probe.sh artifacts/ios/js-app --app js` は[作例のプロジェクト、bundle ID、梱包先を固定](../eng/ios/run-probe.sh#L23-L41)する。`--game` だけでは自作アプリにならない。[起動と自己検査](../src/Samples.ThreeJs.Ios/App.cs#L8-L25)も作例専用。自作には ID・アイコン・起動部・検査・専用 lock を持つ `.csproj` を用意し `--app` に渡す。
8. **Mac から端末へ。** リポジトリ内で専用 .NET が lock 固定で publish。署名と内容を検査し `--build-only` なら終了。それ以外は1台を選ぶか `--device` で指定し、devicectl で導入・起動。通常は `--self-test` で `PROBE PASS` を待ち、JS 作例では設定画面との往復後に画像と音の再開も確かめる。JS の `--query` 起動は検査を省く。[実行と判定](../eng/ios/run-probe.sh#L42-L88)

[端末の起動部](../src/Engine.Js.Ios/JsIosGame.cs#L7-L28)は `JsScreenGame` に描画・指・音・中断を渡す。[古い記録](../plans/engine-ios-port-progress.md#L483)では localStorage は未対応。現行は [Application Support](../src/Engine.Platform.Ios/IosGameHost.cs#L28) 内の `js-storage` を使い、[固定ステップでは永続化しない](../src/Engine.Js.Game/JsScreenGame.cs#L153-L159)。

**記録との差。** [Mac 仕様冒頭](engine-mac-module-v1.md#L3-L7)は段3の実機待ち。本設計では段1〜3完了を前提にする。[既存 iOS SDK](../eng/ios/sdk/README.md#L27-L42)は C# 用で、[ソースなしの署名実績](../plans/engine-ios-port-progress.md#L274-L290)もその経路に限る。

## 2　何を配り、何を利用者の Mac に置くか

### 配布単位の案

[Mac 仕様 §6](engine-mac-module-v1.md#L176-L184)の境界を使う。開発ホストは `osx-arm64`。Mac 開発の libnode と shaderc は変えない。

| 単位 | 使う物と境界 |
|---|---|
| core | ゲームの版固定、依存解決、r174、共通 JS、中間コード（IL）、Mac 用 MoltenVK、導入時の [shaderc](../eng/mac/core/install.ps1#L50-L66) を共用。[梱包](../eng/mac/core/package.ps1#L79-L101)・[参照](../eng/mac/core/Game.csproj#L17-L30)。収集器の隣に Mac 用 dylib を置く。端末と共用する IL・固定材質は参照先、形式、SHA-256 が同じ物に限る。 |
| addons | [Mac 用 ZIP](../eng/mac/core/modules.ps1#L18-L36)から宣言済みの JS と推移依存だけ選ぶ。初版は標準ページと実機確認済みの機能に絞る。`ocean` を最初の追加例にする。物理は[別 DLL](../eng/mac/core/package.ps1#L69-L77)と[登録](../eng/mac/core/package.ps1#L111-L121)、[専用の解決](../src/Engine.Js/bundle/bundle.mjs#L52-L61)が要るため検証まで拒否。compute、offload、ECS 等も[Mac の制限](../eng/mac/core/modules.ps1#L89-L94)を維持する。 |
| macos-arm64 | [7件の復元入力と Mac 製品用ツール](../eng/mac/core/product-pack.ps1#L2-L26)は要求しない。[素材の選別・秘密の検査](../eng/mac/product/bundle.ps1#L34-L50)、[復元の検査](../eng/mac/product/build.ps1#L16-L41)、製品交換の処理を共通化し、`game-product.ps1` 等は core に移す。 |
| ios-arm64 の Mac 側 | ビルド済み JsGameTool（CoreCLR、実行設定と依存 DLL 差分、PNG 出力も組込済み）、[bundle.mjs](../src/Engine.Js/bundle/bundle.mjs#L1-L27)、[npm 追跡器と TypeScript](../tools/packages/run.mjs#L5-L18)、検査・署名・端末操作の道具。固定シェーダーと既定材質は作成機で変換済みにし Slang 一式を省く。 |
| ios-arm64 の端末側 | [Engine.Js.Ios と Engine.Platform.Ios](../src/Engine.Js.Ios/Engine.Js.Ios.csproj#L4-L10)、共用できない Engine.Js.Game・WebGL2・Vulkan 等の DLL、NodeApi、[JSC 用 web.js](../eng/modules/js.json#L39-L47)、iOS 用 MoltenVK.xcframework、申告2種、許諾文、`global.json`、`workload.json`、専用 lock、アプリひな形。 |
| ゲームごとの生成物 | [作例の構成](../src/Samples.ThreeJs.Ios/Samples.ThreeJs.Ios.csproj#L4-L40)から ID と作例固有処理を分離。`net10.0-ios26.2`、最低 iOS 16、NativeAOT、並行 GC 無効。汎用起動部・Info.plist・アイコンに `js-game/` と表示文を組み込む。`IosGameHost.Run` と `JsIosGame` で起動し、ゲームに C# 編集を求めない。 |

**現行との差。** [コア](../eng/mac/core/package.ps1#L82-L87)は `core` と `core/web` を選ぶため `platforms/apple-jsc` は別途必要。[JSC](../src/Engine.Js/Jsc/JscPageRuntime.cs#L63-L82)は web.js と bundle の両方を読む。[JS 実行系の選択](../src/Engine.Js/JsWebGl2Host.cs#L89)は bundle の有無で決まる。JSC 本体は[システム参照](../src/Engine.Js/Jsc/JscNative.cs#L6-L10)。

[固定9本](../eng/ios/compile-shaders.sh#L8-L18)に `ui-overlay.blur` と `ui-overlay.backdrop` がない。[JS ホスト](../src/Engine.Js.Game/JsGame.cs#L495-L502)が指定し[背景ぼかし時に読む](../src/Engine.Rendering.Vulkan/UiBackdropGpu.cs#L82-L95)。Mac の[固定 ZIP の直下](../eng/mac/core/package.ps1#L6-L16)には両方ある（`eng/mac/probe/shaders.zip` の一覧）。互換性を確かめ、足りない分は配布側で補う。

**作成時の案。** npm 依存は作者が用意したものだけを追跡する。許可した入力の外を参照する import、[Node 専用モジュール](../src/Engine.Js/bundle/bundle.mjs#L52-L61)、未対応機能は停止。`game/` に個別のスクリプトやソースマップを残さず、検査した bundle と資源をそのまま使う。

### 容量

**実測。** 2026-12-31 の採寸表。`du -sk` はディスク使用量を KiB（1,024 B）で表示。1 MiB は 1,024 KiB。ZIP はファイル長。親子を重ねて足さない。

| 対象 | 数えた値 | 出典 |
|---|---:|---|
| Mac 版の外箱 / addons / Mac 製品 ZIP | 63,507,716 / 712,566 / 93,912,252 B | `mac-zips.txt` 1・3–4行、版末尾 `3d26ef4`。[旧試算](engine-mac-module-v1.md#L65-L72)とは別 |
| 通常 .NET / iOS 専用 .NET 全体 | 664,508 / 2,823,328 KiB | `sizes.txt` 1–26行。後者約2.69 GiB はシミュレーター分も含む。通信量は不明 |
| 既存 C# SDK / うち cook / lib / lib-ios / MoltenVK | 170,356 / 144,256 / 20,516 / 40 / 4,736 KiB | `sizes.txt` 27–44行。cook は[コンパイラ込み](../eng/ios/build-sdk.sh#L23-L27) |
| 既存 JS 作業例の run / game / 固定 shaders / 表示文 | 179,536 / 3,832 / 576 / 128 KiB | `sizes.txt` 104–109行。run はゲームと r174 等を含む作業場 |
| bundle.mjs、web.js、[run](../tools/packages/run.mjs#L1)・[trace](../tools/packages/trace.mjs#L1) の2本、[TS 配布3ファイル](../third_party/typescript-5.7.3/README.md#L1-L9) | 計 9,186,938 B | `wc -c` で順に 26,020、46,974、1,413、21,407、9,044,103、9,197、37,824 B |

**見積もり。** 上の7ファイルに MoltenVK・固定 shaders・表示文・lib-ios の代理値を足すと約14.1 MiB 相当。収集器、追加 DLL、ひな形等を仮に 2〜12 MiB と置き、展開約16〜26 MiB、圧縮後を 35〜50% と仮定して **ZIP 約6〜13 MiB**。ディスク量と長さを混ぜた予算値で精度は低い。

[旧試算の JS 11.77 MB](engine-modules-v1.md#L366-L371)は重複がある。IL が一致しなければ上振れする。ゲーム、出力アプリ、キャッシュ、外部前提は含めない。段0で所有ファイルの長さの和と[同じ圧縮法](../eng/mac/core/package.ps1#L178-L186)の ZIP 長を B で測り直す。

### 外部前提と許諾

- **Apple の許諾。** Xcode and Apple SDKs Agreement（EA1990、2026-01-21、`xcode-license.txt` 20–22、48、56–84、90–91、250–251行）§1 は Xcode と iOS SDK を Apple Software に含める。§2.2 A(i)(iii) は Apple 製 Mac での内部開発・試験、B は限定端末での開発・本人の非商用利用。§2.5 は SDK の切り離しを制限し、§2.7 は書面の例外なしの一部・全部の再配布を禁じる。Xcode と iOS SDK は本人が用意する。第三者利用は §2.4 の別契約の範囲。
- **エンジンと依存物。** [本体](../LICENSE#L5-L13)と [r174](../third_party/three/r174/LICENSE#L5-L13) は MIT の表示を保持。[MoltenVK 等の記載](../eng/ios/write-notices.sh#L11-L24)と [TS](../third_party/typescript-5.7.3/README.md#L3-L5)に従い、[Apache 2.0 §4](../third_party/typescript-5.7.3/LICENSE.txt#L35-L45) の許諾文・変更表示・該当 NOTICE 等、[cereal の BSD 条件](../eng/ios/licenses/cereal-LICENSE.txt#L4-L13)を守る。配布前に同梱ライブラリの依存先まで許諾を照合する。全依存の再配布可否は未確定。
- **別途取得の案。** 上記条項から .NET・workload・Node の再配布禁止は導けない。容量と版の分離のため別にする。Mac コアの [arm64 PowerShell 7.5 以上と .NET](../eng/mac/core/install.sh#L44-L50)を継続。利用者は Node 24 以上を用意。現行は[存在確認のみ](../eng/ios/build-js-game-package.sh#L29-L35)なので版と Node 内部の Acorn が読めるかも調べる。
- **準備の案。** [C# 用 setup](../eng/ios/sdk/setup.sh#L6-L24)にならい、専用 .NET 10.0.403 を SHA-512 照合して別領域に展開し、固定 workload を入れる。持ち込みも可。選択中の Xcode、SDK、実機向け pack と版を毎回検査。Mac 用 Command Line Tools だけでは止める。`DOTNET_ROOT` と NuGet キャッシュは子プロセスだけで切り替える。[版の対応表](https://github.com/dotnet/macios/releases)は提供資料の検索要約による。ほかの組合せは未確認。
- **復元の案。** 作成機で DLL 参照に替えたひな形から専用 lock を作る。[現行 lock](../src/Samples.ThreeJs.Ios/packages.ios-arm64-native.lock.json#L4-L22)の ILCompiler・ILLink 10.0.14 に加え、暗黙取得する iOS NativeAOT runtime 等も空キャッシュで特定。版・URL・長さ・hash を固定し、準備時に不足分だけ取得する。取得量は未測定。作成時は core と専用のローカルのパッケージ置き場だけで locked restore。参照先、lock 不変、プロジェクト参照ゼロを確認して `dotnet publish --no-restore` で発行する。

### 同居と修復の案

**現行の障害。** [本体の検査](../eng/mac/core/verify.ps1#L59-L81)は Mac 1件固定。[製品検査と交換](../eng/mac/core/verify.ps1#L233-L291)も[削除](../eng/mac/core/modules.ps1#L75-L83)も `components/` 全体を扱う。そのままでは隣の部品を異物と判定するか一緒に消す。

1. 新版コアの [distribution.json](../eng/mac/core/package.ps1#L198-L215) に `packs.ios-arm64` を追加。`ios-arm64-<id>.zip` の長さ、SHA-256、展開量、各ファイルの目録を固定。`components/ios-arm64-<本体目録sha16>/module.json` の id、host、pack、target、`binarySdkJsonSha256` 全桁を照合。外側の Mac 対象と開発用 `binary-sdk.json` の1件は維持する。
2. [ゲームの固定版](../eng/mac/core/engine.ps1#L28-L47)を優先。正常なら再利用。`--source` 指定時はその ZIP かフォルダーだけ、未指定なら導入元、親の順。破損時は同版 ZIP で修復。自動通信なし。別版、余分、欠落、重複、リンク、領域外パスは[展開前後の検査](../eng/mac/core/verify.ps1#L124-L142)で拒否する。
3. 導入ロック中に対象のフォルダーだけを仮展開・再検査し、旧版を退避して交換。失敗時に戻す。[再導入](../eng/mac/core/install.ps1#L69-L106)は正常な他の部品を引き継ぎ、修復不能なら不足部品と再追加方法を示す。外箱の[許可一覧](../eng/mac/core/install.ps1#L10-L14)、list、doctor、remove、[版の削除](../eng/mac/core/verify.ps1#L197-L212)も対象別にする。未知の所有物があれば削除を止める。[総量上限](../eng/mac/core/verify.ps1#L37-L46)は部品ごとにも検査する。
4. [ゲーム宣言と lock](../eng/binary-sdk/game-modules.ps1#L33-L68)は非 Web を一律 libnode とし、[Mac ゲーム検査](../eng/mac/core/game.ps1#L35-L52)は2対象固定。対応版の新規ゲームだけ3対象にし、iOS は `jsc`、`package-required`、登録一覧、部品 ZIP の SHA-256 を固定。部品の導入でゲームの lock は変更せず、[`restore --locked`](../eng/mac/core/modules.ps1#L98-L103) では選択済みの機能だけを復元する。
5. 旧2対象も従来通り照合する。旧版には ZIP を後付けせず、新版で新規作成し `src/` と機能選択を移す。[起動側](../eng/mac/core/bin/engine#L6-L10)と固定版の相違も検査し、対象がない版で黙って Mac 製品を出さない。

## 3　コマンドと失敗時の扱い

**提案。** `engine ios build` は署名と端末操作をまとめやすいが、作品選択・素材・出力・復旧の入口が二つになる。**`engine release -Target ios-arm64`** を勧める。対象省略時は Mac を選び、[既存オプション](../eng/mac/core/release-options.ps1#L1-L28)を維持。`-Deliver` は保存場所、`-Target` は出力対象。現行の[Mac 専用分岐](../eng/mac/core/engine.ps1#L77-L91)を道具の確認前に分ける。

信頼できる SHA-256 と照合した公開 ZIP を展開し、次の順に進む。`ios`、`-Target`、`-Run` は新設案。

```sh
/bin/sh ./install.sh
# 表示された PATH 設定を反映し、作品を置くフォルダーへ移る
engine doctor
engine new js-three Lake
cd Lake
engine modules add ios-arm64 --source "$PACKS"
# ios.json に bundle ID と場面表を設定する
engine ios setup
engine doctor -Target ios-arm64
engine release -Target ios-arm64
# 端末にも入れる場合は直前の行を次の行に替える
engine release -Target ios-arm64 -Run
```

`PACKS` は同版 ZIP のあるフォルダー。`setup` は取得先と量（不明分も）を先に示す。準備済みなら `engine ios setup --dotnet "$IOS_DOTNET"`。`doctor` は不足を準備・GPU・署名・接続別に示す。`engine release -Target ios-arm64 --source "$PACKS"` でも対象 ZIP を導入できる。

`-Project` で作品を指定できる。作品直下の `ios.json` に本人のプロファイルに合う bundle ID、表示名、版、アイコン、素材の表示文、必要な申告ファイルの参照、§4の場面表を置く。ひな形を新規作成時に渡し、初回は ID を設定し、以降は保存を守るため ID の変更を拒否する。署名の選択は §5。`engine ios check` で署名なしに §4 まで試せる。

**表示例。** 失敗は非ゼロ終了。どの処理まで進んだか、次の操作、旧製品と実機の状態を出す。

```text
SDK_PRODUCT_SOURCE  ios-arm64-<id>.zip（<bytes> B）が必要です。engine modules add ios-arm64 --source "$PACKS"
IOS_XCODE_VERSION  Xcode 26.3 と iOS 26.2 SDK を選び、engine doctor -Target ios-arm64 で再確認してください。
JS_SHADER_MISSING  boss 1,442コマ目 fragment 金属床。収集時間を延ばして engine ios check。署名前に停止。
IOS_PROFILE_MISMATCH  このアプリを許可する既存の開発用プロファイルを選んでください。前の製品を保持。
IOS_DEVICE  対象が複数です。-Device で選んでください。端末には未導入。
```

**確定の案。** [Mac の前回照合と退避交換](../eng/mac/product/release.ps1#L81-L144)を対象別にする。既定は `deliverables/ios-arm64/`。排他して同じファイルシステムに候補を作る。プロジェクトと中間出力は共通の親の下に置く。別作品・変更済み・出所不明の製品は上書きしない。

署名後の内容を再照合する。`-Run` 時は `xcrun devicectl device install app` で候補を導入し、`device process launch --console --terminate-existing` で起動。汎用ホストが初回描画後に出す今回限りの応答を待つ。起動できても応答がなければ時間切れで止める。合格後だけ `product/Lake.app`、`delivery.json`、`summary.txt` を交換。SDK・対象・入力とアプリの hash、場面別結果、署名検査、実機未確認／起動確認を分ける。Mac の[自己検査と10秒統計](../eng/mac/product/release.ps1#L154-L174)を実機実績に転記しない。

途中失敗は旧製品を戻し、中断時は次回に退避記録から復旧。導入後の起動失敗は「端末は更新済み」、応答途絶は「端末状態不明」。自動削除や再導入はしない。

## 4　全場面のシェーダーを集め、漏れを止める

**現行。** [collect.js](../src/Engine.Js.Game/js/collect.js#L11-L36) は three.js の Scene を監視し、材質・形状・灯り等の新しい組を見つけると、画面外、非表示、別レイヤー、各 LOD も一時的に描く。消灯中の光は点けない。[場面別の注意](../.agents/skills/llmgameengine-ios-port/references/knowhow.md#L97-L107)の通り、まだ生成されていない敵や夜の照明はその場面まで進める必要がある。

[現行スクリプト](../eng/ios/build-js-game-package.sh#L54-L85)は通常起動と各 `--query` を既定600コマ収集し、各1,800コマ再走する（`--frames`、`--check-frames`）。`--only-query` は通常起動を外し、`--check-frames 0` は再走を省く。最初の指定 query（なければ通常起動）だけ `JS_SCREEN PASS` 必須。追加分は失敗しても一覧が残れば通る。再走も終了値0なら欠落の文字列を探さない。

**提案。** 作者は「どこから始め、どう遊び、何が見えたら到着か」を表にする。1場面でも通常起動を必須にする。下は `ios.json` の `scenes` に書く内容の例。query はゲーム側で解釈する。

| 場面 | 開始と入力 | 収集 / 再走のコマ数 | 到着の目印 |
|---|---|---:|---|
| start | 通常起動、入力なし | 600 / 1,800 | 最初の描画 |
| boss | `?scene=boss`、`inputs/boss.json` | 1,200 / 2,400 | 敵の出現後に `boss-ready` |
| night | `?time=night`、自動操縦 | 900 / 1,800 | 点灯後に `night-lit` |

1. 通常起動以外はゲームから検査専用の到着通知を受ける。収集・再走のどちらかで未到達なら `IOS_SCENE_NOT_REACHED`。開始直後の描画だけで別の場面を合格にしない。通常起動は初回描画を目印にできる。
2. 既存の [`--input-replay`](../src/Engine.Js.Game/JsInputReplay.cs#L8-L19) を梱包にも通す。[固定ステップ](../src/Engine.Js.Game/JsGame.cs#L777-L798)でquery、入力列、画面寸法、乱数種（ゲーム側対応時）をそろえる。通常保存とは別の初期状態から開始。各場面を JSC と `--collect-scenes` で動かし、shaderc で SPIR-V を作る。[同条件のパッケージへの追記](../src/Engine.Rendering.WebGL2/SpirvPackage.cs#L119-L137)を使い、今回の空の出力に各場面の分をまとめる。
3. 収集を無効にし、場面ごとに新しいプロセスを起動して `--self-test --shader-package shaders.pkg` で再走する。検査時間は収集以上、0は禁止。自動発見時の[任意利用](../src/Engine.Js.Game/JsGame.cs#L363-L367)を避け、[変換器・ディスクキャッシュを使わない](../src/Engine.Rendering.WebGL2/ShaderCompiler.cs#L105-L115)。パッケージの[欠品・破損・規則違い](../src/Engine.Rendering.WebGL2/SpirvPackage.cs#L70-L84)も停止。
4. [欠落発生点](../src/Engine.Rendering.WebGL2/SpirvPackage.cs#L105-L116)で件数を保持し、JS が例外を処理しても `WEBGL2_SHADER_NOT_PACKAGED` が1件あれば `JS_SHADER_MISSING`。場面、コマ、段階、公開用材質名とキー先頭を示す。後半で出たら収集時間を延ばす。未訪問なら経路を足す。
5. 全行で[描画あり・エラー0](../src/Engine.Js.Game/JsGame.cs#L855-L869)と [screen の画像検査](../eng/ios/js-game-tool/Program.cs#L114-L168)を必須にする。固定座標の操作は場面別の指入力に替え、無音は明記する。終了異常、タイムアウト、検査結果欠落も署名前に止める。
6. `pipelines.txt` は[先読み用](../src/Engine.Js.Game/JsScreenGame.cs#L117-L121)。通常起動分を先頭に重複を除いてまとめ、最終構成のゲームで再確認する。終了時に到達数／宣言数、描画数、収集本数、欠落数、代表画像を場面ごとに示す。SDK・部品・対象・JSC・シェーダー方針・変換規則・bundle・入力・素材・場面表のハッシュ が変われば作り直す。

**限界。** 未申告の隠し面、時刻・通信・乱数依存、実行時に組み立てる GLSL、端末固有の GPU 分岐は有限の再生で網羅を証明できない。[過去の制限](../plans/engine-ios-port-progress.md#L479-L480)では欠落した材質だけ描かれず続行した。結果は「指定した3場面で欠落0」と表現し、実機でも欠落を検出して失敗を伝える。

## 5　署名と個人情報

**現行。** [作例](../src/Samples.ThreeJs.Ios/Samples.ThreeJs.Ios.csproj#L15-L21)は `Apple Development` を指定。[既報](../plans/engine-ios-port-progress.md#L58-L60)は用意済みの証明書とワイルドカードのプロファイルを利用した。Team ID やプロファイルを選ぶ公開 CLI は [run-probe](../eng/ios/run-probe.sh#L3-L22) にない。

**提案。**

- ゲームの外に本人だけが読める設定を置き、 Team ID とインストール済みプロファイルの UUID を受け取る。`engine ios setup` で候補をローカル選択し、`-Signing personal` のような別名で参照。既定は一意な時だけ。接続先も1台なら自動選択、複数なら `-Device` にローカル別名を渡す。指定が曖昧・失効・不一致なら停止する。
- [開発用プロファイル](https://developer.apple.com/help/account/provisioning-profiles/create-a-development-provisioning-profile)の Team、App ID と bundle ID の一致（許可されたワイルドカードを含む）、有効期限、権限、[開発証明書](https://developer.apple.com/support/certificates/)とキーチェーン内の鍵を照合。`-Run` 時は登録端末も照合。`CodesignKey` と `CodesignProvision` に一時設定で渡し、署名後に実際の選択を再照合する。UUID 指定の動作は段0で確認する。
- 秘密鍵は取り出さない。パスワード、API キー、証明書ファイルは受け取らない。`-allowProvisioningUpdates` と `-allowProvisioningDeviceRegistration` は作成・更新・取得・登録を伴うため使わない（Xcode 26.3 `xcodebuild-help.txt` 127–131行、`xcodebuild-man.txt` 186–202行）。
- 署名設定はゲーム、引数、共有環境、lock、キャッシュ、レポートに残さない。ゲーム実行と署名を別プロセスに分離。署名用の一時設定は所有者のみ読み書き可とし、ビルドの詳細ログを保存しない。[素材の除外規則](../eng/binary-sdk/game-product.ps1#L336-L365)を使い、`-Include` でも秘密・リンク・作業機パスは拒否し、束ねた JS も検査する。入力や query に秘密を入れない。
- [現行の端末一覧・生ログ・Documents 回収](../eng/ios/run-probe.sh#L51-L86)は引き継がない。子の出力は許可した項目だけ記録。個人名、端末識別子、署名情報、絶対パス、生の query は出さず、一時ファイルは失敗時も削除する。署名済み `.app` 内の証明書情報や埋込プロファイルは消せないため本人だけで保管する。

**無料の Apple Account。** [Apple の比較表](https://developer.apple.com/support/compare-memberships/)によると、Xcode にサインインした Personal Team で本人の端末に導入できる。App ID は10個、端末は3台までで各7日、1台3アプリまで。プロファイルも発行から7日で失効し、再発行と再導入が要る。更新はこのコマンドの外で行う。

**未確認。** 無料チームでの本ツールの署名、CLI だけでの完結、API キー利用、[利用不可の機能一覧](https://developer.apple.com/help/account/reference/supported-capabilities-ios)、[有料の開発用プロファイル期限](https://developer.apple.com/help/account/devices/devices-overview)、Team ID 自体の秘密性。識別子として非表示にする（`official.md` 2–10行）。

## 6　どこで合否を決めるか

| 場所 | 合格条件の案 |
|---|---|
| Mac、署名前 | checkout と既存キャッシュなしで復元。宣言・lock・素材・許諾を照合し、§4を完走。動的 import の[未収録](../src/Engine.Js/js/jsc/web.js#L523-L530)も失敗。代表画像を元と比較し、白画面や欠けを目で確認する。 |
| Mac、署名後 | `codesign --verify --strict`、内包 framework の署名、arm64、読込先、ID、申告、表示文、資源の ハッシュ を確認。libnode・shaderc のネイティブ本体、Slang、Mac 用 dylib は混入不可。[lock に名前が残る](../src/Samples.ThreeJs.Ios/packages.ios-arm64-native.lock.json#L185-L197)ので完成物で判定する。 |
| 本人の iPhone | ペアリングと Developer Mode を確認。devicectl で install、launch、初回描画を別々に判定。全場面で実際の指・複数指、音と割り込み、画面寸法、背景移行・復帰、正常終了、再起動後と同一 ID での更新後の保存データを確認する。 |
| 実機の持続試験 | [移植の判定基準](../.agents/skills/llmgameengine-ios-port/SKILL.md#L47-L60)に合わせ、動くカメラで10分。画像、fps、20 ms 超のコマ数、GPU 時間、メモリの山、熱を記録。終了・描画欠落・保存消失があれば不合格。速度は機種と場面に限定して報告する。 |

[check-app.sh](../eng/ios/sdk/check-app.sh#L7-L20)は表示文の有無と一部の参照関数に対応する3分類を調べる。申告の正しさまでは分からない。作者が[収集なしの既定値](../eng/ios/privacy/App.xcprivacy#L3-L21)を見直し、[framework 側](../eng/ios/privacy/MoltenVK.xcprivacy#L3-L14)も確認する。

iOS 16 以降の [Developer Mode](https://developer.apple.com/documentation/xcode/enabling-developer-mode-on-a-device) は「プライバシーとセキュリティ」で有効化し、再起動後に確認してパスコードを入力する（提供資料は検索要約）。端末操作の根拠は `devicectl-install.txt` 3–13行、`devicectl-launch.txt` 20–23・55–61行。

[見本の実機報告](../plans/engine-ios-port-progress.md#L497-L513)は合成入力で、Mac との画像差もある。[Mac の JIT 無効の観測](../plans/engine-ios-port-progress.md#L361)を全環境に一般化しない。Apple の JIT に関する公式記述は未確認。[直近の9経路の成功](../plans/engine-ios-port-progress.md#L1301-L1308)も実機は未確認。

**Android との接点。** `codex/engine-android` は未統合。`android-diff.txt` 2–3・88–107行、`android-shared.patch` 39–47・100–160・996–1033・1190–1208行で、JsScreenGame の bundle 選択、Surface 再接続、共有 Vulkan の表示先と拡張選択が変わる。
iOS では[RendererDevice と JSC](../src/Engine.Js.Game/JsScreenGame.cs#L70-L82)、[CAMetalLayer](../src/Engine.Rendering.Vulkan/SharedGpuPresentation.cs#L215-L225)、[中断時の保存と GPU 待ち](../src/Engine.Js.Game/JsScreenGame.cs#L244-L256)を維持する。初版は共通表示処理を改変しない。統合後に DLL と目録を再生成し、Mac の dev・release、JSC 収集経路、実機で初画面・寸法変更・復帰・音を再検査する。

## 7　段と終わりの条件

**見積もり。** [共通仕様の段7](engine-modules-v1.md#L520-L532)は iPhone 8〜15日。今回は同居・復旧と実機試験を含め1人で **11〜17作業日**。機材・署名準備待ちと Android 統合後の手戻りは別。

| 段 | 日数 | ここまでできたら次へ |
|---|---:|---|
| 0　最大の不確実性 | 2〜3 | 新規の Mac 環境で checkout と Homebrew を参照不可にし、外部前提と試作 ZIP だけで箱と遅れて出る材質を収集。既存署名で DLL 参照から AOT 化し、端末で両方を描く。暗黙の取得、DLL の不足、署名選択、初回画像、容量を記録。通らなければ分割を直す。 |
| 1　配布と復元 | 3〜4 | 同版の両製品部品を順序を変えて追加・修復・片方削除。破損、異版、余分なファイル、準備中断を拒否。準備後のオフライン復元、旧ゲームの dev と Mac release が通る。 |
| 2　場面と梱包 | 3〜5 | 標準・追加機能・複数場面を検査。後半だけの材質を意図的に外し、追加場面の失敗、未到達、古いパッケージも含め署名前に止める。修正後に全行成功し、代表画像を確認。 |
| 3　実機と復旧 | 3〜5 | 期限切れ・別チーム・未登録端末・転送失敗・交換中断で旧製品を保持。疑似秘密を混ぜた入力が拒否され、記録にも残らないことを確認。§6の実機試験まで通し、実測値に更新して提供一覧に載せる。Personal Team は成功確認まで未確認表示。 |

## 8　決めてほしいこと

| 判断 | お勧めと理由 |
|---|---|
| 入口と実機操作 | `release -Target ios-arm64` に統一し `-Run` の時だけ導入する。Mac の操作を保ち、端末の上書きを明示できる。 |
| 初版の対応範囲 | r174 の標準ゲームと確認済み JS 機能から始め、場面表の全行合格を必須にする。物理などの未対応は梱包前に知らせる。 |
| 無料チームの扱い | 既存署名を使う経路を先に提供し、無料チームは別に実証する。7日後の再導入と保存まで確認してから対応を明記する。 |
