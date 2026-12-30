# エンジン SDK の外部配布 v1（J26）

2026-12-30。外部の主な入口は js-three。Windows 開発に必要な本体と、製品用の部品を分ける。外部へ上げる場所と時期はユーザーが決める。

## 配布物の形

- 本体 `engine-sdk-<id>-windows-x64.zip`。中に 1 フォルダ `engine-sdk-<id>/` があり、次を含む。
  - `install.bat`、`install.ps1` は Windows PowerShell 5.1 で起動し、必要な PowerShell 7 を確認する。
  - `engine.cmd`、`engine.ps1` と部品照合用の `modules.ps1`（PowerShell 7.5 以上）。
  - `engine-sdk-<id>.zip` は SDK 本体（`EngineSdk/`）。`-AllInOne` の場合だけ NativeAOT 用の部品を含む。
    SDK の中で同じ内容の file（`lib/` と `tools/` の hard link など）は 1 回だけ入れ、`links.json` に残りの名前を書く。導入時に hard link（できなければ copy）で戻す。
  - `distribution.json`：id、元の commit、SDK の `binary-sdk.json` の SHA-256、内側 ZIP の SHA-256・大きさ、展開後の大きさ、最も深い path の長さ、除いた物。
  - `README.txt` は導入手順と署名なしの警告。
- 標準では横に `windows-native-<id>.zip`（約255 MB）。`distribution.json.windowsNative` にファイル名、長さ、SHA-256、展開量を記録する。ZIP 内の `module.json` は配布 ID と本体目録のハッシュに結び付く。部品は `components/windows-native-<sha16>/` に入り、本体とハードリンクを共有しない。
- 分割版では `addons-<id>.zip`、`csharp-<id>.zip`、ブラウザー入りの場合は `csharp-web-<id>.zip` も横に置く。`distribution.json.packs` に各 ZIP の名前、長さ、SHA-256、展開量を記録する。C# Web は csharp を先に追加する。js-three の Web 出力はコアに含む。
- 横に `SHA256SUMS.txt`（各 ZIP、内側 ZIP、導入用 file）と `package-check.json`（下記の検査結果）。
- 作り方：`pwsh -NoProfile -File eng/package-engine-sdk.ps1 [-Sdk <EngineSdk>] [-OutputDirectory <dir>]`。既定の入力は `artifacts/engine-sdk/current.json` が指す公開 SDK、既定の出力は `artifacts/engine-package/`（git 対象外）。
- 一括版はブラウザーなしの SDK を使い、別の出力先に `-AllInOne` を指定する。

### 部品を足す

本体だけで作成、開発、保存反映ができる。ゲームのフォルダーで `engine modules list` を確認し、製品化時に同じ版の ZIP を入手して `engine modules add windows-native --source D:\Downloads` を実行する。ZIP 自体のパスも使える。`install.bat -NativeAot` は同じフォルダーの部品も入れる。`get.ps1 -NativeAot` は部品も取得する。

導入時に版ごとの `builds/<id>/distribution.json` を残す。ZIP の長さと SHA-256、展開した部品のパスと内容のダイジェスト、バイト数を照合し、最後にディレクトリを移す。既存の同一部品は再照合して共用する。新規ゲームは current、既存ゲームは同じ導入先にある固定版を選ぶ。固定先が不明または不一致なら元の版を案内し、別版へ移行しない。

### 中に入れない物の検査

`package-engine-sdk.ps1` は ZIP を作る前に全 file を読み、次が 1 つでもあれば一覧を `package-check.json` に書いて止まる（`PACKAGE_CHECK_FAILED`）。

