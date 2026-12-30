# Mac で three.js のゲームを作り、配るためのモジュール v1

2026-12-30 ｜ 段2の実機報告あり・段3の Mac 実行待ち ｜ Apple Silicon、まず macOS 15 の実機を基準にする。Intel、Mac App Store、iPhone 製品は別工程。

**段3の現在地。** [進捗](../plans/engine-mac-module-stage3-progress.md)。段2は M3 で53段成功との報告。段3は手元用の `engine release` まで実装し、Windows で模擬導入と固定復元を確認。一般配布は段4の案。以下の容量は明記した実測以外は設計時の見積もり。

**コア。** [実行手順](../eng/mac/CORE.md)と[進捗](../plans/engine-mac-module-stage1-progress.md)。段0は Mac 担当から M3 で成功の報告あり。段1のコアは開発用 js-three のみ。製品の作成には段3の部品を追加する。開発は UseAppHost=false の CoreCLR で、.NET runtime pack は作成機の復元だけに使う。コアにはゲームの lock が参照する9件のうち8件を入れ、shaderc Native は導入時に別途照合する。生成・照合は既存の部品解決を使う Mac 専用 PowerShell から行う。Mac 用の固定素材は作成時に渡す。

**最初に取るエンジンの ZIP は一つ。** 約 **103 MB** の Mac 用コアで、回転する箱を開き、色を変えて保存すると、同じ窓に新しい絵が出る。エンジンのソース、Homebrew、別の Node.js は標準ゲームには不要とする。開発用の .NET と PowerShell、初回の shaderc は別途必要。何もない Mac ならここまでの通信は **約426 MB** を見込む。

| 使う人の目的 | 操作案 | 届くもの・見えるもの |
|---|---|---|
| 始める | ZIP を展開し、ターミナルで `/bin/sh ./install.sh` → `engine doctor` | 足りない道具と取得量を表示。導入後は Windows と同じ `engine` |
| 作って遊ぶ | `engine new js-three Lake` → `cd Lake` → `engine dev` | three.js r174、CoreCLR、libnode の窓。JS・HTML の保存で更新。構文エラーの間は前の画面で遊べる |
| 海を加える | `engine modules add ocean --source ~/Downloads` → `engine dev update` | 追加一式約 **2.6 MB** を取得済みのフォルダーから導入。作品には海とその依存だけを選ぶ。海の配置は作者が書く |
| 製品を作る | `engine modules add macos-arm64 --source ~/Downloads` → `engine release` | 約 **94 MB** の部品と Apple の開発ツールで NativeAOT の `Lake.app` を作り、起動確認。まず手元用 |
| 人に渡す | `engine release -Sign … -NotaryProfile …` | 配布者の Developer ID で署名し、Apple の公証後に ZIP 化。受け手は展開して初回の確認で「開く」。開発道具は不要 |
| 外す | `engine modules remove ocean` ／ `engine uninstall` | 作品からの選択解除と SDK の削除を分ける。作品、製品、セーブは残す |

**作る場所は Mac。** Windows から JS、ひな形、目録、検査を共用する。GitHub の Arm Mac で SDK を作り、別の空の Mac ジョブで ZIP から製品生成まで試す。窓、入力、更新、実際にダウンロードした製品の初回起動は実機で判定する。Windows 用 `addons` ZIP は本体のハッシュと結び付くため、同じ ID 群で Mac 用を梱包し直す。

**最初の一回は、製品の一番危ない所まで通す。** M3 の窓と再読込には実績がある。配布用の場所に移した libnode・shaderc・MoltenVK が、署名後に NativeAOT から読めるかは未確認。まず空の環境で箱一つをこの形にし、失敗箇所と実量を一回で採る。C# 作者向け `game-three` は後続。初版の選択肢は[末尾の3点](#choices)。

