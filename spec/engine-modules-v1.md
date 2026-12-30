# エンジンのコア、アドオン、ビルド先のモジュール v1

2026-12-30 ｜ 第1段階の設計案 ｜ 対象ソース `d0e7de24` ｜ 容量の基準 `20261229-224513-c650dc4`

## 1　最初に届くもの

**Windows では「コア」一つで、three.js の標準ゲームを開き、回転する箱の色を変えて保存すると、その場で画面に反映されるようにする。** その後は「ゲームに何を足すか」と「どこに出すか」を別々に選ぶ。公式の three.js r174 は今の SDK に収録した一式を保つ。主入口は `js-three`、C# で作りたいときは `csharp`（コアから約81 MB追加）を入れて `game-three` などを選ぶ。

| 利用者がしたいこと | 選ぶもの（名称は案） | 追加の目安 |
|---|---|---:|
| Windows で作り始める | 必須の `core`。共通部分と Windows 開発用ホストを一緒に取得 | **ZIP 102.18 MB**、初回 shaderc 21.25 MB |
| 髪を揺らす、海を出す、敵を動かす | `cloth`、`ocean`、`brain` など。必要な下位機能も一緒に表示 | JS 圧縮で約47／25／41 kB（§4） |
| Windows の配布用 exe を作る | `windows-native`。普段の窓と CoreCLR ビルドはコアで可能 | 約255 MB ＋ PC 側の C++ ツール |
| Web に出す | `web-js` は静的書き出し。C# の `web-wasm`、確認用の `web-check` は別 | 書き出しスクリプトは約7 kB、Wasm は約48 MB から |
| Mac、iPhone に出す | `macos-arm64`、`ios-arm64` を Mac 側に入れる | 共通配布は未整備。現物と見積根拠は §5 |

**最初の変更は Windows 製品用の 255 MB を外部 ZIP から分ける。** すでに独立した部品で、使う時に照合する入口もある。元の一括版を並行して作れる。次に C# 用の Slang、開発ホスト、API 索引などを外す。JS の移動や C# のクラス分割はその後でよい。髪や海など選択式にできる JS 49 本を全部まとめても圧縮後は約0.46 MB。ここを先に切っても初回の負担はほとんど減らない。

| 同じ公開版のファイルで比べた範囲 | 展開後（同一内容は1回） | 比較用 ZIP |
|---|---:|---:|
| 公開 SDK 本体。今回はブラウザ入り。共有部品を含めない | 407.65 MB | 217.97 MB |
| 推奨コア。r174 一式と npm 読み込みを維持 | **125.69 MB** | **102.18 MB** |
| 標準ページに絞った試算。r174 は5ファイルだけ | 117.97 MB | 100.04 MB |

本体同士で ZIP は **115.79 MB（53%）減**。推奨案は初回の shaderc 込みで取得約 **123.43 MB**、展開後のファイルと shaderc の nupkg を合わせて約146.94 MB。PowerShell、.NET SDK、ドライバー、ゲームごとの追加物は別。ZIP は現物を選んでメモリ上で圧縮した比較値。導入器や新しい目録まで含む最終サイズと、この構成での起動は未確認。

**旧ゲームはそのまま置く。** 版を替えるときだけ旧 import と C# の登録を調べ、差分と必要量を見せる。移行後も旧相対 import と新しい名前で同じファイルを読み込めるようにする。機能、版、対象、実行方法をゲームで固定し、足りなければファイル名、行、追加コマンドを返す。取得先は未定のまま、フォルダーからも同じ検査で入れられる。

