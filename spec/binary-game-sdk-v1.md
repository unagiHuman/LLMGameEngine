2026-10-21：browser-surfaceへ[Scene Light／距離LOD](scene-light-lod-v1.md)を統合。SceneGraphの3種照明・uniform値更新・共通C#のMesh選択を同じ9game source／7DLLから3RuntimeへBuildする。確認と起動は[進捗](../plans/instant-game-light-lod-progress.md)を参照。

2026-10-21：[G7のゲーム所有Cook／明示Reload](game-cook-reload-v1.md)をbrowser-surfaceへ統合。通常build-gameが自動Cookし、cook-game.ps1は独立した描画世代を生成する。固定Slang・Cook hostを配布し、src／sourcesをCompileしない。C#は3Runtimeともrebuild／restartと明示checkpoint／camera復元を使う。

# 独立ゲーム用 binary SDK v1

2026-12-16：既定の `sdk build` は Windows 用（`binary-sdk.json` の `browser: false`、部品は `windows-native`）。`sdk build --browser` または `export-binary-sdk.ps1 -Browser` では `browser: true` とし、従来の web、browser-wasm、windows-native の順で固定する。SSGI と自然環境の browser-surface 作例もこの指定が必要。旧版のフィールド省略を引き続き読み取る。

2026-10-21：[G7 Browser Host profile](browser-host-sdk-v1.md)を追加した。`browser-host`／schema32と[既存Sceneの `browser-scene`／schema33](browser-scene-sdk-v1.md)はCoreCLR／Windows NativeAOT／NativeAOT-LLVM browser-wasmの3Runtimeに対応する。[材質・影のbrowser-surface／schema34](browser-surface-sdk-v1.md)も3Runtimeへ対応する。新profileの `binariesPathWasm` は任意の後方互換fieldで、他の既存profileにWASMを許可しない。対象templateは計33種。エンジンsource不要の新SDKと、既存gameのSDK pinは分けて扱う。

2026-10-07。Windows x64 の固定ゲームテンプレートを、エンジンの source checkout に依存せず生成・Buildする配布契約。エンジンは検査済み IL DLL として配布し、ゲーム側の C# と生成コードを Compile する。AI と人間向けのエンジン source snapshot を同梱するが、ゲームの Build 入力には含めない。

W73「SDK・Package境界」の限定実装として扱う。長期計画§11の Code／State 分離と NativeAOT の rebuild／restart 方針を維持する。[Console内のゲーム・エンジンBuild分離](game-engine-build-separation-v1.md)とは利用経路を分ける。本書は実装の公開契約であり、全テンプレートの実Build／実行、GPU／UI、性能の受入結果は個別の report で確認する。

## 対象と前提

対象は `.NET SDK 10.0.403`、`net10.0`、`win-x64`、Release の CoreCLR／NativeAOT。ゲームに固定 `global.json` を生成し、SDK の roll-forward を無効にする。別SDK／TargetFramework／RIDを、同じ配布製品の対応範囲として受理しない。

PowerShell wrapper には PowerShell 7 が必要。`.NET SDK 10.0.403` は利用者が別途用意する。NativeAOT ではさらに Windows x64 の Visual Studio C++ Build Tools が必要で、MSVC 工具・library の選択は外部の installed toolchain に依存する。Windows のビルド入口は標準の Visual Studio Installer から vswhere.exe を探し、子プロセスの PATH にそのフォルダを加える。見つからない場合は `NATIVEAOT_VSWHERE_MISSING` を返す。Visual Studio Installer で「C++ によるデスクトップ開発」を選び、Build Tools をインストールまたは修復する。Windows SDK CPP library は固定 NuGet package から Restore する。描画には Vulkan loader／対応driverが必要で、配布 SDK が GPU 環境を提供するものではない。

ゲーム出力と利用者の `NUGET_PACKAGES` は短いpathへ配置する。検証では260文字のruntime DLL pathに対してMSBuildのcopyがMSB3030を返し、同じSDKを短いpathで全件Buildした。長いpathを全外部工具が扱えることは本契約へ含めない。実行済みの範囲と原本は[進捗](../plans/binary-game-sdk-progress.md)を参照する。

