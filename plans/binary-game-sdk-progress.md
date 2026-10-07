# 独立ゲーム用バイナリSDK

2026-10-07。ユーザーの「エンジンDLLだけを配布して独立ビルド」「AIからエンジンソースは参照できるのが望ましい」により、main `4d9fe1b` から `codex/binary-game-sdk` で実装。[公開契約](../spec/binary-game-sdk-v1.md)。長期計画§3・§11・§12、104週計画W73のSDK境界とW23〜W28のRuntime方針を参照する。

## 実装

`eng/export-binary-sdk.ps1` が既知のGravity／PhysicsのCoreCLR／NativeAOT用engine IL閉包、8テンプレート、generator、固定Shader、依存local feed、MSBuild propsとwrapperを出力する。ゲームはDLLのReferenceだけでCompileし、元のengine checkoutとProjectReferenceを必要としない。固定.NET SDK 10.0.401／runtime pack 10.0.12、Windows x64、NativeのWindows SDK CPP 10.0.26100.9169を使用する。

AIには `sources/src/Engine.*`、`sources/spec`、`sources/plans` と参照専用manifestを同梱する。受理済みexportは847ファイルの参照snapshotの版・完全bytesのSHA256・fingerprintを記録する。`sourceRevision`だけで未コミット変更を同定したとはせず、export時workspace snapshotであることを明記する。通常のゲーム制作ではDLLを参照し、実装調査ではソースを読む。エンジン変更はsource checkoutで実装・検証後、新しいSDKをexportする。

生成ゲームは相対SDK pathとbinary manifest SHA256を固定する。Build payload全体の長さ・SHA256と完全inventory、profile、path、NativeへのCoreCLR専用製品混入を検査する。参照sourcesの変更・削除はこの検査とCompile入力に影響しない。親Directory.Build props／targets、NuGet feedsの暗黙継承を遮断し、SDK内feedだけでRestoreする。Core／Nativeのlockは別ファイルに保存する。

NativeAOTでは既成engine ILとゲームを全体ILC／linkする。既存source SDKとConsole／ProjectCli.Openは従来の経路を維持する。今回のbinary SDKのConsoleへの接続、他Target、実GPU／UI、長期性能、SDK更新の自動rebindingは後続である。

## 検証

受理済み配布物は `artifacts/binary-sdk/EngineSdk`。`binary-sdk-export/6f757d9ca20242dcbb2fb6025624188a/report.json` がpassedで、Build payload 328ファイル・439.78MiB、13 package、8 profileを含む。4 engine bundleとgeneratorの既存受理cacheを使い、最後に入力・出力の完全bytesを再照合した。

`eng/verify-binary-sdk-games.ps1 -BuildOnly` の `b16-v2/report.json` は8テンプレート×CoreCLR／NativeAOTの全16ケースがpassed。私有の空NuGet cacheとSDK local feedのみでRestoreし、CoreCLR Build／Native publish、単一ゲームRestore graph、engine ProjectReference 0を確認した。`compile-matrix-v1/report.json` は実binlog16件の232検査passedで、各成功game Csc 1、engine project／Csc 0、SDK sourceのCompile混入0、engine DLL Referenceを確認した。Native8件では実ILC taskも確認した。Build全件でwarning／error 0。このmatrixはCPU実行を行わない。

`eng/verify-source-sdk-compatibility.ps1` の `artifacts/binary-sdk/source-compatibility-v3/report.json` は、旧mainのgenerator5ソースから独立baselineを作り、既存8テンプレート・109ファイル・804,956bytesをmanifestも含め完全一致で確認した。engine source／生成ゲームのBuildはこの互換helperでは実行しない。

`source-game-code-equivalence-v1/report.json` は全8のSource／binary SDK生成を同じゲーム名で比較し、全C#・Contentの91ファイル・735,883bytesが集合と全bytes一致した。project／config／manifestの意図したbinding差は比較から除き、全生成file inventoryへ記録した。Build／CPUの証明とは区別する。

`eng/verify-binary-sdk-boundaries.ps1` の `boundaries-v3/report.json` は38 NoBuild検査passed。移動／末尾separator、sources absent／同mtime変更／invalid C#追加／source manifest変更・削除、DLL欠落／同size同mtime破損／混在、generator欠落・破損、duplicate／escape／余剰hidden payload、NativeへのCoreReload／Roslyn混入、unknown profile／schema／SDK版／manifest pin変更を実export SDKのverify CLIで確認した。Compile・Runtimeの証明とは区別する。