以下のコマンド、ファイル名の追加、日数は提案。現行と実績は[§4](#existing)、容量の測定方法は[§2](#sizes)。[モジュール仕様 §5・§8](engine-modules-v1.md)と[外部配布 v1](engine-distribution-v1.md)を前提にする。

---

## 1　開発者と遊ぶ人の手順

### 1.1　導入から削除まで

| 場面 | Windows と共通にすること | Mac で変えること |
|---|---|---|
| 導入 | 信頼する配布元の SHA-256 と外箱を照合。内側の ZIP、目録、各ファイルを照合して版ごとに並べる。再導入は同じ版を検査して再利用 | `install.bat` を `install.sh` に。既定 `~/Library/Application Support/LLMGameEngine/SDK`。arm64 のシェル・pwsh・dotnet を確認。Intel／Rosetta の混在ならネイティブで開き直す案内。PATH 変更は選択式。未設定なら絶対パスの呼出例を表示 |
| 前提 | `global.json` は .NET SDK **10.0.403** 固定。PowerShell 7.5 以上。取得前に版、容量、入手先、管理者権限の要否を表示 | 初期検証は arm64 の pwsh 7.6.6。既存の適合版を優先し、不足時だけ公式配布と照合してユーザー領域へ。MoltenVK は同梱。開発だけなら Xcode を要求しない設計。製品時に `xcrun --find clang` と macOS SDK、配布時に Xcode の notarytool・stapler を確認 |
| 作成 | `engine sdk`、`engine new js-three Lake`、`engine build`、`engine check`。生成後にフォルダーを移動しない | 新規は `current.json`、既存はゲームの相対 SDK ルートと固定ハッシュを先に確認。Mac 用の版に Windows ゲームを自動でつなぎ替えない。日本語・空白を含む親パスを試す |
| 開発 | `src/index.js` の箱の色を変えて保存。`engine dev status` の generation、saveToFrameMs、エラー位置で確認。`engine dev iterate -Capture shot.png`、`engine dev stop` | Cocoa の窓はメインスレッド。Retina のポイントと画素を区別。Cmd+Q、閉じる操作、ターミナルへ制御が戻ることも確認。C#・部品の変更は `dev update` で再ビルド |
| 追加・復元 | `engine modules list` → 同じ版の ZIP を用意 → `add ocean`。`--source` はフォルダーか ZIP。`engine modules restore --locked --source ~/Downloads` は既存の宣言と lock から機能を復元 | `addons` はダウンロード単位、`ocean` は作品の選択単位。`macos-arm64` は SDK に入れる出力先で、復元だけで取得しない。未導入なら必要量と追加コマンドを出す |
| 削除 | import や他の部品が使う間は解除を拒否。解除後も共有ファイルは残す | `uninstall` は導入版と影響を一覧表示。稼働中の版は停止を案内し、指定版の所有物だけ削除。最後の参照がなくなった部品と自身が設定した PATH 項目だけ整理。開発ツールや他版を消さない |

`doctor` は SDK・ツール、依存ファイル、GPU の結果を別欄に出す。GPU は実際の MoltenVK からデバイスを列挙し、描画不可なら原因と未実行項目を表示。導入・生成の検査を独立させる。空キャッシュの shaderc は導入時に取得し、固定した内容ハッシュで確認して専用ローカル feed に置く。持ち込みも同じ照合を行う。ネットもファイルもなければ名前、版、取得先を示し、新版の有効化前に止める。

### 1.2　製品と署名

開発と製品で JS の挙動をそろえるため、初版は両方 **libnode**。NativeAOT は C# 側の方式で、V8 の実行時コンパイルは残る。`engine release` はゲームの隣の新しい作業領域で組み、必須の `--self-test` と `--stats … --seconds 10`、正常終了を確認する。合格後だけ `deliverables/product/Lake.app` と版・対象・検査・署名状態を記した結果を確定。配布用 ZIP は配布検査を通ったときだけ別に出す。失敗時は前の製品とセーブを保持する。

| 配る側の指定 | 作るもの | ブラウザーで受け取った側の初回 |
|---|---|---|
| 証明書なし（既定） | ローカル用の ad hoc 署名。[Apple Silicon のコード署名要件](https://developer.apple.com/documentation/xcode/embedding-a-helper-tool-in-a-sandboxed-app)を満たすための処理。発行元の認証はない | 開発元や安全性を検証できず、開けない場合がある。一般配布可と表示しない |
| Developer ID Application だけ | 署名済み・未公証と明記。検査用 | 署名があっても公証を確認できず止まる場合がある |
| Developer ID Application ＋公証 | 推奨。配布者の証明書、タイムスタンプ、Hardened Runtime、公証チケット付きアプリを再 ZIP 化 | 展開してアプリケーションへ移しダブルクリック。通常はインターネットから取得したアプリを開くかの確認。管理設定、失効・破損等で止まれば配布元に確認 |

[Apple の初回警告](https://support.apple.com/ja-jp/102445)と[Developer ID の発行条件](https://developer.apple.com/help/glossary/developer-id-certificate/)に従う。厳密な文言は OS による。証明書は配布者が Apple Developer Program 等で取得。開発者向け SDK 自身の配布者とは別に扱う。隔離属性の一括削除や Gatekeeper の無効化を導入・配布手順に入れない。

1. `Contents/Info.plist` に固定の bundle ID、実行名、版、検証した最低 OS を記録。`MacOS/Player` に実行ファイル、`Frameworks/` に3 dylib、`Resources/` に src、js、node_modules、シェーダー、アイコンと第三者表示を置く。開発用ログ、鍵、キャッシュは除外。作業ディレクトリに依存させない。
2. `file`、`otool -L` と rpath を再帰確認。Homebrew、作者のホーム、ビルド先への依存は拒否。必要な install name の変更は署名前に済ませる。[内側から署名](https://developer.apple.com/library/archive/technotes/tn2206/_index.html)し、外部配布では非システム dylib と本体の Team ID をそろえる。[ライブラリ検証](https://developer.apple.com/documentation/bundleresources/entitlements/com.apple.security.cs.disable-library-validation)を既定で解除しない。主実行ファイルの [allow-jit](https://developer.apple.com/documentation/bundleresources/entitlements/com.apple.security.cs.allow-jit) は V8 用の候補。実機で必要性と十分性を測る。
3. `codesign --verify --deep --strict` と署名後の起動検査を行う。配布指定時だけ、外部送信の対象を示し、`ditto -c -k --keepParent` で固めて `xcrun notarytool submit … --keychain-profile … --wait`。Accepted のときだけ **.app に** `xcrun stapler staple` と `validate` を実施し、再 ZIP 化。別の場所に展開し署名と `spctl --assess --type execute` を再確認。拒否・通信失敗は記録し、手元用へ自動降格しない。秘密は Keychain に置き、目録・ログに入れない。[Apple の公証要件](https://developer.apple.com/documentation/security/notarizing-macos-software-before-distribution/)・[ZIP の扱い](https://developer.apple.com/documentation/security/customizing-the-notarization-workflow)。
4. 開発中の `.cache/js-dev-storage` と製品の `JsStorage.DefaultFolder`（LocalApplicationData 以下の `LLMGameEngine/Games/<StorageId>`）を分ける。公開後の StorageId を維持し、更新・再起動で読み戻す。署名済みアプリ内には書かない。

<a id="sizes"></a>
## 2　最初の ZIP と追加分

### 2.1　配布単位

| ZIP 案 | 中身 | 転送量の目安 |
|---|---|---:|
| `engine-sdk-<id>-macos-arm64.zip` | `install.sh`、`bin/engine`、共通 ps1、案内、`distribution.json`、内側 ZIP（EngineSdk と links.json）。r174 一式、標準ページ、共有 IL、生成器、固定シェーダー、Mac 用 feed と MoltenVK | 103.14 MB |
| `addons-<id>-macos-arm64.zip` | 機能 JS、物理の DLL・XML 3組、module.json。最初の機能追加時に一式を入れる。許諾文はコアに同梱 | Windows 模擬約0.70 MB、Mac 未測定 |
| `macos-arm64-<id>.zip` | `components/macos-arm64-<本体目録sha16>/` 内の NativeAOT 3件、追加の復元入力4件、.app 組立・署名の道具、ひな形、許諾文。コアの IL と dylib は再送しない | Windows 模擬約93.91 MB |
| 後続 | `ios-arm64` は別。Windows の `csharp`、`windows-native`、`csharp-web` は Mac の依存にしない | 未算定 |

共通に保つのは `eng/modules/js.json` の論理 ID と `check.cjs` が生成する依存、r174、JS ソース、HTML、共通の生成・照合処理、適合する NuGet と素材。固定シェーダーは契約と内容を比較し、同じものだけ共有。DLL は Mac 用で出力し、CoreCLR と NativeAOT で同じ SHA-256 の IL だけを `links.json` で再利用する。Mac 専用は起動・導入、RID 別の設定、libnode、ランタイム、MoltenVK、製品ツール。Windows の MSVC、Windows SDK CPP、独自 libnode、C# 用 Slang 一式は入れない。

**段3の製品用。** `engine release [-Project folder] [-Deliver deliverables] [-Include src/path] [--source folder-or-zip]`。版ごとの EngineSdk と同じ階層に部品を置く。初回は addons と同じ場所から取得する。ゲームの [macos.json](../eng/mac/core/README.md) は省略可。bundle ID を StorageId として固定し、通常の起動時に保存する。既定は macOS 15.0、手元用 ad hoc。出力先で候補を署名し、自己検査と10秒の統計、署名と内容の再照合後に product、delivery.json、stats.json、summary.txt を交換する。

**段2の開発用。** `engine modules list|add|remove|restore` と短縮形 `engine list|add|remove|restore`。復元は常に宣言・lock を照合する。初回は導入元と親を順に探すか、`--source` で ZIP／フォルダーを指定する。取得の自動通信はない。ZIP の版・対象・本体・内容を確認して版内の `EngineSdk/addons` に一括設置。33件からゲームに選んだ JS と依存だけをコピーする。既存の Physics と Session は本体に残し、`physics` 選択時だけ Js.Physics、SoftStep、Numerics.Deterministic を参照して登録する。compute、offload、ecs、ecs-fast、変換器、製品用の部品は対象外。

**既存の Windows addons ZIP はそのまま使えない。** `eng/package-engine-sdk.ps1` が `module.json` に id・pack・binarySdkJsonSha256 を書き、`eng/distribution/modules.ps1` が3つとも検査する。実物には TypeScript、7本の ps1 のほか、Fast／SoftStep／Offload／Physics 等の DLL 8本がある。Mac の本体は RID・ファイルが変わり、同一 commit でもハッシュが変わる。検査を保って再梱包する。`ocean.js` が読む `distort.js` と `haze.js` は従来の依存解決を使う。`three/addons/…` は r174 に付く別物でコアに残る。

### 2.2　見積もりを再計算する

1 MB は 1,000,000 B。指示書の Windows 成功例（実行 `52678510703`）はコア 102、addons 2.6、csharp 119、windows-native 255、csharp-web 49 MB。以下は**内訳を開けた別の Windows 配布物** `artifacts/engine-package-hosted/zip/engine-sdk-package/` の `20261230-024515-539c3ab` が基準。SDK の版、C# の構成は異なる。外箱の残りを固定し、再圧縮しない nupkg と追加する dylib を差し替えた試算。

| 加減するもの | バイト | 根拠 |
|---|---:|---|
| Windows コア外箱 | 102,234,195 | 手元の ZIP、内側に nupkg 10個 |
| Windows 独自 libnode と Runtime を引く | −41,829,493 −39,979,900 | 内側の `packages/` 実測。残り8個を維持する仮定 |
| [Mac libnode 26.3.27](https://www.nuget.org/packages/Microsoft.JavaScript.LibNode.osx-arm64/26.3.27) と [Runtime 10.0.14](https://www.nuget.org/packages/Microsoft.NETCore.App.Runtime.osx-arm64/10.0.14) | ＋42,644,156 ＋36,692,512 | NuGet 公式 v3-flatcontainer の HEAD、HTTP 200 |
| [MoltenVK 1.4.2](https://github.com/KhronosGroup/MoltenVK/releases/tag/v1.4.2) と LICENSE | ＋3,378,033 ＋3,938 | 通常版 `MoltenVK-macos.tar` の配布 SHA-256 照合後、`dynamic/dylib/macOS/libMoltenVK.dylib` と LICENSE をメモリ上で Deflate Optimal 圧縮 |
| **コア試算** | **103,143,441** | 内側 ZIP の展開相当は約134 MB、重複をすべてコピーすると約172 MB。NuGet 展開、ツール、ゲーム別出力を除く |
| 初回だけ別取得 | ＋21,247,781 | 手元の `Silk.NET.Shaderc.Native 2.23.0` nupkg。`runtimes/osx-arm64/native/libshaderc_shared.dylib` の存在を確認 |
| 必要な場合の前提 | ＋230,759,804 ＋70,604,356 | [dotnet-sdk-10.0.403-osx-arm64.tar.gz](https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.403/dotnet-sdk-10.0.403-osx-arm64.tar.gz) の Content-Range と [PowerShell 7.6.6 arm64](https://github.com/PowerShell/PowerShell/releases/tag/v7.6.6) の Content-Length |

**前提ありで124.39 MB、両方なしで425.76 MB**。初回の shaderc 取得を含む。Apple の開発道具、作品の npm 依存は別。Mac の空環境で SDK 付属の apphost が使えず `Microsoft.NETCore.App.Host.osx-arm64 10.0.14` が必要ならさらに 4.98 MB。addons の比較元は 2,562,790 B、内側のファイル長の和 11,626,280 B。Mac 用の再生成、削る補助ツール、署名、ZIP ヘッダーの差を含まない。展開試算の基準は Windows 内側 ZIP の非圧縮長合計 125,777,529 B、全パス復元時は目録自身を含め 163,262,085 B。MoltenVK は展開 10,925,552 B ＋ LICENSE 11,358 B。

製品用は NuGet 同方式で [Microsoft.DotNet.ILCompiler](https://www.nuget.org/packages/Microsoft.DotNet.ILCompiler/10.0.14) 94,986 ＋ [runtime.osx-arm64.Microsoft.DotNet.ILCompiler](https://www.nuget.org/packages/runtime.osx-arm64.Microsoft.DotNet.ILCompiler/10.0.14) 12,376,851 ＋ [Microsoft.NETCore.App.Runtime.NativeAOT.osx-arm64](https://www.nuget.org/packages/Microsoft.NETCore.App.Runtime.NativeAOT.osx-arm64/10.0.14) 25,696,135 ＝ **38,167,972 B**（10.0.14）。段3では空のローカル feed から復元するため、ILLink.Tasks、NETCore.App.Host、NETCore.App.Runtime、AspNetCore.App.Runtime の計55,622,738 B も製品部品に含める。Windows 版の約255 MB 中、Windows SDK CPP 2個だけで約214 MB を占める。Mac のリンカーと SDK は Apple 側の前提に移る。配布準備では [NativeAOT の前提](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/)に合わせて Xcode Command Line Tools を確認する。

**遊ぶ人の ZIP は別勘定。** 未加工の libnode、shaderc、MoltenVK の3本だけで展開 134,849,984 ＋ 9,467,000 ＋ 10,925,552 ＝ 155.24 MB、各圧縮長の合計 48.41 MB。実行ファイル、JS、素材、署名等を加えた製品量は未測定。配布前に、各第三者の再配布条件、LICENSE・NOTICE（Mac libnode に両方あり）を現物に合わせて点検する。サイズ照会は lock の成立や配布可否の確認を兼ねない。

## 3　コマンドをどう動かすか

| 選択 | 利点と費用 | 判断 |
|---|---|---|
| **薄い sh ＋ PowerShell 7 共通** | `install.sh` が前提をそろえ、`bin/engine` が固定 pwsh へ引数配列を渡す。版選択、lock、照合、診断を共用。初回最大約71 MB 増 | **推奨**。[Microsoft の arm64 配布](https://learn.microsoft.com/en-us/powershell/scripting/install/install-powershell-on-macos)を使う。Windows も同じ分岐を試験できる |
| sh へ移植 | pwsh 不要。JSON、排他、署名以外の検査・復元まで別実装。Mac 標準シェルと GNU コマンドの差も管理 | 起動と Apple コマンド呼出しに限定 |
| .NET CLI に集約 | 型と検査を一本化できる。.NET 導入前の入口は別途必要。既存 ps1 を内部で呼ぶ間は pwsh も残る | 将来、両 OS の配布器をまとめて改修するときに再評価 |

**直す量。** `win-x64|windows-native|\.exe|WindowStyle|Windows_NT` の静的検索で `eng/binary-sdk/*.ps1` 21本、`eng/private/sdk-*.ps1` 5本に該当。全体の移植件数ではない。初版は下表を中心に既存スクリプト約15〜20本、生成器・実行時の C# 約8〜12ファイル、別に小さな sh、配布用ひな形、lock 群、CI を見込む。作業日数は§7。未対応のコマンドは一覧から外し、明示指定には対象と理由を返す。

| 境界・主なファイル | 変更 |
|---|---|
| `eng/distribution/{install,engine,modules}.ps1` | Windows 5.1、winget、レジストリと Vulkan DLL 検出を分離。`[IO.Path]::PathSeparator`、`Join-Path`、実行権、実パスを使用。Windows の80文字制限を持ち込まない。ゲームから任意のスクリプトを起動しない |
| `eng/binary-sdk/{dotnet-host,dev-game,dev-js}.ps1` | `dotnet.exe` 探索を変更。JS は `dev-game.ps1` から早期に分岐するので、後段の `net10.0/win-x64` 検査は直接の障害ではない。`dev-js.ps1` で `kernel32.dll` のハンドル操作と `-WindowStyle Hidden` を分離。Mac は引数を連結せず起動し、標準入出力を端末から切り離しログへ。PID と開始時刻、終了要求、ページ初期化の応答を確認 |
| `eng/binary-sdk/{new-game,game-modules,sdk-components,build-game,check-game,run-game}.ps1` | 既定ターゲット、許可リスト、feed、ドライバー、起動名を同じ対象表から選ぶ。`nativeaot-toolchain.ps1` の vswhere、`.exe`、Windows の launcher 制約を Mac で呼ばない。compute・npm・シェーダー収集用の子起動も対象 |
| `eng/distribution/engine.ps1` の JS release | 現在ここで Windows の exe を直接検査する。共通の検査・記録と Mac 専用の組立・署名を分離。C# 用 `release-game.ps1` の移植を初版に含めない |

**固定する組。** 表示する部品 ID は `macos-arm64`、.NET RID は `osx-arm64`、開発ターゲットは `osx-arm64-dev` と区別。Mac の `binary-sdk.json` は配布 v2 の専用組（runtimeIdentifier=osx-arm64、browser=false、components は macos-arm64 のみ、初版 profile は js-three-v1）。Windows v1/v2 の許可組を保持し、任意の組合せを許さない。`distribution.json` に host と対象別の部品情報を追加し、旧 `windowsNative` を保持。Mac の目録を Windows ストアに上書きしない。

- `eng/binary-sdk/game-modules.ps1` の作成時・検査時を同時に替え、既定の targets を開発と Mac 製品にする。両方 libnode、既存5登録を維持。`web-js` は静的出力を別途通した版だけ宣言する。機能ごとにその対象で利用できる実装を列挙し、未検証のツールやテンプレートを一式の導入だけで有効にしない。ゲームの宣言と lock が固定する直接・推移依存、SDK・目録・各ファイルの hash を維持。製品ツールの実体は release 時だけ要求。ゲーム固有の選択を共有 SDK に書かない。
- 取得量、ZIP と展開後のファイル名・長さ・hash、ホスト、版、部品を確認。絶対パス、親参照、外向きリンク、大文字小文字・Unicode 正規化での衝突、余分なファイルを拒否。実行権は検証済み一覧から復元。`links.json` は同一配布単位内で復元し、不可ならコピー。署名や編集対象は常に独立コピー。
- 排他下で一時領域を検査し、pack 全件か未導入のどちらかにする。中断時は旧構成に復旧し、最後に current、ゲームの宣言・lock をそれぞれ確定。破損した版、異なるホスト、必要機能漏れでは対象と再取得方法を返し、旧ゲームを自動移行しない。

<a id="existing"></a>
## 4　動いた範囲と、配布までの不足

調査対象は `artifacts/worktrees/engine-hosted`、`codex/engine-mac-module`。指示書の `23b69f66` の次のマージ `8fb8d8c7`（調査時の HEAD と origin/engine）で確認。二つの配布仕様は同じ。JS の所属表と Web 出力等に差があるので、配布時は同じ commit から全目録を再生成する。以下のパスは同 worktree 基準。

| 実績・現物 | 到達点と不足 |
|---|---|
| [Mac の記録](../plans/engine-mac-port-progress.md) 12/19〜30、`src/Engine.Platform.Windows/GameWindow.Mac.cs`、`src/Engine.Js.Game/JsGame.cs` | Apple M3、macOS 15、MoltenVK 1.4.2。CAMetalLayer、RendererDevice、入力イベント、窓の変更・終了、再読込の成功→失敗時の旧画面→復帰。人の入力、IME、全機種、新しい配布 ZIP の検証は残る |
| `src/Engine.Rendering/MacCoreGraphics.cs`、`src/Engine.Js/JsFontOutlines.Mac.cs`、`src/Engine.Js/JsPageRuntime.cs` | ImageIO、CoreText、Node と .NET の信号競合対策がある。Windows のフォントとの差あり。12/30 に半精度 HDR の画像比較も記録。今回のソースでの再試験はしていない |
| [iOS 進捗](../plans/engine-ios-port-progress.md) 段1、6-3、6-4 | Mac の C# SceneWindow は CoreCLR／NativeAOT 各12回の自己検査、資源回収と画像5枚一致。Mac の JavaScriptCore＋NativeAOT で iPhone 向け JS の単体実行も成功。Mac 製品用 **libnode＋NativeAOT＋署名済み .app** はこの二例から保証できない |
| `src/Engine.Js/Engine.Js.csproj`、`JsWebGl2Host.cs` | Windows は独自 `Engine.LibNode.win-x64 26.15.0-pc.1`。Mac は `Microsoft.JavaScript.LibNode.osx-arm64 26.3.27`、NodeApi 0.9.47。`Bundle` 指定時は JavaScriptCore。Windows 独自版のメモリ特性は Mac に外挿しない |
| `src/Engine.Rendering.Vulkan/SystemVulkanContext.cs`、`src/Engine.Rendering.WebGL2/ShaderCompiler.cs`、`JsGame.cs`、`JsPageRuntime.cs` | MoltenVK は実行ファイル側→Homebrew の順。shaderc、libnode、HTML、import.cjs、shaders 等も BaseDirectory 前提。開発の平置きと .app でネイティブライブラリ・読取資源・書込先の3ルートを切り替える。`JsCompute.cs` と `JsPackages.cs` も点検。製品の欠品を端末のインストールで補わない |
| [12/23 の記録](../plans/mac-iphone-check-2026-12-23.md)、`assets/templates/game-three/sdk-template.json`、`src/Engine.Gameplay.SdkGenerator/GameSkeletonTemplate.cs`、`src/Engine.Rendering.Live/ThreeImageCook.cs` | **game-three は初版に含めない。** Windows 限定検査での停止記録に加え、現在も win-x64、Windows Forward の skeleton、PNG/JPEG Cook の WIC 制約がある。停止した検査の正確な特定は未実施。C# 制作・Cook・開発ホストを移植してから追加。内部で C# を使う js-three は先行できる |

### 4.1　lock を用途別に分ける

| 用途 | いまあるもの | Mac 配布で必要なもの |
|---|---|---|
| ソースから普通にビルド | `packages.osx-arm64.lock.json` は28件（eng/ios の3件を含む）。Js.Game、Js、Js.Ecs、Rendering.WebGL2、SdkGenerator、Samples.ThreeJs 等 | 後述の別用途に流用しない。SoftStep、同 Session／Fast にはこの名前の lock がない。参照が増える構成は依存先を含め点検 |
| ソースから NativeAOT | `packages.osx-arm64-native.lock.json` は12件。Samples.SceneWindow とその依存群。`eng/mac/publish-native.sh` は osx-arm64 専用で、入口の欠品を拒否 | Samples.ThreeJs、Js.Game、Js、Js.Ecs、Rendering.WebGL2 には同名の native lock がない。試作でソース参照する構成にはその構成専用の lock を作る |
| SDK の共有 IL 参照 | `eng/private/sdk-js.ps1` は4プロジェクトで Windows 用 `packages.sdk-js.lock.json` を読み、`sdk-fast-soft.ps1` は6プロジェクトから8 DLL を作る。`eng/mac/sdk-add-js-extras.sh` は手製 SDK に一時 lock・非固定 restore で補う | `EngineSdkLibraries` 指定の依存はソース参照時と違う。`Directory.Build.targets` の非 Windows 共通名と衝突させず、例 `packages.sdk-js.osx-arm64.lock.json` を各参照先で明示。scene-window の共有 IL と generator 側も実際のプロパティで確定 |
| 生成ゲーム | `BinarySdkBinding.cs` の `packages.binary-{coreclr,nativeaot}.lock.json`、`build-game.ps1` の初回生成・製品用キャッシュ | Mac は RID・方式別の名前とキャッシュに分離。標準ゲームの2方式を配布作成時に生成・検査し、新規時に対応する固定入力を渡す。アドオンで依存が変わる組も検証。通常の導入・製品化は locked。新しい依存の採用時だけ差分を確認して更新 |

調査は `rg --files -g 'packages.osx-arm64*.lock.json'` と各 project／scripts の照合。ファイルがあるだけで現行ソースの restore 成功とは判定しない。NuGet は欠けた lock を新規作成し得るので、想定ファイルを先に列挙し、欠落・別 RID・復元後の書換を拒否。`downloadDependencies` に入る runtime pack は別に、版、入手元、長さ、内容ハッシュを `framework-downloads.json` の対象別一覧で検査する。

### 4.2　SDK 作成側に残る Windows 固定

| 場所 | 直す内容 |
|---|---|
| `eng/export-binary-sdk.ps1`、`eng/private/sdk-{build,generation,js,fast-soft,notices}.ps1` | dotnet.exe、win-x64 の出力・キャッシュ鍵、framework 4件固定、生成 props、libnode・許諾文を対象別に。Mac は js-three に必要な共有 IL、JS、固定シェーダー、生成器と選択機能だけを作る。全 C# Cook や browser のビルドを前提にしない |
| `assets/templates/js-three/sdk-template.json`、`src/Engine.Gameplay.SdkGenerator/{JsTemplate,BinarySdkBinding}.cs` | schema 37 の runtime 検査、manifest の RID と部品列、生成 csproj、NuGet.Config、README をそろえる。`sdk-js.ps1` が作る NuGet.js.Config と NativeAOT 用の派生設定にも同じローカル feed を使う。Windows 用 CPP と macOS の参照を混ぜない |
| `eng/modules/{owners.json,check.cjs}`、`eng/private/binary-sdk-layout.ps1`、`eng/{publish-engine-sdk,package-engine-sdk}.ps1` | Windows 部品必須、他は Web とする分岐を対象表へ。Mac 用所有者、配布名、検証対象、パス検査に `/Users/`・CI 作業ルートを追加。既存の全件照合、固定 shader 契約、秘密・除外物検査、容量上限を維持。公開 SDK の形式と外部分割 v2 を区別する |

## 5　どこで作り、どこまで試すか

**Windows で共通部分の開発と仮梱包は進められる。正式な Mac SDK は Arm Mac で一貫して作る。** ZIP の大部分を占める固定 nupkg は Windows でも取得・照合できる。一方、OS 条件を持つプロジェクトやネイティブ実行があり、RID だけ替えて全工程が通る根拠はない。[Microsoft の NativeAOT クロスコンパイル条件](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/cross-compile)でも OS をまたぐ最終リンクはサポートされない。

| 場所 | 担当と合格条件 |
|---|---|
| Windows | 共通コード、対象表、代表テンプレートと依存表、ZIP・ハッシュ、偽の異版／欠品／破損拒否、Windows 旧版の回帰。Mac の実行確認は計上しない |
| GitHub 標準 `macos-15` | [公式の機種表](https://docs.github.com/en/actions/reference/runners/github-hosted-runners)は arm64 M1、3 CPU、7 GB RAM、14 GB SSD。新規 VM で生成、復元、リンク、梱包、ad hoc 署名と静的検査を試せる。空きとピークを記録し並列を抑える。固定 UDID はない。標準機での Metal・窓の動作は仕様表から保証できない |
| 必要時の `macos-15-xlarge` | [公式の大型機表](https://docs.github.com/en/actions/reference/runners/larger-runners)は arm64 M2、5 CPU、GPU アクセラレーション8コア、14 GB RAM、14 GB SSD。利用枠・費用を確認して選択。MoltenVK の列挙と実描画を別々に試す。GPU 記載だけで表示成功にしない |
| 人が使う Apple Silicon Mac | SDK の実ダウンロード、Finder 起動、実ディスプレイの窓・入力・音、保存更新、終了・再起動を判定。別環境で署名・公証済み ZIP を受け取り、開発環境に依存しないことを確かめる |

[Windows の workflow](../.github/workflows/sdk-release.yml)に倣って、Mac では次のジョブを分ける。既存 workflow は Windows 用で、Mac での成否は未測定。

1. **作成機だけ checkout。** コミットと runner image、Xcode、.NET、pwsh、目録検査用 Node 22 以降、必要な固定 Slang 2026.19、MoltenVK 等の版・hash を記録。空の NuGet・工具 cache から依存の全取得を先に確認。GPU 問合せを不要な工程へ持ち込まない。必要な実描画は専用工程へ。SDK の版、検査記録、外箱と部品を渡す。
2. **別 VM にリポジトリを置かない。** 新しい HOME・NuGet・作業先でランナー既設の Node、brew、旧 SDK、共有キャッシュに頼らず、参照先を記録。ZIP だけで再導入、作成、CoreCLR、機能追加、NativeAOT、.app の依存と署名の検査、破損拒否、削除まで。取得完了後はローカル feed のみで再現。GPU 不在では生成までを記録し、`engine release` の起動検査を通過扱いにしない。
3. **実機結果と同じ ZIP の hash を照合。** 配布者の署名鍵は通常ジョブへ渡さない。公証を含む検査は権限を限定した配布機で行う。未検証の成果物は候補のままにする。

Windows の教訓は、見本作成時の GPU 依存と `Microsoft.DotNet.ILCompiler.LLVM 10.0.0-rc.1.26357.1` 欠落（共通 root の `artifacts/engine-package-hosted/report.md`、`run3/run.log`）。後者は Web 用。Mac の NativeAOT 3件とは別であり、作成前に実際の取得元とバイト数を検査する。


## 6　iPhone 用に今決める境界

| Mac でも使うもの | 今分けておくもの |
|---|---|
| SDK の版、部品の取得・照合、ゲームの宣言、素材・JS・依存の一覧、許諾文、検査結果と失敗時の旧版保持 | 開発ホスト `osx-arm64`、出力先 `macos-arm64`／将来の `ios-arm64`、JS 実行系、シェーダーの不足時方針を別項目にし、lock と cache に含める。iPhone 用を加えても Mac 開発の実行系を切り替えない |
| Mac 上のページ実行、場面・入力列・query・フレーム数と出力の記録、画像確認 | Mac は libnode＋shaderc。iPhone は JavaScriptCore 用に束ね、Mac で全場面分を収集・変換して `shaders.pkg` だけで再走。欠落は該当場面と `JS_SHADER_MISSING` を示して停止。iPhone に libnode・shaderc・Slang を入れない |
| ツールの固定、コード・読取資源・保存先の分離、bundle ID と StorageId の安定性 | `eng/ios/setup.sh` と `workload.json` の別 .NET、Xcode 26.3、iOS workload 26.2.10233、iOS 用 MoltenVK.framework、端末署名・プロファイルとプライバシー申告は iPhone 部品だけ。Mac の Developer ID・公証を流用しない |

[既存 iPhone SDK](../eng/ios/sdk/README.md) は C# 用で、ソースなしビルドの実績がある。JS は [build-js-game-package.sh](../eng/ios/build-js-game-package.sh) が checkout 内の `src/Engine.Js/bundle/bundle.mjs`、tools、固定シェーダー等を読み、`eng/ios/js-game-tool/JsGameTool.props` に ProjectReference がある。将来は収集器を Mac ホスト用バイナリと同梱データにして、ゲーム独自の C# だけを検証済み DLL に対してコンパイルできる形にする。iPhone への転送と実機判定は今回の Mac 版に持ち込まない。

## 7　実装の順番と終了条件

### 最初の Mac 担当者は一回だけ起動する

**次の実装で用意する試験入口案** `/bin/sh eng/mac/probe-js-app.sh --out <新規の結果先>`。既存コマンドではない。目的は、標準ゲームが **空の復元先から、同じ JS を使う署名済みの窓まで** 進むかを一回で切り分けること。完全なインストーラーを作る前に行う。

1. 準備側が最小の配布候補を作る。scene-window 共有 IL、JS 4 DLL、箱のページと起動用プロジェクト、必要な props、固定シェーダー、feed、3 dylib の入力を収める。製造工程だけが checkout を使い、試す側は別ディレクトリで候補以外へのソース参照を禁止。版、実際に使った道具、空キャッシュから取得した全件と hash を保存。初回 lock 候補は隔離先に出し、同じ実行内で空の別 cache に locked 復元。既存 lock を更新しない。
2. CoreCLR の開発窓で箱の色を編集 → 構文エラー → 修復を自動で行い、世代、画像、失敗時の旧画面、復帰、終了を記録。続いて同じ入力で NativeAOT を発行。どこかで止まっても独立するライブラリの照合・GPU 列挙・容量採取は続ける。
3. 平置き実行と .app 移動後を比較。brew を参照できない条件で3本のロード元を記録し、ad hoc 署名、さらに Hardened Runtime と最小 JIT 権限の候補で試す。事前に使える配布証明書があれば同じ試験をその署名でも行う。証明書がなければ Developer ID 検査は未実施。自動で公証送信しない。
4. 一つの結果 JSON に各段の成否・未実施理由、OS・チップ・版、lock 差分、所要時間、ZIP／展開量、dylib 依存、署名と終了状態を残す。代表画像と失敗原本を添える。平置きまでならパス・署名の差、AOT だけ失敗ならリンク・トリミング・Node 連携を先に直す。V8 が Hardened Runtime で動かなければ権限を広く解除せず、JavaScriptCore 方式の import・速度・事前収集の差を別途評価する。

### 段階別の見積もり

| 順・担当1人の目安 | Windows で先に確かめること | Mac での終了条件 |
|---|---|---|
| 0　上記試験 1〜2日 | 内容表、取得元、隔離先、判定と未実施の区別 | 実機一回で開発・AOT・配置・署名のどこが障害か、必要な追加物と量が分かる |
| 1　固定 SDK とコア 2〜4日 | RID 別の生成・検証、別版と欠品の拒否、Windows 旧版 | 作成 VM と空の導入 VM でソースなし生成と locked build、再導入。実機で初回ダウンロード、開発窓、保存失敗と回復 |
| 2　機能追加 1〜2日 | ownership、`ocean → distort,haze`、使用中の削除拒否、lock の復元 | Mac 用 addons を再生成。空のゲームに追加して import・表示、解除、復元。Physics 等の DLL 依存も代表1件。中断・破損で旧選択を保持 |
| 3　製品部品 2〜3日 | 部品なし・異版・偽の成功記録を拒否、配置表 | Mac VM でリンクと組立。実機で開発時と同じ作品の .app を動かし、自己検査、10秒 stats、再起動・保存、正常終了と資源回収。不合格なら旧製品保持 |
| 4　配布確認 1〜3日 | 記録の照合、秘密と絶対パスの検査 | 配布機で署名・公証。別の実機環境でブラウザー取得、初回確認、開発道具なしの起動、入力・音・終了。SDK 削除後にも製品とセーブが残る |

合計 **7〜14人日**。既存の窓・JS 実行・部品解決を使い、§3 の変更範囲と§4 の不足を埋める場合。従来の Mac 6〜12日案に、署名・公証と別環境での配布確認を明示した。機材・証明書の用意、審査待ち、実行系の変更、C# 作者向けや iPhone 実装は含まない。段0で見直す。描画確認は同じ入力・時刻・解像度の近景、全景、短い移動で行い、機能確認と画質・長期性能の受理を分ける。

<a id="choices"></a>
## 8　利用者が選ぶこと

| 選択 | おすすめ | 選択を変える理由 |
|---|---|---|
| 最初に扱うゲーム | **Apple Silicon の js-three に絞る** | 既存の C# 作品が最優先なら game-three の Cook・ホスト移植を別工程として先行する |
| コマンドの前提 | **PowerShell 7 を共用** | 初回の約71 MB と前提管理を避けたい場合は .NET CLI 化の工期を別に見込む |
| 初版でどこまで配るか | **手元用を先に通し、一般配布は Developer ID と公証まで確認してから** | 内部試遊だけなら段3で区切り、外部向け ZIP を発行しない |