2026-10-19に[Scene API用profile](scene-game-sdk-v1.md)、[操作Window用profile](scene-window-sdk-v1.md)、[日本語UI用profile](scene-ui-sdk-v1.md)、[音声](scene-audio-sdk-v1.md)・[Gameplay](scene-gameplay-sdk-v1.md)用profile、2026-10-20に[G4用6profile](scene-g4-sdk-v1.md)・[G5用3profile](scene-g5-sdk-v1.md)・[G6用5profile](scene-g6-sdk-v1.md)を追加した。2026-10-21に[共通Game Host用profile](scene-host-sdk-v1.md)を追加した。利用できるテンプレートは次の33種類。schemaVersion は各ゲームテンプレートの版であり、binary SDK manifest の schemaVersion とは別である。

| `new-game.ps1 -Template` | templateId | template schemaVersion |
|---|---|---:|
| `game-skeleton` | `game-skeleton-v1` | 36 |
| `gravity-gate` | `gravity-gate-public-sdk-v1` | 1 |
| `gravity-gate-development` | `gravity-gate-public-sdk-development-v2` | 2 |
| `physics-walk` | `physics-walk-v1` | 3 |
| `physics-walk-development` | `physics-walk-v2` | 4 |
| `physics-mutable-development-legacy-v1` | `physics-mutable-v1` | 5 |
| `physics-mutable-development-legacy-v2` | `physics-mutable-v2` | 6 |
| `physics-mutable-development` | `physics-mutable-v3` | 7 |
| `physics-mutable-controller-development` | `physics-mutable-controller-v1` | 8 |
| `scene-game` | `scene-game-v1` | 10 |
| `scene-window` | `scene-window-v1` | 11 |
| `scene-ui` | `scene-ui-v1` | 12 |
| `scene-audio` | `scene-audio-v1` | 13 |
| `scene-events` | `scene-events-v1` | 14 |
| `scene-kit` | `scene-kit-v1` | 15 |
| `scene-flow` | `scene-flow-v1` | 16 |
| `scene-camera` | `scene-camera-v1` | 17 |
| `scene-tween` | `scene-tween-v1` | 18 |
| `scene-sprite` | `scene-sprite-v1` | 19 |
| `scene-flipbook` | `scene-flipbook-v1` | 20 |
| `scene-physics2d` | `scene-physics2d-v1` | 21 |
| `scene-tilemap` | `scene-tilemap-v1` | 22 |
| `scene-skeletal` | `scene-skeletal-v1` | 23 |
| `scene-animation-mixer` | `scene-animation-mixer-v1` | 24 |
| `scene-animation-state` | `scene-animation-state-v1` | 25 |
| `scene-navigation-npc` | `scene-navigation-npc-v1` | 26 |
| `scene-combat` | `scene-combat-v1` | 27 |
| `scene-spawn-wave` | `scene-spawn-wave-v1` | 28 |
| `scene-inventory` | `scene-inventory-v1` | 29 |
| `scene-dialogue` | `scene-dialogue-v1` | 30 |
| `scene-host` | `scene-host-v1` | 31 |
| `browser-host` | `browser-host-v1` | 32 |
| `browser-scene` | `browser-scene-v1` | 33 |
| `browser-surface` | `browser-surface-v1` | 34 |

## 配布物と依存

`eng/export-binary-sdk.ps1` は既知のGravity／Physics／Scene／Scene Window engine bundleの固定閉包から、familyごとのCoreCLR／NativeAOT用IL製品を準備する。公開APIの一覧と、実行に必要な推移assembly閉包を区別し、game projectは閉包のDLLを明示`Reference`／`HintPath`で参照する。engineのProjectReferenceとaggregate Engine.GameBundleの実行製品をゲームへ持ち込まない。

配布ディレクトリの主な内容は次の通り。