[判断基準](#principles) ・ [容量と SDK 一覧](#inventory) ・ [全 JS と C#](#files) ・ [ビルド先](#targets) ・ [操作と固定](#usage) ・ [移行](#upgrade) ・ [実装順](#steps) ・ [選択事項](#choices)

---

<a id="principles"></a>
## 2　置き場所を決める順番

1. **何も追加していない標準ページを作成、起動、編集、保存、再表示するために要るか。** 必要なら `core`。入力、HTML の表示、ストレージ、エラーの位置、失敗した再読込の後も前のページで遊べることまで含む。機能を使わなくても必要になる契約やライセンス文もここに付ける。特定 OS の実装は `host/win-x64` などに置き、コアの取得時に今の PC 用の一つだけを選ぶ。
2. **出力先を選ぶことで初めて要るか。** 変換器、リンカー、対象用ランタイム、署名の準備、書き出しとその検査は `platforms/<id>`。開発機と出力先の組を明記する。Windows でウィンドウを出すことは開発用ホストの仕事。NativeAOT で配布することは製品用モジュールの仕事。
3. **作品が選ぶ機能か。** `addons/<id>`。JS、C#、シェーダー、データ、使い方、依存、対象別の実装を同じ ID で束ねる。通常はゲーム単位で有効化する。例として髪は `cloth` の `Sway`、車は `physics` の `RaycastVehicle`／`RigidVehicle`。すでにある実装に複数の検索語を付ける。
4. **作る人だけが使うか。** C# の制作一式、開発の高速化、変換、検査、サンプル、詳しい資料は任意の `authoring/<id>`。利用者の一覧では「制作ツール」と表示。製品には必要な結果だけを入れる。複数の機能で使う大きな依存（Slang、TypeScript 等）は内部の共有部品にし、一度だけ取得する。Visual Studio や Xcode は PC の前提欄に出す。

**保守側の規則。** 最初は `eng/modules/` に上の区分ごとの目録を置き、既存パスを所有者に対応付ける。例は `eng/modules/addons/cloth.json`。新規の独立実装は `src/Engine.Js.Addons.Cloth/` のように JS と C# を近くに置ける。現在の `src/Engine.Js.Game/js` 等をまとめて改名しない。目録を出発点に SDK の出力、製品内の相対位置、公開名、ドキュメント、検査を生成する。

- コアから任意機能への必須参照を禁止する。必要な共通型や登録口だけを下層に置く。アドオン間の必須依存は循環なし。内部のファイル同士の相互参照は一単位に閉じる。未分類、新規パスの衝突、対象別の実装漏れは出荷前に止める。
- 1ファイルの論理所有者は一つ。例として `Engine.Js.Game.dll` に同居する機能は現段階では DLL ごとコアに計上し、アドオンを外すとその分だけ DLL が小さくなるとは見込まない。共用するバイトは SHA-256 で再利用できても名前と参照先は保持する。
- **例・近景のモミ。** `artifacts/campfire-near-look/src/fir-boughs.js` は `three` と、ゲーム内の `camp.js` の `randoms`、`woodland.js` の `Shape`・テクスチャ生成等に依存する。共通化するときは乱数の種、枝形状、材質の入力を独立させ、作品の配置とキャンプ固有処理はゲームに残す。`addons/fir` に見本と近景・全景・移動の確認を付ける。火や地形を必須にしない。今回の SDK 容量には入らない。

<a id="inventory"></a>
## 3　何をどれだけ配るか

### 3.1　測定の前提

- 共通ルートは `C:\Users\tiger\UnityProj\LLMGameEngine`。実装の読み取りはその下の `artifacts/worktrees/engine-js`（`codex/engine-modules`、`d0e7de240d228dc139fe67d92105c99b8531d256`）。以下のリポジトリ相対パスはこの作業ツリー基準。
- 容量は調査時の `artifacts/engine-sdk/current.json` の `sdk`、すなわち `builds/20261229-224513-c650dc4/EngineSdk` を固定。公開 commit `c650dc4c`、候補／`sourceRevision` は `d49fe687`。`binary-sdk.json` の SHA-256 は `169d72f2426c079123a02111f67d6dac97b33557288a3b93a4502011317dec8f`。`browser:true`、38 profiles。記載の2,572件の長さ・SHA-256を実体と照合し、目録自身を加えて2,573件。共有部品もこの版の3件だけを照合した。ストアの別世代は合算しない。
- 1 MB = 1,000,000 B。**見かけ**は全パスの長さの和、**展開**は同じ SHA-256 を一度だけ置いたときの長さ。**圧縮**は同じ内容を一度、パスごとに Node 24.13.1 の raw Deflate level 6 で圧縮したデータの和。`eng/package-engine-sdk.ps1` に合わせ `nupkg/zip/png/jpg/glb/ktx2` は再圧縮しない。ビルド出力、展開先のクラスタ余りや NuGet キャッシュを含まない。
- 冒頭の **ZIP** はさらに実際の内側 ZIP と同じ方式（PowerShell 7.6.11、.NET ZipArchive Optimal、`EngineSdk/`、重複は `links.json`）でメモリ上で測った。現物の `binary-sdk.json` を比較用に丸ごと計上したので、抜粋は検査を通る SDK ではない。外箱、書き替える目録と新コマンドは未計測。現行 `eng/distribution` の4ファイルだけなら 52,962 / 16,234 B（展開 / 圧縮）。
- **約270 MB との関係。** このドライブで `compact.exe /s` の保存量を同じ SHA ごとに1回集計すると 285,151,984 B（271.94 MiB）。NTFS 圧縮による値で、別の PC の展開量や転送量には使わない。`tools/surface-cook/root` だけでも NTFS では78.17 MB、元は120.85 MB、Deflate では51.68 MB。
- 公開 SDK と現在の外部 ZIP は別の集合。`publish-engine-sdk.ps1` の通常は Windows 用、`-Browser` でブラウザ入り。`package-engine-sdk.ps1` は今の公開版を `PACKAGE_BROWSER_SDK` で拒否し、通常版では `scene-skeletal` を除いて `windows-native` を同梱する。過去の一括外部 ZIP は 420,437,832 B（共通ルート `artifacts/engine-distribution/report.md`、12月20日の別条件）。今回の差分計算に混ぜない。

### 3.2　現物の棚卸し

各行内で重複を除いた値（MB）。行同士にも DLL 等の重複がある。合計は全体をもう一度まとめて計算した。

| SDK 内 | パス数 | 見かけ | 展開 | 圧縮 | 分け方 |
|---|---:|---:|---:|---:|---|
| tools | 517 | 381.741 | 261.790 | 105.512 | 生成、C# 制作、JS 変換、Web 検査 |
| lib | 296 | 235.525 | 59.383 | 22.079 | 実行方式別の IL、XML、開発支援 |
| packages | 10 | 91.606 | 91.606 | 91.606 | JS の最初の restore |
| docs | 290 | 18.687 | 18.687 | 8.921 | 入門と任意の API 索引 |
| js | 448 | 11.804 | 11.804 | 3.204 | r174 とエンジン JS |
| shaders | 185 | 10.110 | 9.550 | 3.006 | 最低限の固定入力と追加描画 |
| templates | 369 | 2.730 | 2.330 | 1.168 | 標準、追加入口、対象別、除外分 |
| notices | 53 | 1.471 | 1.001 | 0.191 | 配る部品に同梱 |
| examples | 266 | 1.303 | 1.301 | 0.733 | 追加の作例 |
| 直下 | 86 | 1.262 | 1.262 | 0.357 | 起動、目録、各機能の入口 |
| build | 52 | 0.068 | 0.062 | 0.013 | 共通と選択プロファイル |
| glsl | 1 | 0.009 | 0.009 | 0.002 | 制作時の include |
| **本体全体** | **2,573** | **756.314** | **407.646** | **217.171** | 2,006種類の内容 |
| 本体と指定3部品 | 2,698 | 1,061.090 | 711.849 | 520.290 | 全機能を入れた比較値 |

### 3.3　推奨コアの明細

以下2表は **全2,573パスを排他的に振り分けた表**。数値は B。各行のパス数は重複除去前、展開と圧縮は上から順に初めて出る内容だけを数える。別々に導入する場合は各部品の必要ファイルを必ず列挙し、既存内容との差だけを取得する。例えば generator を単独で数えると 16.78 / 5.58 MB だが、先に載せた窓用 DLL と共有し、増えるのは 0.57 / 0.19 MB。

| 収録範囲 | パス数 | 展開の増分 | 圧縮の増分 | 用途・依存 |
|---|---:|---:|---:|---|
| 直下の目録・案内等8件 | 8 | 537,382 | 126,510 | binary-sdk.json、global.json、NuGet.Config と NuGet.js.Config、LICENSE、THIRD-PARTY-NOTICES、QUICKSTART、README |
| 起動・生成・開発・検査（下記16本） | 16 | 160,249 | 54,045 | 初回 CoreCLR ビルドと保存→反映、診断 |
| templates/js-three、build/profiles/js-three-v1.props | 7 | 5,483 | 2,899 | 生成器が要求する6ファイル＋プロファイル |
| build の基本設定 | 5 | 18,274 | 4,730 | Engine.BinarySdk、components、scene-window、js の props、framework-downloads.json |
| docs の入口4本 | 4 | 244,308 | 88,704 | js-backend、errors、distribution、sdk-location（md） |
| notices の下記別送分以外 | 35 | 866,735 | 157,943 | 製品用 js.txt と engine.txt、Node、Silk、フォント、ランタイム等 |
| js/engine の起動・表示（公開版） | 38 | 951,170 | 312,882 | §4 の core。ソース版は light.js を加えて39件 |
| js/three/r174 全部 | 360 | 9,454,989 | 2,410,476 | 本体、addons、デコーダー、ライセンスと来歴 |
| tools/packages | 2 | 22,820 | 8,298 | run.mjs と trace.mjs。内蔵 libnode で npm をたどる |
| packages/Engine.LibNode.win-x64 | 1 | 41,829,493 | 41,829,493 | 26.15.0-pc.1。V8 ポインター圧縮版 |
| packages/Microsoft.NETCore.App.Runtime.win-x64 | 1 | 39,979,900 | 39,979,900 | 10.0.14。restore の framework download |
| packages の残り8件 | 8 | 9,796,145 | 9,796,145 | NodeApi、ILLink.Tasks、PlatformAbstractions、DependencyModel、Silk.NET の Core、Vulkan、Vulkan.Extensions.KHR、Shaderc |
| lib/scene-window/coreclr/\*.dll | 15 | 19,447,488 | 6,617,310 | 共通の描画、窓、入力、Simulation 等を参照 |
| lib/js/coreclr の基礎 DLL | 4 | 1,274,368 | 396,556 | WebGL2 と JS 実行、ページと ECS の共有型 |
| shaders の JS 分と固定契約 | 50 | 534,041 | 67,657 | forward.\*、shadow.\*、ui.\*、ui-overlay.\*、material-default/\*\* と必須9件 |
| tools/generator | 12 | 566,839 | 190,064 | プロジェクト生成、目録と Release シェーダー検査 |
| **コア計** | **566** | **125,689,684** | **102,043,612** | 見かけ142,223,394 B、ZIP 102,182,580 B |

**入口の正確な範囲。** 直下の `.ps1` は `new-game`、`dev-game`、`dev-js`、`build-game`、`build-failure-hints`、`check`、`check-game`、`run-game`、`window-script`、`command-output`、`dev-session-notice`、`dotnet-host`、`game-product`、`sdk-components`、`sdk-path`、`explain-error`。`find-api` がないときの失敗ヒントは元のコンパイルエラーを保ち、追加できる資料を案内するよう変更が必要。

**根拠となる最短の流れ**

1. `engine new js-three Lake C:\games\Lake` → `new-game.ps1` → `tools/generator/Engine.Gameplay.SdkGenerator.dll` → `JsTemplate.cs`。schema 37 の `js-three-v1` は `Program.cs` の `JsGame.Run`、HTML とモジュール、プロジェクト、相対 SDK 参照とハッシュを生成する。`src/index.js` は `three`、`three/addons/controls/OrbitControls.js`、`../js/engine/prepare.js` を読む。
2. ゲームのフォルダーで `engine dev` → `dev-game.ps1 start` → `dev-js.ps1` → `build-game.ps1 -Runtime CoreCLR`。`.build/<ゲームフォルダー名>/js-dev` はゲームの隣。`build/profiles/js-three-v1.props → js.props → scene-window.props → Engine.BinarySdk.props → components.props`。`eng/private/sdk-build.ps1` の既存ファミリーと `sdk-js.ps1` の共有 IL を使う。`.csproj` に `EnginePhysics=false` を明示するのは新コアの新規ゲームだけ。旧版の既定は有効。`physics` 追加時には選択から有効値を生成し直し、作者の明示的な無効指定と競合すれば止める。
3. `dotnet <ゲーム名>.dll --dev ...` → `JsGameHost.Load` → `JsPageRuntime` の `import.cjs` → `game.js`。libnode 内でページを動かし、WebGL2 の命令を Vulkan で表示する。`JsGame.cs` の `ForwardShaderPaths` と `js.props` のコピー対象、`BinarySdkBinding.cs` の fixedShaderContract 2 必須9件を含める。`tools/packages` は npm の探索用。`*.compute.ts` のないページでは変換ツールを起動しない。
4. `JsDevWatcher` が `src` を反映し、`JsGameHost.Reload` が別の実行環境で次のページを開く。失敗なら旧ページを描き続ける。`engine dev status` の generation、エラーと saveToFrameMs、`engine dev iterate -Capture shot.png` を確認口とする。保存データの置き場 `.cache/js-dev-storage` と、ソースの保存による再読込は区別する。

**どこまで小さくできるか。** 標準ページ専用なら `js/three/r174` を `LICENSE`、`package.json`、`build/three.core.js`、`build/three.module.js`、`examples/jsm/controls/OrbitControls.js` に絞れるという静的見積もり（211パス、193内容、117,969,258 B、ZIP 100,038,641 B）。開発コマンドとライセンスは残した。差は ZIP 2.14 MB。GLTFLoader、デコーダー、`three/webgpu`、`three/tsl` 等を後から探す負担と `package.json` の公開名だけ残る問題を避けるため、推奨は収録済み360ファイル一式。全アドオンの動作保証を意味しない。

**初回の追加取得。** 10個の nupkg は合計91.61 MB。生成プロジェクトは `IsAotCompatible=true`、restore は `-r win-x64`。既存の `js-three` 例（`CampfireVenison`、`20261229-023946-b6d3c10`）の CoreCLR 用 lock と `obj/project.assets.json` でも ILLink と別枠の `downloadDependencies` にある Runtime 10.0.14 を確認した。ランタイム共有起動でも空キャッシュでの restore から約40 MB を引かない。`NuGet.js.Config` が nuget.org へ割り当てる `Silk.NET.Shaderc.Native 2.23.0` は別途21,247,781 B（ローカルの nupkg、メタデータの contentHash は WebGL2 の SDK 用 lock と一致）。インストール時の必須取得に含め、初回起動で初めて不足が分かる状態を避ける。

**次の削減候補。** C# を一切変えない間だけ、あらかじめ作った共通ホストを使う案がある。上の10個を外し、各 nupkg と内容一致を確認した `libnode.dll`、`shaderc_shared.dll`、`Microsoft.JavaScript.NodeApi.dll`、`Silk.NET.Shaderc.dll`、`Silk.NET.Vulkan.Extensions.KHR.dll` を入れると、同じ残りのファイルと合わせ **152.96 / 55.00 MB**。圧縮後は小さいが展開は増える。ホスト本体・起動設定の新規分を含まない材料試算で、再配布条件、ランタイム、ホスト固有の起動、C# 登録時の再ビルド切替、通常製品との一致は未確認。現行の生成と検査を維持できる案を先に採る。

### 3.4　残りの割り当て

| 収録範囲 | パス数 | 展開の増分 | 圧縮の増分 | 行き先・依存 |
|---|---:|---:|---:|---|
| 上の窓・JS 基礎 DLL の nativeaot 側 | 19 | 0 | 0 | windows-native が参照。IL 実体は共有 |
| nativeaot-\*.ps1／.targets と notices | 11 | 6,913 | 3,420 | windows-native。Windows SDK CPP、ILCompiler、NativeAOT の表示（LLVM は別） |
| publish-js-web.ps1 | 1 | 18,781 | 6,625 | web-js。CoreCLR 製品を入力にする |
| browser-host／browser-scene | 28 | 88,329 | 35,429 | C# Web 共通。各 templates、build の props と profiles。別途 web 部品 |
| publish-browser-game.ps1、webgpu-\*、LLVM notices | 9 | 92,847 | 19,268 | web-wasm。別途 browser-wasm と Emscripten |
| tools/browser-{host,scene,surface} | 4 | 13,273 | 5,688 | web-check。Node で preview と結果の比較 |
| tools/surface-cook/root、notices/slang、glsl | 22 | 120,857,192 | 51,677,694 | 共通のシェーダー制作。Slang 2026.19、ソース、来歴、GLSL ライブラリ |
| tools/surface-cook の root 以外、cook-game.ps1、browser-surface 一式 | 41 | 1,964,541 | 749,321 | surface。Tool、Cook、templates、build の props と profiles、shaders/browser-surface。Web 共通と Slang に依存 |
| tools/nature-\*、ssgi\* と対応する new-\*.ps1 | 298 | 2,439,939 | 787,982 | 自然・SSGI の任意見本。各12組。surface に依存 |
| templates と build の残り（JS、除外分を除く） | 304 | 1,653,382 | 629,722 | csharp と各 C# 例 |
| lib/gravity、physics、scene | 196 | 37,590,203 | 14,702,842 | 各 C# 例の CoreCLR と NativeAOT、開発用依存 |
| shaders の残り | 134 | 8,916,097 | 2,838,497 | 固定描画の追加分。material-alpha、各種 PBR、影、後処理など。C# と surface で共有 |
| 直下の C# 用20件 | 20 | 392,942 | 108,218 | capture-\*、dev-{host-cache,managed-packages,prepared-host,restore-proof,session,skeleton}、distribution-product、invoke-verified-sdk、package／release／verify-game、standard-\* |
| tools/author-shader-cook、shader-dev、shader-dev-worker | 50 | 16,683,649 | 5,742,405 | 作者用 Cook、反復編集。共通 Slang を参照 |
| tools/skeleton-build-server、skeleton-development | 100 | 14,475,696 | 6,329,849 | C# 開発ホストとビルドサーバー |
| tools/development-readytorun | 21 | 44,869,486 | 19,052,362 | C# 開発の起動高速化。対応する IL の hash と対にする |
| docs の残り（下記 JS 資料以外）、検索4本、窓と JS 基礎の XML | 317 | 18,608,029 | 8,864,568 | reference。api-search、profiles.json、find-api\*、read-api-index、verify-api-search 等 |
| examples の js-\* 以外 | 234 | 725,664 | 291,895 | C# の作例。使うテンプレートとツールを指定 |
| examples/js-\* | 32 | 381,750 | 267,557 | JS の5例。必要な機能と npm の例を案内 |
| js/engine の機能49本 | 49 | 1,340,397 | 461,604 | §4 のアドオンとプレビュー。ツール本体や DLL は別行 |
| lib/js の残り、templates/js-{ecs,ecs-fast,three-parts} と各 profile、ecs-fast.props、SoftNumericRules.targets、JsPhysics.g.cs | 80 | 945,456 | 343,521 | 各機能の DLL と XML、physics、ecs、ecs-fast、offload、parts |
| tools/{effect,parts,world,offload} と関連入口・資料 | 17 | 255,760 | 87,725 | bake-effect、view-effect、view-languages、js-tool-product、check-parts、split-world、dev-offload。docs の js-parts、ecs-fast、softstep |
| tools/compute/typescript.js と notices/typescript-\* | 3 | 9,091,124 | 1,646,068 | TypeScript 5.7.3。compute の変換と parts の検査で共有 |
| tools/compute の残り | 4 | 39,580 | 13,881 | compute の変換、型と説明。TS 本体は上記 |
| js/engine/jsc/web.js | 1 | 46,954 | 15,358 | Apple の JavaScriptCore 環境用。通常の Windows では外す |
| templates/scene-skeletal と対応 profile | 12 | 458,555 | 446,194 | 内部のみ。CesiumMan の現行配布除外を維持 |
| **コア外の本体分** | **2,007** | **281,956,539** | **115,127,693** | 共有3部品は別 |

補足する境界は次のとおり。

- **Windows 用の IL。** `lib/scene-window/coreclr` は Engine の Assets、Contracts、Core、Gameplay、Gameplay.Scene、Physics、Physics.Session、Platform.Windows、Rendering、Rendering.Vulkan、Simulation と周辺4 DLL。`lib/js/coreclr` の基礎4本は `Engine.Rendering.WebGL2`、`Engine.Js`、`Engine.Js.Ecs`、`Engine.Js.Game`。`JsGameContext.ExposeEcs` の型参照があるため `Engine.Js.Ecs.dll` は残す。標準物理 DLL と、選択式の SoftStep は別。`sdk-js.ps1` は2実行方式の IL の一致を調べる。NativeAOT 側の同一19本の増分0は配布上の共有で、ビルド時の参照を消す意味ではない。
- **JS の追加 DLL。** `physics` は `JsPhysics.g.cs`、`Engine.Js.Physics`、`Engine.Physics.SoftStep`、`Engine.Numerics.Deterministic`。`ecs-fast` は `ecs`、`Engine.Js.Ecs.Fast`、`Engine.Simulation.Fast`、数値、SoftStep とその `.Session`、`.Fast`。`offload` は `Engine.Js.Offload`、Simulation.Fast、数値。`ecs-fast.props` が `EngineNumericRules=true` で読む `SoftNumericRules.targets` も一緒に置く。共通型は1回だけ参照し、`EnginePhysics=false` と `ecs-fast.props` の条件を守る。`offload/` と生成済み登録、`offload.json` も入力。変換時は別の Node とゲームの TypeScript を使う。
- **C# の入口。** `game-three` と `game-skeleton` の descriptor はともに `game-skeleton-v1`。`game-three-v1` を新設する前提を置かない。`csharp` の基本セットはこの2本、`scene-*` の通常群、固定描画、C# 用の実行・配布。`lib/scene` は `scene-game`、`lib/gravity` は `gravity-gate*`、`lib/physics` は `physics-*` のテンプレートと一緒に選ぶ。開発専用 Reload、Roslyn と多言語 DLL は製品へ持ち込まない。`assets/templates` にあってもこの版の SDK にないテンプレート（例 `physics-large-mutable-development`）は導入可能と表示しない。
- **C# の制作依存。** `game-three` の作者シェーダーは `author-shader-cook` と共有 Slang が必要。`src/Engine.AuthorShaderCook/Program.cs` が `tools/surface-cook/root` を直接参照する。`Export-SdkPipelinePayload` は `-Browser` なしでもここにコンパイラを置く。よって `surface-cook` 全体を Web 専用にしない。`dev-skeleton.ps1` のホスト類と ReadyToRun は別にし、後者がなくても通常の IL で起動することを検証してから任意化する。`inputs.json` の有無と `ENGINE_DEV_READYTORUN_DISABLE` の既存分岐を使う。
- **作例と案内。** `js-character` は独自のキャラクター例、`js-colyseus` は npm、`js-online` は通信、`js-compute` は変換、`js-upscale` は motion に対応。`examples/three-*` 等の C# 例を JS に混ぜない。`glsl` は`llmge/noise-v1.glsl` をゲーム内で使う include としても参照できるよう個別取得可とする。検索・例を外してもコアの案内に機能名、対象、追加手順を残し、検索は「未導入」と「存在しない」を分ける。

### 3.5　実際に一つ選んだときの追加量

§3.4 の集計順による見かけの差を避けるため、毎回コアだけの状態に戻して必要なファイルを加え直した。開発用の DLL には対応する XML と NativeAOT 側の同一内容の別名も含む。全行を合算すると共通部分が重なる。

| 指定 | 展開 / 圧縮 MB | 今回の集計範囲 |
|---|---:|---|
| `csharp` | 196.63 / 81.01 | game-three、game-skeleton、scene-window 系のテンプレートと profile、C# 用入口、固定描画の追加、Slang、Cook と反復編集、skeleton 開発2ツール。scene-game、Gravity、Physics、ReadyToRun、API 検索は別 |
| `reference` | 20.14 / 9.15 | 資料、検索、基礎 XML。`docs/api-search` だけで12.29 / 7.87 MB |
| `ecs` | 0.020 / 0.008 | js-ecs、profile、ecs.js。通常のブリッジ DLL はコア |
| `ecs-fast` | 0.751 / 0.278 | ecs と高速テンプレート、Fast 系、数値、SoftStep、規則、解説。cannon-es の登録は別 |
| `physics` | 0.615 / 0.212 | 登録コード、Js.Physics、SoftStep、数値、解説 |
| `offload` | 0.248 / 0.085 | Js.Offload、Simulation.Fast、数値、変換ツールと入口。ゲームの TS 環境は別 |
| `parts` と検査 | 9.138 / 1.666 | js-three-parts、profile、parts.js、検査ツール、解説、共有 TypeScript |
| `compute` と変換 | 9.144 / 1.665 | compute.js、変換器、共有 TypeScript。上の検査導入済みなら大半を再利用 |

大きなツールを **単独で** 見ると `tools/surface-cook` 全体は139.18 / 57.84 MB、`tools/author-shader-cook` は44.54 / 17.73 MB、`tools/shader-dev` は47.37 / 18.51 MB、`tools/development-readytorun` は72.35 / 31.03 MB。これらの全量を C# セットの上に重ねて見積もらない。

<a id="files"></a>
## 4　js/engine の全ファイルと C# の境界

**版を混ぜない。** 表は設計基点のコピー元。`src/Engine.Js/js/` を J、`src/Engine.Js.Game/js/` を G、`src/Engine.Js.Ecs/js/` を E と表す。`.csproj` の Content と `eng/private/sdk-js.ps1` の出力規則から、製品の `js/engine/` に出る相対名を使った。C# は主な接続先を示す（拡張子 `.cs` は省略、WebGL2 は `src/Engine.Rendering.WebGL2`）。「―」は専用 C# なし。JS が共通の DOM や WebGL API を使うだけなら個別ブリッジを作らない。

| 範囲 | 本数 | 展開 B | 圧縮 B |
|---|---:|---:|---:|
| 公開済み js/engine | 88 | 2,338,521 | 789,844 |
| 設計基点の core | 39 | 960,241 | 316,503 |
| 同・機能とプレビュー | 49 | 1,340,455 | 461,625 |
| 同・Apple 専用 | 1 | 46,954 | 15,358 |
| **設計基点計** | **89** | **2,347,650** | **793,486** |

同名で実体の SHA-256 が変わるのは `ui.js`、`lamps.js`、`bounce.js` の3件。公開版の展開 / 圧縮は順に 272,939 / 85,315、23,267 / 8,588、41,607 / 14,391 B。`light.js` は基点で初追加。基点の Web 脚本もこの1件を追加している。古い SDK に新しい `lamps.js` だけを足すと参照が欠ける。

**依存欄の読み方。** SDK 内の TypeScript パーサーで基点の import と再 export を読み、動的 import、Worker、ホストからの読み込みと実行時の入力を別に確認した。`.js` は省略、T は `three`、T/Capsule と T/Octree は `three/addons/math/`。→ は動的な追加ファイル、＋ は入力の型を提供するため標準セットで一緒に選ぶ機能。一般の組み込み API は省略した。アドオン ID とその公開名は別で、1つの ID から複数の入口を公開できる。

### 4.1　起動・表示と環境

| 元・ファイル | 配置 ID | 展開 B | 圧縮 B | 直接の依存等 | C# の接続先・役割 |
|---|---|---:|---:|---|---|
| G `game.js` | core | 12,907 | 4,992 | page, gl, png, ui, scripts, resources, audio, storage, gamepad, collect, →lamps | JsGameHost.Load・JsScreenGame.Load、構成と起動 |
| J `page.js` | core | 114,112 | 34,561 | dom, canvas2d, resources, network, fonts, worker, mutations, observers, media, elements, events, xml | JsWebGl2Host、窓イベントと DOM |
| J `dom.js` | core | 6,789 | 2,417 | events | ― DOM ツリー |
| J `events.js` | core | 5,446 | 2,111 | — | ― イベント伝播 |
| J `elements.js` | core | 7,637 | 2,548 | — | ― HTML 要素 |
| J `scripts.js` | core | 11,197 | 4,137 | — | JsPackages（間接）、import map と実行順 |
| J `resources.js` | core | 7,602 | 2,858 | network | JsWebGl2Host、画像等の読み込み |
| J `sheets.js` | core | 3,521 | 1,649 | — | ― CSS 規則とファイル |
| J `fonts.js` | core | 17,023 | 6,316 | sheets, resources | JsFontOutlines、JsWebGl2Host |
| J `canvas2d.js` | core | 59,401 | 19,783 | fonts, canvaspaint | JsWebGl2Host、文字計測と描画 |
| J `canvaspaint.js` | core | 21,071 | 7,887 | — | ― Canvas の塗り |
| J `gl.js` | core | 48,621 | 14,369 | glconst.json, ops, resources | JsWebGl2Host、WebGL2/WebGl2Backend、命令列 |
| J `glconst.json` | core | 13,589 | 4,119 | — | ― GL 定数 |
| J `ops.js` | core | 1,552 | 624 | — | WebGL2/Ops.cs、命令番号を一致させる |
| J `import.cjs` | core | 249 | 178 | — | JsPageRuntime の NodePageRuntime、入口 URL |
| J `media.js` | core | 22,260 | 7,188 | resources | Audio/MediaHost、再生・画像 |
| J `network.js` | core | 14,280 | 4,980 | — | Node、Apple は JscNetwork、終了時に切断 |
| J `worker.js` | core | 15,369 | 5,447 | resources | Node worker_threads、npm と seed も継承 |
| J `xml.js` | core | 6,498 | 2,752 | — | ― XML の解析 |
| J `mutations.js` | core | 6,788 | 2,488 | — | ― DOM 変更の通知 |
| J `observers.js` | core | 7,833 | 2,904 | — | ― 表示領域等の監視 |
| G `ui.js` | core | 274,602 | 85,865 | page, sheets, mutations, fonts, canvas2d, edit, svg, clip, table, linebreak, animate, scroll, grid | JsHtmlUi、JsGame の計測・重ね描き |
| G `edit.js` | core | 28,226 | 9,271 | linebreak | JsGame と JsWebGl2Host、IME・選択 |
| G `linebreak.js` | core | 6,378 | 2,428 | — | ― 改行位置 |
| G `grid.js` | core | 14,182 | 4,894 | — | ― CSS Grid |
| G `scroll.js` | core | 19,170 | 6,976 | — | ― スクロール |
| G `table.js` | core | 19,247 | 6,580 | — | ― 表の配置 |
| G `clip.js` | core | 6,498 | 2,561 | — | ― 切り抜き |
| G `animate.js` | core | 15,996 | 5,007 | — | ― Web Animations（画面 UI） |
| G `svg.js` | core | 46,481 | 15,959 | canvas2d | ― UI の SVG |
| G `audio.js` | core | 43,035 | 11,389 | — | Audio/WebAudioHost、MediaHost |
| G `storage.js` | core | 3,449 | 1,369 | — | JsStorage、localStorage と sessionStorage |
| G `gamepad.js` | core | 5,142 | 1,966 | — | JsGamepads、入力状態 |
| G `png.js` | core | 948 | 491 | — | JsGame の capture、Node zlib |
| G `collect.js` | core | 3,767 | 1,691 | — | JsGame の collect-scenes、事前収集 |
| G `prepare.js` | core | 7,890 | 3,281 | — | ― 標準ページの事前準備と進捗 |
| G `lamps.js` | core | 23,318 | 8,602 | T, lamp-shadows, light | ― 描画前の多灯処理 |
| G `lamp-shadows.js` | core | 30,810 | 10,808 | T | ― 多灯の影 |
| G `light.js` | core | 7,357 | 3,057 | T | ― カスタムシェーダーの光。基点で追加 |
| J `jsc/web.js` | apple-jsc | 46,954 | 15,358 | — | JscPageRuntime、JscRuntime、JscNative、JscNetwork |

`game.js`、`import.cjs`、`prepare.js`、`lamps.js` を起点に静的参照をたどるとコアの39件に一致する。`HtmlUi` の既定は true。`ui.js` は静的に読まれ、標準の `#loading` と `#info` にも必要。`animate.js` は HTML のアニメーション、`animator.js` はキャラクター用。`lamps.js` も利用者の import がなくてもページのスクリプトより先に動く。これらを容量だけで外すと、起動の失敗や絵の変化を招く。`game.js` の `engine/compute` と `engine/motion` は名前が要求されたときの解決であり、全ページへの静的 import ではない。

### 4.2　ゲームから選ぶ機能と確認ツール

| 元・ファイル | 配置 ID | 展開 B | 圧縮 B | 直接の依存等 | C# の接続先・役割 |
|---|---|---:|---:|---|---|
| J `compute.js` | compute | 13,068 | 4,908 | — | JsCompute は変換、実行は WebGL2／WebGPU |
| J `motion.js` | motion | 7,265 | 2,712 | — | WebGL2/Executor.Motion・Upscale、FSR 2 |
| E `ecs.js` | ecs | 12,058 | 3,973 | T | EcsRenderBridge または FastRenderBridge |
| G `save.js` | save | 40,991 | 13,127 | T | ― スロット保存、storage 上で動作 |
| G `room.js` | room | 23,920 | 8,487 | — | ― 部屋の同期。WebSocket と相手サーバー |
| G `language.js` | language | 14,991 | 5,760 | — | ― 表から翻訳を選択、表示確認は別ツール |
| G `parts.js` | parts | 9,273 | 3,608 | T | ― parts.json と動的な各部の入口 |
| G `cutscene.js` | cutscene | 37,761 | 12,437 | T | ― カメラ・台詞の時間制御 |
| G `character.js` | character | 70,664 | 22,715 | T, T/Capsule, T/Octree | ― 歩行・接触。物理との接続は任意 |
| G `follow.js` | character | 25,087 | 8,501 | T, character | ― 追従カメラ |
| G `human.js` | animation | 31,928 | 11,149 | T | ― 骨の対応付け |
| G `animator.js` | animation | 33,243 | 11,466 | T, human | ― モーションの遷移 |
| G `legs.js` | pose | 24,711 | 8,682 | T, character, human | ― 足の接地 |
| G `limbs.js` | pose | 30,918 | 9,970 | T, animator, character, human | ― 手足の IK |
| G `body.js` | pose | 41,202 | 13,765 | T, character, human, legs | ― クリップなしの人体 |
| G `animal.js` | pose | 39,394 | 13,980 | T, character, human, legs | ― 四足歩行 |
| G `navigation.js` | navigation | 58,217 | 19,113 | T | ― 経路と Crowd |
| G `brain.js` | brain | 53,809 | 17,551 | T, cover, ＋navigation | ― 判断と集団、Crowd を受ける |
| G `cover.js` | brain | 10,780 | 4,045 | T | ― 遮蔽物 |
| G `cloth.js` | cloth | 47,214 | 16,200 | T, cloth-solve, ragdoll | JsCloths、Cloth・Sway・Rope |
| G `cloth-solve.js` | cloth | 20,091 | 6,426 | — | JsClothSolve、布の計算 |
| G `ragdoll.js` | ragdoll | 47,944 | 16,044 | T, ragdoll-solve | JsRagdolls、人体・近傍判定 |
| G `ragdoll-solve.js` | ragdoll | 28,650 | 8,714 | — | JsRagdollSolve、関節 |
| G `fracture.js` | fracture | 31,060 | 10,948 | T, fracture-cut, fracture-solve, ragdoll | JsFractures、破壊 |
| G `fracture-cut.js` | fracture | 18,100 | 6,571 | T | ― 破片の切断 |
| G `fracture-solve.js` | fracture | 29,094 | 8,100 | — | JsFractureSolve、破片の運動 |
| G `bounce.js` | bounce | 41,665 | 14,412 | T, light, bounce-solve, →bounce-worker | JsBounce、間接光と非同期処理 |
| G `bounce-solve.js` | bounce | 24,815 | 7,918 | — | JsBounceSolve、光の計算 |
| G `bounce-worker.js` | bounce | 2,817 | 1,271 | bounce-solve | ― ブラウザでの並列計算 |
| G `instances.js` | instances | 18,585 | 6,516 | T | JsInstances、LOD 選択 |
| G `outdoor.js` | outdoor | 9,061 | 3,880 | T | ― 乱数、配置など共通処理 |
| G `lying.js` | outdoor | 6,741 | 2,962 | T, outdoor | ― 地表に乗る物の処理 |
| G `terrain.js` | terrain | 43,979 | 15,317 | T, plants, lying, outdoor | ― 地形と接地 |
| G `plants.js` | terrain | 46,219 | 16,040 | T, instances, lying, outdoor | ― 草木と配置 |
| G `sky.js` | sky | 34,276 | 12,372 | T, outdoor, clouds, haze | ― 天候・日照 |
| G `clouds.js` | sky | 28,258 | 10,236 | haze, T | ― 雲と影 |
| G `river.js` | river | 27,608 | 10,182 | T, outdoor, particles, ＋terrain | ― 川、Terrain を受ける |
| G `ocean.js` | ocean | 46,271 | 16,161 | T, distort, haze | ― 波、水面、浮力 |
| G `world.js` | world | 21,528 | 7,483 | T | ― 区画読み込み、GLTFLoader を受ける |
| G `haze.js` | haze | 5,439 | 2,490 | T | ― 霞と空の色 |
| G `distort.js` | distort | 15,677 | 5,867 | T | ― 背景の屈折 |
| G `film.js` | particles | 11,985 | 4,839 | distort, T | ― 焼き付けた炎等の再生 |
| G `particles.js` | particles | 42,680 | 14,608 | T, film, haze, distort | ― 粒子の描画 |
| G `impact.js` | particles | 47,423 | 16,337 | T, particles | ― 軌跡、衝撃と痕跡 |
| G `effect.js` | effect-preview | 12,812 | 5,086 | T, particles | ― view-effect 専用ページ |
| G `volumetric.js` | volumetric | 22,928 | 8,494 | T, lamp-shadows, targets | ― 空中の光 |
| G `targets.js` | targets | 3,583 | 1,513 | — | ― 使用後の描画先の破棄指定 |
| G `occlusion.js` | occlusion | 20,660 | 7,161 | T | ― 隠れた物の除外 |
| G `matrices.js` | matrices | 4,012 | 1,528 | — | ― 静止行列の再計算を抑制 |

**依存の選び方の例**（基点の JS だけ、同じファイルは一度。既存の core を除く）。

- 髪の `Sway` は `cloth → ragdoll`。`Near`、`capsulesOf`、`SOFT` を共有するため計4ファイル。`fracture` も `Near` を使う。共通部分だけの切り出しは後日、使い勝手に影響する場合に限る。
- 海は `ocean → distort + haze`。地形や空を強制しない。川は `river → outdoor + particles + terrain`、地形は `terrain → outdoor + instances`、粒子は `particles → distort + haze`。`River` が受け取る地形、`World` が受け取る GLTFLoader 等、文字列の検索だけでは決まらない依存も記録する。
- 敵は `brain` に `cover` を含め、標準で `navigation` を加える。`Brains.add` が Crowd の agent を求めるため。髪／海／敵の順に 143,899 / 47,384 B、67,387 / 24,518 B、122,806 / 40,709 B。`save` はゲームのオブジェクトをスロットに保存する便利機能。ブラウザ互換の `storage` とソース編集の監視はコア。
- `check-parts` は `tools/compute/typescript.js` を読む。分割ゲームを作るだけで GPU 計算機能を有効にはしない。`check-parts`、`bake-effect`、`split-world` の各 CLI は外部 Node 22 以上を案内する。`view-effect` と `view-languages` は `js-tool-product.ps1` を共有する。

### 4.3　ファイル一覧に現れない実装

`src/Engine.Js*/js` にある残り3件は DLL 埋込。単独の JS として配ると二重になる。表はソース単体の B 数で、§3 に加算しない。

| 元 | 配置 | 展開 / 圧縮 B | 相方 |
|---|---|---:|---|
| Engine.Js.Physics/js/cannon-es.js | physics | 132,195 / 35,160 | JsPhysics、JsPhysicsWorld、SoftStep。車両 API もここ |
| Engine.Js.Physics/js/install.js | physics | 1,502 / 672 | JsPhysics.Enable とモジュールの解決フック |
| Engine.Js.Offload/js/offload.js | offload | 8,273 / 3,084 | OffloadRuntime、OffloadArrays、OffloadLoop、OffloadNumbers |

Windows の共通ホストには `JsPageScope`、`JsTool`、`JsUploadMemory`、`JsDevWatcher`、`JsInputReplay`、`JsPresentState`、`JsPresentThread`、`JsResolution`、`JsProcessPower` も残る。Mac の文字は `JsFontOutlines.Mac`、Apple の画面は `JsScreenGame` と iOS の `JsIosGame`、高速 ECS は `FastJsGame` を経る。クラスがソースにあることと対象用の DLL が配布されていることは分ける。

**現在の5組の C# 拡張。** `src/Engine.Js.Game/JsGame.cs` の `JsPageExtensions` は下の順に初期化される。`JsGameHost.Load` と `JsScreenGame.Load` が各ページの Setup を行う。この時点で C# の窓口が作られる。全機能の JS ファイルを毎ページ import するわけではない。

| 登録キー | 現在の C# ソース | ソース展開 / 圧縮 B | ブラウザでの実装 |
|---|---|---:|---|
| `__engineInstances` | JsInstances | 11,578 / 4,049 | instances 内の JS |
| `__engineRagdolls` | JsRagdolls、JsRagdollSolve | 31,421 / 9,711 | ragdoll-solve |
| `__engineCloths` | JsCloths、JsClothSolve | 22,166 / 7,294 | cloth-solve |
| `__engineFractures` | JsFractures、JsFractureSolve | 29,884 / 8,658 | fracture-solve と JS の切断 |
| `__engineBounce` | JsBounce、JsBounceSolve | 27,627 / 9,471 | bounce-solve と bounce-worker、指定により主スレッド |

9ソース計122,676 / 39,183 B。現在は `Engine.Js.Game.dll`（公開 CoreCLR 版273,920 B）内。個別 DLL の大きさは分離後に測る。4つの `*-solve.js` と `eng/make-*-cs.mjs` で対応する C# を生成する経路は同じ版で管理する。

**分ける順序。** まず5組の登録を保って製品に入る JS だけを選ぶ。次に既存の `IJsPageExtension` を使い、固定した ID と順序から登録コードを生成する。`JsPhysics.g.cs` と同様に明示参照し、NativeAOT でも実行時の DLL 探索やリフレクションに頼らない。`JsPageExtensions.Add` の同一インスタンス判定に加え ID で二重登録を防ぐ。新旧ページで状態を共有しない。成功、失敗、終了の各経路でその世代だけのタスクを完了してから JS の配列と GPU 資源を解放する。特に `JsBounce.Finish` は計算終了を待つ。現状の Reload での `old.Dispose()` と終了時の Finish を区別し、世代ごとの後始末を検証する。PC で C# 指定の機能が欠けたら JS 実装に黙って切り替えない。

<a id="targets"></a>
## 5　ビルド先を選ぶ

「この PC で開発」と「出力先」を別の列で管理する。たとえば `windows-native` を外しても Windows の開発画面は残る。Mac では共通コアと Mac 用ホストを導入する。Windows の DLL、libnode、Visual Studio を経由させない。

### 5.1　必要量と前提

数値は **展開 / 圧縮 MB**。Windows の行は§3の推奨コアがある状態で、各行を独立に追加する試算。Wasm と browser-surface は各行に Web 共通分を含む。実装に伴って増えるコマンド・目録・検査用の新しいコードやゲーム自身のサイズは含めない。PC の前提はリポジトリが現在指定する条件。

| 選択肢と開発機 | 追加する物 | 追加量 | PC に別に要る物 | すでにある経路と不足 |
|---|---|---:|---|---|
| Windows x64 開発・CoreCLR | win-x64 ホスト、Vulkan、libnode とページ、生成・開発 | コアに含む | Windows x64、PowerShell 7.5以上、.NET SDK 10.0.403、Vulkan 1.3 対応 GPU とドライバー、初回 shaderc | `engine dev` と `build-game.ps1` がある。最小コア単独の配布は未実装 |
| Windows x64 製品 `windows-native` | NativeAOT と Windows SDK CPP の5 nupkg、同一 IL の別名、toolchain と repro、表示文 | 255.03 / 255.02 | VS 2022 Build Tools の C++ によるデスクトップ開発、x86/x64 MSVC、vswhere、Windows SDK。目安3〜6 GB | `engine release` は JS を NativeAOT 化して自己確認と stats。部品を後付けする導入器がない |
| Web 静的出力 `web-js`（Windows） | `publish-js-web.ps1`、コアにある製品と npm 一覧。選択した JS、Worker、素材と import map を出力 | 0.0188 / 0.0066 | 確認用の HTTP サーバーと WebGL2 ブラウザ。計算を使うときだけ WebGPU 対応も必要 | `engine web` がある。C# の Wasm や Emscripten は不要。固定ファイル一覧の置換が必要 |
| C# Web 共通（Windows） | browser-host、browser-scene のテンプレートと props、`web` の Browser.Runtime と Web 側コード | 1.47 / 0.33 | コアと同じ SDK。Windows 側でも該当 profile は web を参照 | `-Browser` 付き SDK に存在。共通部品だけの選択は未実装 |
| C# Wasm `web-wasm`（Windows） | 上の Web 共通込み。`browser-wasm`、LLVM、webgpu 環境設定、publish-browser-game | **49.36 / 48.15** | Emscripten 3.1.56、付属の Node 18.20.3 と Python 3.9.2、EM_CACHE の空き | NativeAOT-LLVM 10.0.0-rc.1.26357.1（実験版）。対応3 profile 限定 |
| C# の browser-surface を Wasm に出す | 上の Wasm 一式＋`surface`、共通 Slang、固定描画の追加分。プリセット別 | **181.10 / 103.42** | 同上。Slang 2026.19 はこの部品に収録 | Cook、サイト作成あり。普通の JS や browser-host にこの重量を課さない |
| WebGPU 確認 `web-check` | `tools/browser-*/` の preview 1本、verify-game 3本。既存サイトの動作確認と比較 | 0.0133 / 0.0057 | Node（提案する確認環境は24系）、WebGPU 有効な Chrome 等、GPU とドライバー、localhost または HTTPS | 検査片はある。一般ゲーム用の一括診断、実ブラウザ自動実行は別途実装 |
| Mac 製品 `macos-arm64`（Apple Silicon） | Mac 窓・入力・フォント、osx-arm64 IL、libnode.dylib、shaderc、MoltenVK、製品組立・署名支援 | 配布実測なし。下記試算 | macOS、.NET 10.0.403、Xcode／Command Line Tools、開発時 MoltenVK 1.4.2、必要時 Slang 2026.19 | Mac での実行例、個別 publish と手製 SDK 補完がある。標準 SDK 出力、全ロック、.app 配布検査は未統合 |
| iPhone 製品 `ios-arm64`（Apple Silicon Mac） | iOS ホスト、NativeAOT、JSC、Mac 上の変換、MoltenVK framework、privacy、署名用設定 | C# 既報 約166 MB。JS 増分は下記 | Xcode 26.3（iOS 26.2 SDK）、.NET 10.0.403、iOS workload 26.2.10233、Node 24以上、Mac 側 MoltenVK、署名と実機 | C# 単独 SDK とソース依存の JS 手順が別々に存在。公開 SDK だけで JS アプリを作る経路は未完成 |

`install.bat` は Windows PowerShell 5.1 から前提の確認を始められる。現行導入時の空き目安は約4 GB。本機の `.tools/dotnet` はファイル長の和で約1.61 GB、`.tools/emsdk` は約1.27 GB（手元のキャッシュ等を含み得るため必要量の下限や取得量ではない）。コアに外部 Node のインストールを課さない。npm で外部依存を自分で取得する場合はその環境が別に要る。

### 5.2　既存の3部品をそのまま活かす

| この SDK が指す名前 | ファイル数 | 展開 B | 圧縮 B | 内訳 |
|---|---:|---:|---:|---|
| `windows-native-687898e1ff9802ef` | 5 | 255,021,354 | 255,021,354 | Microsoft.DotNet.ILCompiler と win-x64 版、Runtime.NativeAOT.win-x64 は 10.0.14、Windows.SDK.CPP と x64 は 10.0.26100.9169 |
| `browser-wasm-443b79260cfc498d` | 3 | 47,801,006 | 47,801,006 | ILCompiler.LLVM の共通、browser-wasm、win-x64 |
| `web-badaf841305ca9fd` | 117 | 1,380,619 | 296,451 | Browser.Runtime DLL と XML、host、scene、surface の JS 等。全パスでは1,953,849 B |

`eng/binary-sdk/sdk-components.ps1` は、相対名を `/` にそろえ Ordinal 順に並べ、各行を「小文字 SHA-256、空白、相対名、LF」として UTF-8 の一覧をハッシュする。bytes は重複する内容を1回だけ数える。名前に使う16桁は探索用であり、照合は64桁と bytes。旧3部品の規則を保ち、破損、同じ接頭辞の競合、リンク経由のすり替えはエラーにする。§5.1 の増分との違いは props、CLI、ライセンス、共有ファイルの分。

### 5.3　Web の三つの経路を混同しない

- **js-three。** `publish-js-web.ps1` は通常 CoreCLR の製品を一度作る。`-Product` のときは `game-product.json` から名前とソース指紋を検査する。`src`、npm、三つの照明ファイル、compute と motion を扱い、`js/engine/` の文字列があればスクリプトに列挙されたヘルパー群もコピーする。`-Slim` は主に three 側を絞る。新設計では製品を作った SDK とモジュールの指紋も照合し、選択ファイル一覧を使う。`matrices.js` は現行の列挙にない例。`engine/compute` と `engine/motion` は選択時だけ配置し、照明の先行実行順を保つ。JS の1行だけの変更で Windows と Web のコピー結果がずれないようにする。
- **C#。** `publish-browser-game.ps1` が受けるのは `browser-host-v1`、`browser-scene-v1`、`browser-surface-v1` のみ。実際の `.js` と `.wasm` と画面のファイルを `site/` に組む。`web` だけではコンパイルできず、`browser-wasm` だけでもブラウザ実行コードが欠ける。`web-wasm` は両方を要求する。C# 用の生成・共通基盤はコアと共有し、全 C# 作例や Windows ILC は要求しない。`browser-surface` はさらに Cook 済み世代を要求する。`game-three` や `js-three` に `-Runtime Wasm` を渡す転用は不可。
- **確認。** 既存サイトをローカル配信して adapter、device、実描画、console、終了を確認する。Node の `verify-game.cjs` は C# の参照結果と Wasm の状態等の比較用で、実ブラウザの GPU 確認は別項目。既存サイトの表示だけなら LLVM も Slang も要らない。自動操作やブラウザ本体を将来同梱する場合は取得量を別掲する。`eng/webgpu-sdk` 等の独立実験をこの3部品の中身には数えない。

### 5.4　Apple 向けの見積もりと未整備の部分

- **Mac。** `eng/mac/publish-native.sh` は osx-arm64 の個別プロジェクトと専用 lock を使う。`sdk-add-js-extras.sh` は手製 SDK に Fast／SoftStep／Offload／Physics を足す補助で、SDK 用 restore の lock は未整備。`Engine.Js.csproj` は Windows 独自版と異なる `Microsoft.JavaScript.LibNode.osx-arm64 26.3.27` を参照。開発用ホストが libnode を使う場合と JavaScriptCore で束ねる場合を分ける。Mac 側の2スクリプトは 6,059 / 2,803 B にすぎない。**予算を決めるための参考値**は同等の Windows 用一式で約126 / 102 MB、Slang を足す場合は約247 / 154 MB。Mac の配布用バイナリがないため、差し替わる NuGet、MoltenVK と署名後の実量は未確定。既に Mac 開発用ホストがある人の製品用差額は別に測る。
- **iPhone。** `eng/ios/build-sdk.sh` と `eng/ios/sdk/README.md` は C# 用（`plans/engine-ios-port-progress.md` に展開約166 MB、準備は別に約2.7 GB）。JS は `eng/ios/build-js-game-package.sh` が `JsGameTool.props` で本体に ProjectReference し、`bundle/bundle.mjs`、`jsc/web.js`、`page.bundle.js`、`shaders.pkg`、固定シェーダー、`pipelines.txt`、素材、表示文を扱う。Mac でシーンを走らせて収集し、収録済みシェーダーだけでの再生、画面確認をしている。これはアプリ署名の前段。端末は `Engine.Js.Ios`、`JsScreenGame`、システム JavaScriptCore を使い、Windows の libnode は要らない。
- iPhone 用 JS 追加分の材料を、公開版のコア JS と r174、JSC 用 JS、基礎4 DLL（大きさの代理）、bundle.mjs、上記 JS パッケージ作成スクリプトで数えると **11.77 / 3.15 MB**。共通コアと重複し、対象固有の変換器やホスト等も欠くので166 MBにそのまま足さない。C# 既報分の圧縮後は未測定。予算用には Windows の IL と Slang の圧縮率（約34〜43%）を当てて **約56〜72 MB** と置き、実物で置き換える。いずれもゲームごとの素材・収集結果は対象外。
- Apple 向けは Mac 上で、エンジンソースを置かず同版のツールと対象別 SDK だけから作れるようにする。Apple 用の準備、署名、プロビジョニングは利用者の環境に閉じる。作成したモジュールを同じ方法で計測し、重複を除き、署名対象や同梱ライブラリのリンクを配布時に検査して初めて確定する。

<a id="usage"></a>
## 6　使う人から見た動き

### 6.1　操作例

`engine new`、`dev`、`check`、`build`、`web`、`release`、`doctor`、`sdk` は既存の入口。以下の **`modules`、`migrate` とそのオプションは提案**。初めて使う人には「コア」の導入だけを案内し、別のツールを使う段階で案内を出す。

```powershell
engine new js-three Lake C:\games\Lake
Set-Location C:\games\Lake
engine dev
engine modules list
engine modules add ocean cloth --plan
engine modules add ocean cloth
engine dev update
engine modules add web-js
engine web C:\games\Lake-site
```

| 操作案 | 期待する動き |
|---|---|
| `engine modules list --all --json` | 利用可能、PC に取得済み、このゲームで直接指定、依存で追加、未導入、非対応を分ける。版、必要な理由、単体と差分の取得・展開量、前提を返す |
| `engine modules add brain` | `navigation` も含める。ゲーム内では宣言と lock を更新。ゲーム外は `--sdk <id> --cache-only` で事前取得。C# 入口も `engine modules add csharp --sdk <現在のID> --cache-only` → `engine new game-three ...` |
| `engine modules remove ocean` | 参照元と逆依存を調べ、未使用ならゲームの選択から外す。distort や haze を他で使えば残す。未使用の共有キャッシュは別に列挙し、自動削除しない |
| `engine modules update cloth --plan` | 固定 SDK が許す候補、差分、互換性、再ビルド要否を表示。`--apply` でのみ変更。別の SDK が必要なら移行案を返す。依存解決で自動的に最新版を選ばない |
| `engine modules restore --locked` | 他の作業コピーで同じ版を復元。目録や内容の不一致は失敗。`dev`、`build`、CI からは暗黙に lock を更新しない |
| `engine modules why ragdoll` | 例として `cloth → ragdoll → ragdoll-solve.js` と元の import 位置を返す。`remove ragdoll` はこの状態で拒否する |

操作は対象ゲーム／SDK ID、追加・撤回・変更、取得元とサイズ、ツールの再起動要否を先に示す。取得は明示操作時だけ。開発中の通常の JS 保存は従来どおり再読込。依存追加で製品の構成や C# 登録が変わるときは `dev update` が必要と表示する。現在の `dev-js.ps1 update` は先に旧窓を閉じるため、構成変更は別の出力先でビルドと起動確認を済ませてから切り替え、失敗時は旧製品と旧設定で続ける。対象別の書き出しツールだけなら窓の再起動は不要。

### 6.2　import と実行対象

```js
import * as THREE from 'three'
import { OrbitControls } from 'three/addons/controls/OrbitControls.js'
import { prepare } from 'engine/prepare'
import { Ocean } from 'engine/ocean'
import { Sway } from 'engine/cloth'
import { Client } from '@colyseus/sdk'
```

最初の2行と最後は今も使える（最後はゲームで npm 導入が必要）。中央3行を新しい公開名とする。`engine/compute`、`engine/motion`、`engine/physics` は既存の名前を保つ。`engine/` は `tools/packages/trace.mjs` がすでに npm 探索から除いている。そこを利用し、汎用の npm パッケージに見せかけて取得しない。`engine/` の語尾は公開するファイルの拡張子を除いた名前とし、`engine/animator` は `animation`、`engine/animal` は `pose` のように目録から ID を引く。内部ファイルは公開名を増やさず旧パスの対応表にだけ載せる。

**一度決めた解決結果を全経路に渡す。**

1. ルートは全指定 HTML の module／inline、import map と scopes、ゲームの入口、parts.json、Worker、明示した動的ファイル。静的 import／再 export、リテラルの `import()`、`new URL(..., import.meta.url)`、相対遷移と npm を追う。`.compute.ts`、`offload/`、C# の Setup・登録コード、テンプレートの必須機能も入力にする。正規表現のみで使用・未使用を確定しない。
2. ゲームの明示マップを含めて既存の解決先を検査する。スコープ別の同名、`engine/` と独自マップの衝突、独自 `node_modules/three` を一覧に出す。違う URL へ黙って置換しない。ゲーム側 three 優先、検証対象は r174。異なる版は実際の版と未確認範囲を示す。重複した three のクラスやアドオンの二重初期化を避ける。
3. 名前から ID、直接依存、対象別実装、必要ファイルを決める。動的な `import(name)` や fetch は未知なら明示的な `include` 一覧または範囲が必要。複数の候補を含めた理由を表示する。未解決なら厳密な製品化を止め、開発では前の有効なページを残す。アドオン用の宣言と npm の `package-lock.json` は別々に保持する。
4. 生成した解決表から Windows の `js.props` の Content と C# 登録、`game.js`・`scripts.js` の解決フック、`JsDevWatcher`、Web の import map とコピー一覧、Apple の `bundle.mjs` の解決、各製品の第三者表示を作る。開発中もビルド時と同じ表を参照する。旧名と新名の正規 URL を一致させ、`new URL` が必要とする隣接ファイルを保つ。対象間でコピーの許可リストを手書きし直さない。

| 機能 | Windows 開発・製品 | ブラウザの JS | Apple の JSC |
|---|---|---|---|
| cloth、ragdoll、fracture、instances、bounce | 選択された C# 登録と JS | JS の計算、bounce は Worker も使う | JsScreenGame が登録、版ごとに対象を検査。JSC の Worker に依存させない |
| engine/physics、cannon-es | SoftStep。旧ゲームでの無効指定やローカル明示マップは保持 | engine/physics は非対応。cannon-es は npm 版を明示して固定。計算結果は別 | Node の登録フックを前提にしない。対応確認までは拒否 |
| ECS、C# の Step／Tick、offload | 対応テンプレートと生成された C# が必要 | C# は走らない。元の JS で動かす offload はゲームが明示したときだけ | 自作 C# の Mac 収集用ツールとアプリ双方が必要。個別に未検証なら拒否 |
| compute、motion | WebGL2 バックエンドの能力を検査。motion の高度な処理は Windows 用 | compute は WebGPU。motion は既存の null を使える旨の宣言が必要 | bundle の特例は現状 engine/compute。名前の解決だけで能力ありとしない |
| npm と Worker | `tools/packages` が import されたファイル、素材、ライセンスを一覧化 | Node 専用依存は拒否。Worker 内は import map が効かず相対名を使う | Node 専用、Worker、WebAssembly 依存は拒否。端末に libnode を置かない |

`cannon-es` は特に注意する。PC の既定では npm があってもエンジンの実装を使い、CDN 向けの指定もフックするが、ゲーム内ファイルへの明示マップはそのファイルを使う。Web の npm 版（既存資料の例は0.20.0）とは衝突後の軌跡が変わり得る。対象ごとの選択を明記し、必須能力と「なければ使わない」能力を分ける。旧版で単に警告・null・JS 代替だった箇所は移行時に一覧にする。明示していない代替は行わない。

### 6.3　不足時の案内（出力案）

```text
Lake/src/index.js:4:23  MODULE_REQUIRED  'engine/ocean'
海を使うには ocean が必要です。distort と haze も加わります。
追加 24.5 kB（JS 圧縮分）    engine modules add ocean

Lake/src/hair.js:2:18  MODULE_REQUIRED  '../js/engine/cloth.js'
旧パスをそのまま使えます。    engine modules add cloth

Lake  win-x64/NativeAOT  PLATFORM_REQUIRED  windows-native
製品用部品がありません。    engine modules add windows-native
PC 側の C++ ツールも未検出です。    engine doctor

Lake/src/car.js:1:1  MODULE_UNSUPPORTED  engine/physics  web-js
ブラウザでは SoftStep を実行できません。npm の cannon-es は別の計算結果になります。
```

CLI は非ゼロ終了と同じ内容の JSON（code、sdkId、target、file、line、specifier、dependencyChain、expectedHash、installed、next）を返す。`dev status` と画面の開発ログにも同じ位置を示す。未導入、未対応、依存先あり、ハッシュ不一致、オフライン不足、PC 側前提不足を別コードにする。破損を見つけたらその部品を使わず、正しい版を別領域で再検証する。既存の `JS_PACKAGE_MISSING` 等の npm 診断を隠さない。

### 6.4　版と所有権

**旧形式を凍結し、新形式を別契約にする。** 現状の `BinarySdkBinding.Load` は全ファイルを開いて照合する。目録外のファイルや欠落を拒否し、各公開 DLL の CoreCLR と NativeAOT のパス、ブラウザ用 profile 数、部品の組と順序も検査する。`sdk-components.ps1` の ValidateSet、`components.props`、`publish-engine-sdk.ps1` の期待名も固定。旧 `binary-sdk.json` の横へアドオンをコピーするだけでは成立しない。

| 記録 | 置き場所と責任 | 固定する内容 |
|---|---|---|
| 公開版 | `builds/<id>/EngineSdk/binary-sdk.json` v2 案 | SDK ID、source、ホスト RID、コア全件・profile、固定シェーダー契約、同梱するカタログの SHA-256。既存 ID は書換禁止 |
| カタログ | `EngineSdk/modules.json`、SDK 発行側 | ID、区分、正確な版、適用 SDK・ABI、依存、ホストと対象、公開名と旧名、JS/IL 等の必要ファイルと製品相対名、登録順、ライセンス、展開・取得量、アーカイブと展開目録の SHA-256。取得元は外の設定 |
| 部品 | `components/<id>-<sha16>/`、PC で共有 | 内容の一覧と検証対象。既存3部品は形式を維持。新規は目録自身の循環ハッシュを避け、カタログから目録とファイルを検証 |
| ゲームの指定 | `engine.modules.json`、ゲームの作者 | 直接使う機能、対象、明示的な動的入口、対象別の代替許可。版の変更は専用操作 |
| 解決済みの版 | `engine.modules.lock.json`、生成しゲームと一緒に保存 | schema、SDK ID と manifest／カタログの全 hash、直接・推移依存の ID、正確な版、全 hash、対象別の実装と登録、解決表の hash。絶対パスや秘密は含めない |
| 結び付け・出荷証拠 | `game-sdk-manifest.json` の次版、`game-product.json`、Cook・配布の記録 | 従来の binarySdk と profile に加え宣言・lock・対象別の入力指紋を保持。製品のファイル一覧、ライセンス、npm と利用した部品を追跡 |

宣言の例。版の範囲指定を作者に書かせず、生成側が SDK に適合する組を固定する。

```json
{
  "schemaVersion": 1,
  "addons": ["cloth", "ocean"],
  "targets": ["win-x64-dev", "web-js"],
  "include": ["src/parts/weather.js"]
}
```

この例の依存には ragdoll、distort、haze が加わる。Windows は布の C# 登録、Web は JS 計算を記録する。プラットフォーム別に開発機が違う場合は同じ lock にホスト別の取得一覧を持つ。Windows で iOS 用ツールを要求しない。同じ SDK 内に互換版を複数載せるまでは、更新で選べるのはその公開版に列挙された組だけ。個別版がなければ「変更なし」か SDK 移行を提示する。

**組み立てと検査。** コアの目録は常に全件検査する。新形式では各 profile の外部ファイルを所有部品 ID 付きの参照にし、選択した全依存の目録と実体を検査する。例えば CoreCLR だけのゲームは公開 DLL の CoreCLR 側を必須とし、NativeAOT 側の実体検査はそのモジュールを選んだ時に追加する。旧形式を読むときの検査条件は変えない。必須シェーダー、対象の公開 DLL、ソース参照禁止、パス・サイズ制限、NativeAOT への CoreCLR 専用物混入防止を残す。`eng/private/binary-sdk-layout.ps1` の現行本体460,000,000 B 上限は緩めない。任意化で肥大を隠さないよう全セットの重複除去前後も記録する。

- CLI が生成前・restore 前にゲームの固定先を照合し、選択した検証済みの props、DLL、Content、NuGet feed だけを使う。SDK 内の共有パスへゲーム固有の一覧を書かない。ゲーム別 `.cache` に lock と対象を鍵にした解決結果を作り、生成プロジェクトからは固定した共通 props を経由する。外部から任意の MSBuild 文を読み込まず、カタログの許可した参照を生成する。`tools/surface-cook/root` のように相対位置が固定されたツール群は同じ内部構成で部品に収め、呼び出し側に検証した部品ルートを渡す。`EngineSdk` 直下にあることを前提とする `Engine.AuthorShaderCook` 等も同時に切り替える。直接 dotnet の経路も検証がなければ明示停止する。
- `new-game`、`build-game`、`dev-game` とその watcher、`run/check`、`js-tool-product`、Cook、Web、iOS、release が同じ指紋を照合する。`BinarySdkReceipt` と開発用キャッシュは SDK、選択部品の全 hash、対象と有効な読み取りロックを要求し、条件が違えば再検査。削除済みファイルや古い生成コードを製品に残さないよう、新しい出力先で作る。
- 取得は同一ボリュームの一時領域で行い、取得バイトと展開後の両方を確認する。絶対名、`..`、大文字小文字だけ違う衝突、reparse point、想定外の出力と過大な展開を拒否。重複は検証済みで不変の実体間だけ hard link、利用不可ならコピーし必要空きを再表示。書き換えるゲームや製品とつながない。共有部品ごとに排他し、同時取得の勝者も再照合する。
- 全件確認後に同名の既存物を上書きせず確定する。ゲームの指定と lock 等は排他中に変更前の控え、変更一覧、確定印を使って切り替える。中断時は旧組へ復元してから再試行する。ほかのゲームの lock・使用中の部品・旧 SDK・保存には触れない。アンインストールも版単位に変え、共有物を丸ごと消す旧操作を新ストアに適用しない。

### 6.5　オフライン導入

1. 接続できる側で `engine modules export --locked --target win-x64-dev --out D:\LakeKit`。新規向けは `--sdk <id> --preset js-three` も用意する。導入器、コア、対象に必要な部品と依存、カタログ、長さと全 hash、第三者表示を集める。shaderc は再配布できる範囲を確認し、同梱できない場合は正規入手した指定 nupkg を利用者側の持ち込み feed に置く。ゲーム独自の npm tarball と lock、必要な外部 SDK は別欄で欠品を報告する。
2. 移送先で `install.bat -Offline -Source D:\LakeKit`、既存ゲームでは `engine modules restore --locked --offline --source D:\LakeKit`。ネットワークを試さず不足一覧を一度に返す。導入器の nuget.org 疎通判定、winget、オンラインの dotnet-install はこのモードで呼ばない。PowerShell、.NET、MSVC、Emscripten、Apple の前提は必要なものを別途用意する。
3. 既存の `NuGet.js.Config` と生成側 `NuGet.Config` は shaderc の送付先を nuget.org に限定する。オフラインでは検証済みのローカル feed にこの ID を明示割当し、他のネットソースを消した同じ設定を生成・通常ビルド・NativeAOT 用の派生設定に通す。NuGet の内容 hash と配布アーカイブの SHA-256 はそれぞれ検証する。npm もローカルの固定物から復元する。
4. 配布元の URL を ID に含めない。別経路で入手した信頼できる目録の hash、将来は署名を起点にする。同じ媒体にある hash だけで発行者は確定しない。`package-engine-sdk.ps1` のローカルパス・秘密・除外物検査、`links.json` の復元と第三者表示を部品単位と組み合わせ後の両方で維持。サーバー選定やアップロードはこの設計の前提にしない。

<a id="upgrade"></a>
## 7　既存ゲームの引っ越し

### 7.1　新しい SDK を入れただけの場合

旧ゲーム、旧 SDK、保存先は変更しない。現状の `eng/distribution/engine.ps1` はまず `current.json` を読み、`build-game.ps1` はゲームの `binarySdk.sdkRoot` と自分の位置が違うと拒否する。新版のランチャーは **new の既定だけ current** とし、既存ゲームでは `-Project` や作業フォルダーから `game-sdk-manifest.json` を先に引く。相対ルート、manifestSha256、profile、csproj、`sdk-path.txt` の一致と導入済みの信頼した SDK であることを確認してその版へ渡す。旧版に `engine.modules.lock.json` を要求しない。元の版がない場合はその ID の再導入または明示移行を案内する。別版で自動再生成しない。

### 7.2　明示して替える場合

1. **調べる。** `engine migrate --to <新ID> --plan`。旧版の SDK 参照、生成物と作者変更、npm、全ページとワーカー、パスの大文字小文字、動的な経路、保存形式を一覧にする。ソース上の `../js/engine/xxx.js` は、ビルド後の `src` の隣の `js/engine` を指す。SDK の版を固定しているのはプロジェクトと manifest。import を一括置換するだけでは移行できない。
2. **従来の振る舞いを確定する。** 旧 SDK の実際のファイルとハッシュからその版の対応表を作る。相対位置は親モジュールの URL から正規化する。入れ子の `../../js/engine/`、再 export、HTML 内のマップと scope、`new URL`、`.compute.ts`、`offload/`、`__engine*` 直接利用、独自の C# 登録も調べる。未確定の動的参照、改変された SDK、廃止 API や対象での挙動差は元位置と対処を表示して止める。
3. **候補を作る。** `engine migrate --to <新ID> --apply` で旧版の記録に一致することを再確認し、新 SDK から同名・同系統のテンプレートを隔離生成。生成時の原本、手元、新版の3者で突き合わせ、作者が編集した C#、HTML、JS、素材、独自設定を保持する。自動で併合できない差は候補側に残し、元のゲームに適用しない。旧版の原本が足りない場合も作者変更を上書きしない。
4. **結び直す。** `.csproj` の SDK ルート・Import・除外・hash、`NuGet.Config`、`global.json`、`Directory.Build.*`、`game-sdk-manifest.json` の binding と生成ファイル一覧、`sdk-path.txt`、`check.ps1`、README のリンクを一組で生成し直す。相対パスは最終位置に対して計算。`packages.binary-{coreclr,nativeaot,wasm}.lock.json` は対象分だけ候補で明示再生成し差分を出す。`.cache/product-restore-lock-v1` や古い製品・receipt は再利用しない。新しい指定と lock を保存。npm の版は移行と同時に更新しない。
5. **検証して確定する。** 候補で作成、ビルド、起動、保存→反映、意図的な失敗と復帰、必要な出力先を検証し、旧ゲーム名・`StorageId`、保存の読み戻しと表示を比較する。実データを直接使わず `--storage` で複製を指定。開発用 `.cache/js-dev-storage`、通常の `%LOCALAPPDATA%\LLMGameEngine\Games\<StorageId>`、Web の origin、iOS の bundle ID の変更を検出する。互換性が不明な保存は更新しない。最終位置を動かさず、旧セッション停止後にまとめて切り替える。`engine migrate --rollback` は移行前の記録から戻す。切替後の作者編集や新しいセーブは消さず、競合時には差分を出す。

| 旧ゲームで見つかるもの | 移行後と修正方法 |
|---|---|
| `import { Sway } from '../js/engine/cloth.js'` | cloth と ragdoll を固定。製品の同じ位置を保つので修正0行。整理するなら `import { Sway } from 'engine/cloth'`。両名は同じモジュール |
| `js-three` の標準ページだけ | prepare と照明はコア。従来の C# 5登録と有効な physics の扱いは下記の互換設定で保持 |
| `import('../js/engine/' + kind + '.js')` | 候補が分かるなら `include` に対象を列挙。不明なら旧版相当の互換セットを選び、対象外の名前を検出できるまで製品化を止める |
| ゲームが独自の three、import map、cannon-es を所持 | 実際の解決先と版を移行前後で比較する。Web にも SoftStep を期待している場合は非対応と伝え、対象変更か実装の明示選択を求める |
| `js-ecs-fast`、変換済み TypeScript、独自 Setup | テンプレート、使用 DLL、登録、元 TS と生成物の対応を確認。JS だけから不要と判定しない |
| 破損、名前衝突、Web の綴り違い、Worker や JSC で使えない依存 | 未解決一覧に旧パス、参照位置、対象、理由を表示。新旧対応が確定するまで旧 SDK を維持 |

**互換設定の終点。** 初回の移行は `legacy-js` を既定候補にする。旧版が提供した公開ヘルパー、5組の登録、旧 `EnginePhysics` の有効／無効、npm 優先順位と対象固有の選択を復元するための ID 一覧で、古い DLL を新しい ABI に混ぜない。旧版に存在しないものを自動で有効にしない。移行後、`engine modules trim --plan` で不要候補と参照の根拠を出し、明示操作でだけ減らす。旧相対パスは v1 を通じてサポートし、将来廃止する場合は事前診断と移行先のある別の互換変更として扱う。

<a id="steps"></a>
## 8　第2段階の提案と合格条件

見積は担当者1人の作業日、実装と代表確認の概算。外部への公開、長期性能評価、証明書取得、別機材の待ち時間は含めない。工程ごとに短い変更として新しい engine の先端へ合わせる。今回完了したのは設計のみ。

| 順 | 変更と効果 | 主な確認と戻し方 | 手間・リスク |
|---|---|---|---|
| 1 | **Windows 外部 ZIP の NativeAOT 部品を別送**。初回で約255 MB減。旧形式の固定先を保つ | 下記の往復検査。不成立なら従来の一括 ZIP へ戻す | 2〜4日・低。再導入と既存共有物の扱い |
| 2 | 所有目録を追加し現行フル版を横で照合。ランチャーを固定 SDK 優先にする | 未分類0、二重所有0、元の全パスと hash 一致を確認。異なる2版で同名ゲームを交互に開く。差があれば旧出力を継続 | 3〜5日・低〜中。並行開発のファイル追加 |
| 3 | v2 コアとカタログ、選択した依存の検証、ローカル導入・復元。C# の制作、検索、例、Slang、TS を別送 | 空キャッシュ、ソースなし、ネットなしで js-three を作り窓を出す。JS／HTML 保存で世代が進み、構文エラーでは旧画面を維持。shaderc 欠落、壊れた部品、余分なファイル、異なる SDK を拒否。game-three の作成と Cook を追加導入で回復 | 7〜12日・高。MSBuild と検証器の変更。旧 reader・旧配布を維持 |
| 4 | 公開名と旧名の共通解決、ゲームの lock、移行と Web 静的出力。最初に ocean で作成から出力まで試す | 同じゲームを旧名、新名、両名で表示。Web の相対 URL、スコープ、npm、Worker と欠品診断。移行中断・ロールバック・保存を確認。互換セットへ戻せる | 5〜9日・中〜高。動的な名前と複数ページ |
| 5 | C# 登録を選択式に。まず instances、その後 ragdoll、cloth、fracture、bounce。physics と offload は既存の登録経路を統合 | なし／ありで登録一覧、繰返し Reload と失敗後の旧ページ、タスクと GPU 資源の回収、同入力の結果を確認。CoreCLR と NativeAOT、ブラウザ JS を比較。数値契約を維持。問題時は旧登録セットに戻す | 5〜10日・高。世代をまたぐ配列、AOT、生成した計算コード |
| 6 | C# Web 共通、Wasm、surface、確認ツールを個別化 | browser-host は Slang 不要、surface は Cook 必須。Node 検査と実ブラウザの描画を別記。LLVM、Emscripten、adapter 欠落時に案内。旧ブラウザ入り一式と比較 | 3〜6日・中。固定 profile 数と共有 web |
| 7 | Mac 用 SDK 出力と lock、次に iPhone のソース不要なツール化 | Mac で空の SDK から開発・製品起動。iPhone は全シーンの収集、欠落の拒否、署名、実機起動、再起動と保存、終了。対象別に展開・ZIP を再測定。確認前は提供一覧で未対応 | Mac 6〜12日、iPhone 8〜15日・高。機材、JSC、シェーダー、署名 |

### 工程1の小さい変更

- `eng/package-engine-sdk.ps1` に選択式の分割出力を足す。**通常の非ブラウザ版**を入力に、既存の配布除外後の `binary-sdk.json`、`components.props`、`windows-native` の pin は維持。内側 ZIP に5件を同梱する処理だけを分ける。`distribution.json` に別 ZIP の長さ・hash・必要量を追加し、両 ZIP で同じ除外検査を実施。部品間をまたいで `links.json` が未取得のファイルを指さないようにする。今回測った browser:true の版に対して拒否条件を外さない。
- `eng/distribution/install.ps1` の「同じ manifest なら導入済み」判定と部品の状態を分ける。`-NativeAot` は PC 側の C++ 確認に加えて部品取得も選べるようにする。`engine modules add windows-native --source <folder>` で後から復元。従来の `SDK_COMPONENT_MISSING` には同じ操作を添える。旧版と同一の部品があれば実体を再照合して再利用する。
- 同じ入力で一括と分割の展開結果を比較。部品なしの新規導入→`new`／`dev`／編集→NativeAOT の不足診断→正しい部品を追加→`release` の自己確認、10秒の stats と終了→二度目の導入を通す。別テストで転送中断、異なる hash、破損した既存物を拒否し、前の製品・ほかのゲーム・current がそのまま残ることを確認。もとの一括版を生成する選択肢を残す。
- 計測は同じ入力での取得量、空キャッシュの初回追加取得、展開量、最初の表示と保存から描画まで。GPU は Windows の代表構成で排他実行。描画に関わる工程は近景、全景、短い移動を同条件で比較し、終了時の回収も確認。導入の成功と画質の受理は分ける。

<a id="choices"></a>
## 9　利用者が選べること

| 好みで変わる点 | おすすめ | 別の選択 |
|---|---|---|
| 最初から使える three.js の範囲 | **現行 r174 一式**。導入直後に loader や controls を使える | 標準ページだけで約2.14 MB削減し、残りは後付け |
| アドオンが見つからないとき | **追加コマンドと容量を示し、明示して取得**。保存だけでネットや lock が変わらない | 対話中に限り同じ内容を提示してその場で追加 |
| 旧ゲームの初回移行 | **互換セットで始め、後から減らす**。旧パスは維持 | 解析で確定したものだけを最初から選ぶ。動的経路が残るときは保留 |

### 設計の根拠をたどる入口

- [外部配布](engine-distribution-v1.md)と[公開 SDK の固定](engine-sdk-publication-v1.md)、[共有部品の分離](../eng/private/binary-sdk-layout.ps1)、[配布物の作成](../eng/package-engine-sdk.ps1)、[公開時の検証](../eng/publish-engine-sdk.ps1)。
- [JS の SDK 出力](../eng/private/sdk-js.ps1)、[追加 DLL](../eng/private/sdk-fast-soft.ps1)、[生成・全件照合](../src/Engine.Gameplay.SdkGenerator/BinarySdkBinding.cs)、[開発手順](../eng/binary-sdk/dev-js.ps1)、[JS の仕様と npm](../eng/binary-sdk/docs/js-backend.md)。
- [JS Web](../eng/binary-sdk/publish-js-web.ps1)、[C# Web](../eng/binary-sdk/publish-browser-game.ps1)、[Mac の記録](../plans/engine-mac-port-progress.md)、[iPhone の記録](../plans/engine-ios-port-progress.md)、[iPhone の JS 包装](../eng/ios/build-js-game-package.sh)。

本段階はソース・公開物の照合、依存の静的調査、サイズの測定まで。設計案のコマンドや組み合わせは実装・実機検証の前である。