最終SDKの `isolation-v1/report.json` は73検査passed。SDKをゲームの子へ置いて生成後、親treeごと移動し、参照sourceへinvalid C#と壊れたsource manifestを追加してcold CoreCLR Buildした。その後sourcesをSDK外へ移し、別の空consumer cacheでcold Buildした。ゲームDLLとPDBは全351,136bytesが一致した。同size・同mtimeのengine DLL破損をRestore前に拒否し、既存製品の全hashを保持した。CPUは実行していない。`compile-isolation-v1/report.json` の28検査は、両binlogの実Csc入力からSDK sourceのCompile混入0・engine project/Csc 0を確認した。

`path-guards-v1/report.json` は12 NoBuild検査passed。source root／ancestor／nested sourceと製品出力ancestorのjunctionを拒否し、元targetのbytesとspy Dotnet実行0を確認した。検証用junctionは回収済み。

`games-v2/report.json` はfailedを維持する。先頭のGravity2テンプレートとPhysics WalkのCoreCLR／NativeAOT計6ケースはCPU1,556検査、別PID再開8件、完全save／state比較12件・24,285,012bytesがpassed。Physics Walk Development CoreCLRの既存詳細検証はstructure確認後、legacy-80で600秒の上限に達した。このケースと残るCPU全回帰は未確認である。後続の独立Compile／Native publish全matrixとCPU成功範囲を区別する。

`representative-cpu-audit-v1/report.json` はこの成功6ケースの原本14 report／1,556検査と8別PID再開を再照合し、追加23件・42,406,942bytesのCore／Nativeの全state／save／再開データ一致を確認した。元matrixのfailedと未受理10ケースを維持し、ゲーム再実行は行わない。`final-payload-comparison.json` と両SDK実bytesの再hashで全DLL／generator／props／package／template／Shaderの一致を確認し、最終SDKとの差はwrapper出力ancestor guardだけと識別した。この監査を最終wrapperでのCPU再実行と称さない。

## 失敗原本と修正

初回exportは署名NuGet archiveのraw SHA512をlock contentHashと比較して拒否した。固定SDKのNuGet.Packaging APIで署名を考慮するcontentHashを検査し、配布archive全bytesは別にSHA256へ固定した。`binary-sdk-export/c533380e0e5b42429e097fded8518ff5/report.json` はfailedを維持する。

最初のcold consumer Restoreは、通常lockに入らないSDKのimplicit PackageDownload 3件をlocal feedに含めずNU1101となった。固定framework download4件（NativeAOT runtimeを含む）を専用manifestに追加し、固定SDKのruntime版と照合する。共有NuGet cacheへのfallbackは行わない。

生成SDK root末尾separatorのCACHE_PATH_ESCAPEをcanonical rootの末尾除去で修正した。CoreCLR Reload apphostがContentのassembly候補としてDLLより先に選ばれるMSB3246／CS0234を、明示HintPathの探索へ修正した。NativeのNuGetPackageRoot末尾separatorに依存したlibrary pathも、明示separatorで修正した。失敗Buildのbinlog／logは保持する。

検証helperではhidden file削除時の属性検査、複数Get-Command候補、Git safe.directoryのseparator、binlog reflection引数のPSObjectを修正した。これらはhelper失敗として原本を保持し、実製品の成功へ置き換えない。

`build-matrix-v1` はNative Buildで、存在するruntime DLLの260文字pathをMSBuildのcopyが見つけられずMSB3030になった。SDK payloadは変えず短いfixture pathの `b16-v2` で全16ケースを確認した。Windows工具の長いpath制約を無制限に受理する契約にはしない。

## 清掃

`artifacts/binary-sdk-cleanup.json` がpassed。検証終了後、旧SDKコピー、私有NuGet cache、game中間物／重複製品の84ディレクトリと369件の空ログを削除し、15,459,568,779bytes（約14.40GiB）を整理した。18件の旧SDK manifestと38件の最後のraw Restore graphを退避した。Core／Native交互Restoreで上書きされるobjは各Runtimeの固定原本ではなく、実Csc入力は別のbinlogへ保持する。

配布SDK1組、report／binlog／非空ログ、生成ゲームSourceとCPUの完全state／saveは保持し、残す2,388ファイルの全hash不変を確認した。共有engine／CLI／NuGet／工具cacheは今回の私有清掃対象に含めない。正式な全旧回帰・clean install／GPU受入や高速化の実測を完了したとは扱わない。