| path | 内容 |
|---|---|
| `binary-sdk.json` | 固定 SDK 契約、profile、Build payload の完全一覧・長さ・SHA256 |
| `lib/{gravity,physics,scene,scene-window}/{coreclr,nativeaot}/` | engine DLLと関連製品。Gravity／Physics CoreCLRは固定Roslyn／satelliteとReload sidecarを含み、Scene／Scene Windowは不要なproviderを要求しない |
| `build/` | 共通・family・template profile の MSBuild props、固定 framework download 宣言 |
| `packages/` | 固定依存 package と暗黙 framework download の `.nupkg` local feed |
| `tools/generator/` | `Engine.Gameplay.SdkGenerator` と自己完結した managed 依存製品 |
| `templates/` | 33種類のゲーム C# 雛形、descriptor、Content。[Animation SDK](scene-g5-sdk-v1.md)と[G6 Gameplay SDK](scene-g6-sdk-v1.md)を含む |
| `shaders/` | 固定テンプレート用の Cook 済み Shader／reflection等 |
| `new-game.ps1`／`build-game.ps1` | 独立生成・Restore・Build wrapper |
| `sources/` | Build と分離した AI／人間向け source snapshot と専用 manifest |
| `LICENSE`／`notices/`／`THIRD-PARTY-NOTICES.md` | engine と第三者配布物の license／notice／package metadata |

CoreCLR profile は `Engine.Reload.CoreClr`、固定 SDK の `Microsoft.CodeAnalysis`／`Microsoft.CodeAnalysis.CSharp` と satellite DLL、Reload の `.exe`／`.deps.json`／`.runtimeconfig.json` を維持する。NativeAOT profile は CoreCLR 専用 Reload／Roslyn 製品を参照しない。Gravity と Physics の Native 閉包も同一ではないため、family別の固定 Reference を使う。

`Silk.NET.Vulkan [2.23.0,2.23.0]` はゲームの `PackageReference` として保持する。これにより Silk.NET.Core、PlatformAbstractions、DependencyModel の推移 package／runtime metadata を NuGet graph に残す。第三者 DLL だけを HintPath に置き換えて package graph を消さない。Native profile は `Microsoft.Windows.SDK.CPP.x64 [10.0.26100.9169]` を Restore し、CPP の推移依存と `um/x64`／`ucrt/x64` library path を維持する。

ILLink／ILCompiler／win-x64 ILCompiler は固定 SDK と対応する `10.0.14` の package を feed に含める。通常の `packages.lock.json` に記録されない SDK の `PackageDownload` は `build/framework-downloads.json` で別に固定する。対象は .NETCore／WindowsDesktop／AspNetCore の win-x64 runtime と .NETCore NativeAOT win-x64 runtime、いずれも `10.0.14`。export時に固定 SDK の bundled runtime version と照合し、package archive は NuGet の contentHash 方式で検査する。署名を含む archive の単純 SHA512 を lock の contentHash と同一視しない。

ゲームの NuGet.Config は package source を clear し、SDK の local feed のみを参照する。製品 wrapper の Restore は出力先の一時 lock を使う。ゲームに runtime 別 lock があれば一時領域に複製し、`--locked-mode` で検査する。source lock がない初回の製品ビルドは、生成した lock を `.cache/product-restore-lock-v1` に保持し、以後の製品ビルドで同じ検査を行う。ゲームに lock を固定する場合は、該当 runtime の `dotnet restore` を明示実行する。Windows の lock ファイル名は `packages.binary-coreclr.lock.json` と `packages.binary-nativeaot.lock.json`。SDK にない新規 package をゲームへ追加する場合は、その依存を含む別の明示契約が必要である。

外部の installed .NET／MSVC 全bytes、利用者の展開済み NuGet cache は SDK payload manifest の認証対象ではない。local feed と固定 prerequisites の契約を、空の cache／新しい環境で実Restore・Buildする受入と区別する。

## Manifest と相対 binding