- 手元の path：`<drive>:\Users\<name>\` 形（UTF-8 と UTF-16 の両方）と、作った人の user 名に続く区切り文字。
- 秘密に見える文字列：秘密鍵の PEM、GitHub token、Anthropic・OpenAI・Stripe・AWS・Slack・Google の key 形。
- file 名：`.gif`、`.pdb`、DLSS・NGX・Streamline、`.pfx`・`.snk`・`.p12`・`.key`、`.env`、CesiumMan。
- `.nupkg`（圧縮済みの部品）は名前だけを見る。中身は nuget.org の公開 package。

2026-12-20 の公開 SDK（`20261220-094544-fa64eca`）はこの検査で止まる：engine の DLL 141 個が PDB の path（CodeView）に、`shaders/material-default/*.source-map.json` が CallerFilePath に、build した worktree の絶対 path を持つ。J26 で SDK の export 中だけ `PathMap=<checkout>\=/_/` を環境変数で全 compile に渡すようにした（`eng/export-binary-sdk.ps1`、`sdk-compile.targets` の key に印）。以後の SDK は `/_/...` になる。開発用の通常 build（Directory.Build.props）は変えない。

### 除く物

- `scene-skeletal` template と `CesiumMan.glb`、その profile `scene-skeletal-v1`（`binary-sdk.json` の files と profiles から除き、その SHA-256 を `distribution.json` に書く）。模型は CC BY 4.0 だが、texture の Cesium ロゴは Legal Mark の条件で「この模型以外の使用に権利を与えない」。作ったゲームにそのまま載せて配れないため、配布物からは除く。SDK 例 `threejs-discoverability` の `animation` だけがこの模型を読む（配布物では読めない）。
- browser 用 profile、Wasm、SSGI・nature preset は既定の Windows SDK に元から入っていない。
- shaderc の native は入れない（JS ゲームの初回 build が nuget.org から取る）。libnode は engine 独自の build なので SDK の `packages/` に入る（J27）。
- DLSS は engine の外の別 module（NVIDIA の条件）。SDK に無い。

## 版の名前と更新記録

- 版は公開 SDK の id（`yyyyMMdd-HHmmss-<commit7>`）をそのまま使う。配布物の file 名にも入る。新しい公開 SDK から作り直した配布物は新しい版。
- 更新記録は、前の配布版の commit から今の commit までの `git log --first-parent origin/engine` の merge 行と、`plans/history/*.md` の該当行から作る（人が短く書き直す）。互換が切れる変更（.NET SDK の版、template の schema、保存形式）は先頭に書く。
- ゲームは SDK を相対 path で指し、`binary-sdk.json` の SHA-256 を pin する。新しい版を入れても既存のゲームは前の SDK を指したまま（`builds/<id>/` を並べて置く）。移る時は新しい SDK で作り直すか、明示して付け替える。

## 置き場所の候補（ユーザーが決める）

| 候補 | 長所 | 短所 |
| --- | --- | --- |
| GitHub Releases | 1 file 2 GiB まで、版ごとの記録、SHA-256 を並べて置ける | 公開 repository が要る（private なら招待した人だけ） |
| Google Drive などの共有 | すぐ渡せる | 版の管理と改ざん確認は人手、大きい file は警告画面が出る |
| 自前の web site / object storage | URL と寿命を自分で決める | 費用と運用 |

## GitHub で作る（2026-12-27）

`.github/workflows/sdk-release.yml` を手で起動すると、GitHub の Windows で次を順に行う。

1. `engine` の先端を短いフォルダに取得し、`sdk setup --browser`、`publish-engine-sdk.ps1 -Destination C:\s -Browser`、`package-engine-sdk.ps1` で配布物を作る。`surface-sdk` の Windows 用見本は WindowsDeferred の最低限の能力（StandardHalf 3 面と ID、D32、tone）を宣言して Cook する。実行時は選択した GPU を照会する。
2. 別の、repository を持たない Windows で、ZIP の SHA-256 を照合し、`install.bat -Yes`、二回目の導入、js-three のゲームの作成、CoreCLR の build、部品追加、NativeAOT の build、`engine web`、C# と C# Web 部品の導入、削除を行う。
3. 両方が通り、下書き作成を選んだときだけ、**下書き**の Release に本体と追加 4 ZIP、`SHA256SUMS.txt` を置く。公開は人が内容を見て行う。

- 前提：`libnode-<version>` の Release に engine の libnode の package があること（`eng/libnode/README.md`）。中身は SHA-512 で照合する。
- GitHub の Windows には GPU が無く、描画（自己確認）は飛ばされる。公開前に、GPU のある Windows で `install.bat -SelfTest` を一度通す。

## 署名

この版は署名しない。影響：

- 外側 ZIP を browser から取ると Mark of the Web が付き、Explorer で展開した `install.bat` を開くと SmartScreen の「Windows によって PC が保護されました」が出ることがある（詳細情報 → 実行）。
- `install.ps1` は `-ExecutionPolicy Bypass` で起動するので、PowerShell の実行 policy では止まらない。内側 ZIP は .NET で展開するので、SDK の DLL には印が付かない。
- 作ったゲームの exe も署名されない（遊ぶ人の PC で同じ警告）。
- 改ざんの確認は `SHA256SUMS.txt`。署名（Authenticode、証明書の費用）は利用者が増えてから決める。

## 導入（install.bat → install.ps1）

1. PC：Windows x64、空き約 4 GB、導入先の長さ（`distribution.json` の最も深い path + 導入先 ≤ 250 文字）。長い path が無効なら浅い場所を勧める。既定の導入先は `C:\EngineSdk`、`-InstallDir` で変える。
2. 前提：PowerShell 7.5 以上、.NET SDK 10.0.403、（NativeAOT を作る人だけ）Visual Studio C++ tools。無い物は「何を・どこから・どの大きさ・管理者が要るか」を示して同意を得てから入れる。
   - PowerShell 7：winget（Microsoft.PowerShell、UAC あり）。winget が無ければ公式 URL を示して止まる。
   - .NET SDK：Microsoft の `dotnet-install.ps1` で `%LOCALAPPDATA%\Microsoft\dotnet` へ（管理者不要）。既存の 10.0.403（DOTNET_ROOT、PATH、Program Files）があればそれを使う。
   - C++ tools：`-NativeAot` の時だけ winget で Build Tools と VCTools workload（管理者、3〜6 GB）。無くても開発・CoreCLR build はできる、と表示する。
3. Vulkan：`vulkan-1.dll` を `vkCreateInstance` / `vkEnumeratePhysicalDevices` で呼び、GPU 名と Vulkan 版を出す。1.3 の GPU が無ければ driver の更新を示す。
4. SDK：内側 ZIP の SHA-256 を確かめ、`<root>\builds\<id>\EngineSdk` と `<root>\components\` へ展開する（公開 SDK の store と同じ形。`sdk-components.ps1` が部品を見つける）。`<root>\current.json` に id、SDK、`binary-sdk.json` の SHA-256、使う dotnet・pwsh、入れた前提を書く。
5. `engine` コマンド：`<root>\bin\engine.cmd`。PATH（user）へ足す前に聞く。`engine new <template> <Name> [folder]`、`engine dev [...]`、`engine build`、`engine check`、`engine release`、`engine sdk`、`engine doctor`、`engine uninstall`。後ろの option は SDK の script へそのまま渡す。
6. 自己確認：導入先の下の一時 folder に js-three ゲームを作り、build、`--self-test`（`JS_GAME_SELF_TEST PASS`）、削除して 1 行で報告。nuget.org に届かず libnode も cache に無ければ、理由と次の手を示して飛ばす。
7. 二回目：同じ SDK が入っていれば「already installed」と言い、展開も自己確認もしない（`-SelfTest` で再実行）。
8. `-Uninstall`：SDK・部品・bin・記録を消し、PATH から外す。前提は残し、消し方を示す。
9. 失敗はすべて `ENGINE_INSTALL_<理由>` と次の手を出して exit 1。

`-WhatIf` は調べるだけで、取得・導入・書込みをしない。試験用に `ENGINE_INSTALL_SIMULATE=<list>`（`arm64`、`low-disk`、`no-pwsh`、`old-pwsh`、`no-dotnet`、`no-vulkan`、`no-vulkan-device`、`no-msvc`、`no-winget`、`offline`）で「無い」状態を真似る。

## 製品の第三者表示

- SDK の `notices/` に libnode（`LICENSE`：Node.js と同梱物、`NOTICE.txt`）、shaderc native（nuspec と Apache-2.0 本文）、Node-API binding（MIT）を加える。
- 製品は横に `THIRD-PARTY-NOTICES.txt` を持つ。中身は SDK の `notices/product/engine.txt`（C# 製品：engine、Lato、three.js r187 の LTC 表、Silk.NET、DependencyModel、PlatformAbstractions、.NET runtime、FSR 1、NIS）か `js.txt`（JS 製品：engine の分 + three.js r174 と decoder、libnode、Node-API、shaderc）。`build/js.props` が js を選ぶ。`<EngineProductNotices>none</EngineProductNotices>` で外せる。
- `THIRD-PARTY-NOTICES.md` は部品・license・製品に入る物・表示の場所・どの製品かの表。