`binary-sdk.json` は `schemaVersion: 1`、`contract: engine-binary-sdk-v1`、固定 `sdkVersion`／`targetFramework`／`runtimeIdentifier` を持つ。`files` の各entryは SDK 相対 `path`、`bytes`、小文字hexの `sha256`。DLL、props、generator、templates、shaders、package archive、wrapper、設定、notice を含む、`sources/` 以外の完全な file 集合を記録する。manifest 自身の SHA256 は生成ゲーム側で固定する。

`profiles` の各entryは `templateId`、`propsPath`、`publicAssemblies`、`binariesPathCoreClr`、`binariesPathNativeAot` を持つ。公開 assembly の存在だけで実行閉包を省略しない。未知field、重複entry、範囲外path、転送先を変える link、欠落／追加 payload、長さ・hash不一致、Native profileへの CoreCLR専用製品混入を検査器が拒否する。検査上限は manifest 1MiB、payload file 4,096件、1file 512MiB、合計2GiB。

生成 csproj は SDK root と profile props をゲームからの相対pathで参照する。`EngineBinarySdkManifestSha256` と `EngineBinarySdkProfile` を固定し、`game-sdk-manifest.json.binarySdk` に同じ binding を保存する。SDKとゲームを相対配置ごと移動できる。同じhashの配布物へ移動することと、別版SDKへ更新することを区別する。更新時は明示的に再生成／rebindし、manifest の固定値だけを無検査で書き換えない。

wrapper は Restore 前にゲームの binding と SDK root を照合し、固定 manifest SHA／profile を指定して、毎回 SDK file 全bytesを検査する。そのBuildに限るnonce付きreceiptを子processに渡し、内側のCook wrapperとMSBuild propsは、SDK root・manifest hash・profileとファイル一覧・size・mtimeが一致した場合にのみ、この全量検査を再利用する。receiptが無い、異なる、または一覧・size・mtimeが変化した場合は再度全bytesを検査する。MSBuildのSDK／TargetFramework／RID guardは維持する。Buildの途中に内容だけを同じsize・mtimeで差し替えた場合、内側の照合では検出できないが、次のBuildの全量検査で検出する。意図的なBuild中の改竄や、外部工具／cacheのsnapshot lockを提供する契約ではない。Buildをまたぐreceiptの再利用は行わない。

ゲーム生成は SDK 内への出力を拒否する。SDK がゲームの子ディレクトリとして置かれる場合も、既存の別ゲームや無関係なfileを上書きしない。Build wrapper の製品出力は新しいディレクトリに限定し、ゲームsource／SDKと重ならない位置にする。生成projectの `Directory.Build.props`／`.targets` は外側の checkout から設定を暗黙継承しないための空ファイルである。

## 使用例

通常の操作は[ビルド操作ガイド](build-workflow-v1.md)を参照する。初回 `eng/engine.ps1 sdk setup`、配布Buildは `eng/engine.ps1 sdk build`。出力先の省略時、SDK export は入力と出力全件が一致する直前の世代を再利用し、失効時とゲーム製品は新しい世代を自動採番する。最後に絶対pathを表示する。ゲーム生成はNameだけ、ゲームBuildはmanifestを持つdirectoryまたは現在位置から選べる。以下の明示指定も維持する。

source checkout の root で、未使用の出力先へ export する。exportには checkout の固定工具／packageを用意する通常の前提があり、必要時に engine、generator、固定 Shader を準備する。配布 SDK を使う側のゲーム Build には元の engine project は不要。

```powershell
pwsh -NoProfile -File eng/export-binary-sdk.ps1 -OutputDirectory artifacts/binary-sdk/export-v1
```

exportしたディレクトリを `EngineSdk` として配置し、その親で実行する。ゲーム名は generator が受理する名前を使い、各製品出力は新しい場所にする。

```powershell
pwsh -NoProfile -File ./EngineSdk/new-game.ps1 -Template physics-walk-development -Name MyGame -OutputDirectory ./MyGame
pwsh -NoProfile -File ./EngineSdk/build-game.ps1 -Project ./MyGame/MyGame.csproj -Runtime CoreCLR -OutputDirectory ./Products/MyGame-core-01
pwsh -NoProfile -File ./EngineSdk/build-game.ps1 -Project ./MyGame/MyGame.csproj -Runtime NativeAOT -OutputDirectory ./Products/MyGame-native-01
```

`-Dotnet <dotnet.exe>` で利用する .NET host を指定できる。Build wrapper の `-BinaryLog <path>` はゲームの Build／Publish binlog を保存する。独立検査と generator の直接呼出しは次の通り。

```powershell
dotnet ./EngineSdk/tools/generator/Engine.Gameplay.SdkGenerator.dll --verify-binary-sdk ./EngineSdk
dotnet ./EngineSdk/tools/generator/Engine.Gameplay.SdkGenerator.dll --binarySdk ./EngineSdk --template ./EngineSdk/templates/gravity-gate-development --name MyGate --output ./MyGate
```

生成ゲームのディレクトリで通常の `dotnet build -c Release -r win-x64`、`dotnet publish -c Release -r win-x64 -p:PublishAot=true` も利用できる。これらは生成propsの検査を通る。wrapper はさらに Restore前のbinding検査、runtime別locked Restore、新規製品出力境界を実施する。

GPUを使うテンプレートの起動では SDK の `shaders/` をゲームの `--shaders` optionへ渡す。CPU headless の入力や検証CLIは各ゲームの既存契約に従う。binary SDKの配布だけで全テンプレートのUI／GPU／保存互換を認証したとは扱わない。

## AI 参照 source と engine 更新

AI と人間はまず `sources/README.md`／`sources/source-manifest.json` を読み、対応する `sources/src/Engine.*` の実装、`sources/spec` の公開契約、`sources/plans` の設計・現在地を参照する。source snapshotには engine C#／project／lock と資料を含め、bin／objなどの生成物を除く。

`sourceRevision` は export時の checkout の HEAD。dirty workspace を同じ commit の内容と偽らない。`sourceFingerprint` と source manifest の file 一覧・長さ・SHA256 が、実際にコピーした参照snapshotを識別する。uncommitted変更を含む場合があるため、revisionだけから source 全bytesや DLL を再現したと判断しない。exportはコピーした source のbytes／一覧を再照合し、受理した engine source／tool／package入力も最後に再照合する。DLLの識別は別の binary manifest で行う。

`sources/` 全体は binary payload 検査から外し、生成ゲームの `DefaultItemExcludes` と `Compile Remove` で SDK 内のC#をゲームCompileから除外する。AI参照sourceの編集／削除は、配布DLLの変更やゲームへのengine Compile追加を意味しない。source manifestは export時の出所であり、その後変更した参照fileを同じsnapshotとして追認しない。

ゲームの通常制作では公開 API を使い、ゲーム側C#とContentを変更してBuildする。engine実装を変える場合は元の source checkout で実装・検証し、新しい出力先へ SDK をexportする。その後ゲームを新SDKへ明示的に再生成／rebindし、実Build／実行と必要な保存移行を確認する。AI参照fileを patch しただけでengine変更を完了したとは扱わない。

## Runtime と Console の境界

CoreCLR のゲームBuildは既存engine ILを参照し、engine sourceのCscを実行しない。標準 .NET の analyzer／JsonSerializerContext source generation とゲーム固有の生成Targetは維持する。`Engine.Generators` は engine開発用の別CLIであり、既知ゲームの analyzerとして配布する必要はない。

NativeAOT は事前Compile済みengine ILとゲームを全体として ILC／linkする。独立native engine DLL、変更ゲームだけのnative link、動的managed assembly reload、別C ABIを導入しない。ゲーム変更で engine の C# Compile を省略しても、最終全体変換・link費用は残る。

source checkout の `ProjectCli.Open`／Consoleと、その候補Build・State保存・旧Runner保持・Reload／Restartの既存経路は維持する。binary SDKの独立生成・Build・standalone実行を、そのConsoleへそのまま開ける契約として拡張しない。SDK更新時のState移行も、長期§11およびゲームごとの明示契約・試験に従う。Windows以外、任意MSBuild project、任意package、新しい動的reload機構、全旧回帰／clean install認証は別の受入である。


2026-10-22: `browser-surface` のゲーム所有Cookは、primary GBufferLighting → SortedAlphaLayer → ToneMapも受け付ける。共通schema11／Vulkan ColorPlan34、通常33profileを維持する。影なし・単一既定alpha層の制約とGPU上のHDR／Depth合成は [deferred-sorted-alpha-v1](deferred-sorted-alpha-v1.md)、source-free 3Runtime／実GPUの結果は [進捗](../plans/instant-game-deferred-alpha-progress.md) を参照。

## 2026-10-25: source-free authoring / launch update

Current normal exports omit sources/; its manifest fields remain reserved for v1 compatibility and sourceFingerprint still identifies hashed source inputs. Read docs/getting-started.md, docs/api-index.md / .json and docs/profiles.json instead. The index reads distributed public DLL metadata with compiler XML summaries and lists each runtime variant. No evaluation tasks or answers are exported.

run-game.ps1 resolves the fixed host, pinned binding, new product and SDK shaders. GameWindow and the default Gravity host implement bounded smoke / scheduled keyboard controls; unsupported legacy Physics smoke and CPU-only window launches reject explicitly. The generic examples/state-checkpoint sources demonstrate owned game state and saved input/phase; generated games compile those as game code only.

For explicit no-cleanup operation, ENGINE_BUILD_KEEP_INTERMEDIATES=1 uses a new checked compiler generation on cache misses, retaining old compiler folders and all input/product/lock checks. eng/publish-engine-sdk.ps1 -KeepStaging retains the SDK staging tree. Normal publication integrity and current.json adoption remain unchanged.

## 配布時の共有

Windows の SDK 本体は SHA-256 が等しいファイルを同じ版内で NTFS ハードリンクにする。.NET のプローブ、MSBuild の HintPath、XML 補完、テンプレートの相対パスを維持できる。ファイルを直接編集すると同じ実体の別名にも及ぶため、配布物は不変として扱う。異なる版や部品同士はリンクしない。普通のファイルコピーでも利用できるが、ハードリンクを保たないコピーはその分だけ大きくなる。

`binary-sdk.json` の `components` に `name`、`sha256`、`bytes` を記録する。部品内の相対パス（区切りは /）を ordinal 順に並べ、各行を小文字 SHA-256、半角空白、パス、LF とした UTF-8 の SHA-256 で識別する。ローカル出力では SDK と同じ親の `components/`、公開先では `builds/<id>/EngineSdk` に対し `builds` と同じ親の `components/` に置く。移設時は必要な部品もこの配置でコピーする。欠落・改変は利用時に拒否し、取得は行わない。

- `web` はブラウザー用ランタイムと補完 XML、Web 出力を含む。LLVM の固定パッケージは別の `browser-wasm` 部品に置き、Web の DLL やシェーダーだけが変わっても再利用する。検索結果のブラウザー用のアセンブリ名は従来の論理名を保ち、実ファイルは部品内の `lib/` と本体の `lib/scene-window/coreclr/` を使う。書き出し時に全バイナリの一致を照合する。
- `windows-native` は Windows SDK CPP と NativeAOT 専用の runtime・ILCompiler。通常の Windows CoreCLR ゲームには部品不要。固定テンプレートが使わない ASP.NET Core と Windows Desktop の間接取得を無効にし、復元先はローカル feed に限定する。
- 検索の本文は `docs/api-search/entries-*.json.br`。全件は `. "$sdk/read-api-index.ps1"` の後に `Read-ApiIndex $sdk` で取得する。旧単一 JSON の読み出しにも対応する。

本体の公開上限は 460,000,000 B。各 SHA-256 のデータ長を一度ずつ数え、マニフェストを加える。2026-12-16 の IL 版約 394 MB に、同日の公開版の ReadyToRun 追加分 42,219,374 B を見込み、通常の変動に約 5% の余裕を設けた。部品のサイズは別に表示する。
