# W12〜W20: 検索・診断Alphaの進捗

更新日: 2026-10-01。ユーザーの「W20まで進めれるところまで」に従い着手。Windowsを先行し、原計画/実装/実行証拠を分ける。

入口: [現在の週](current-week.md)、[事前受入](../spec/w12-w20-windows-acceptance.md)。Source開始点は`632f572`、W11実装の受入点は`e1b2230`。

W12の公開smoke課題はScene合法修正、C# Asset Importer、診断不具合の3種を実装前に固定。LLM実token/人間時間等の取得不能を実測値にしない。G2全体と未公開30課題評価は未完了。

W13〜W16は再構築可能なRepository Index/Roslyn cooker/query/impact/Context/MCP、W17〜W20はbounded telemetry・Asset cook・FrameBundle・別Runner・Checkpoint/Replay差分を実装した。W1〜W11証拠は維持。保存Source `bae20ca`のfresh cloneで実GPUを含む全体受入、同Sourceのhosted CPU CIが成功。ログ負荷の5%目標とG2の未測定指標は残る。

## 実装した範囲

|週|Windows先行の範囲|明示して残す制限|
|---|---|---|
|W12|3公開smoke課題を実装前に凍結し、実行操作・失敗・修正・コマンド所要時間を保存|実モデルID/token、人間介入時間、初回原因特定時間、LLM失敗率は未取得。G2はpartial。未公開30課題と全dump比較なし|
|W13|全文/trigram、全Source hashと版、生成元優先、page/cursor、INDEX_STALE、outside-root/junction拒否|IndexはSourceとは別の再生成物。queryごとにscope全hashを検証する|
|W14|固定SDK CoreCLR Roslyn cooker、同名/overload識別、定義/参照/階層/呼出関係、両Runtime query|明示compile profile。一般MSBuild loader/全Source Generatorは未実装。formal core/courseはpartial binding|
|W15|descriptor/source-map実hashからMotionのfield→Component→Scene/System/Scenario、型付きcourse関係|旧1軸とcourseを分ける。Prefab等はunresolved|
|W16|metadata/cursorを含むUTF-8 byte/token budget、code/schema/test/診断のContext、8 toolsのread-only MCP|1 byte=1保守的budget unitは実LLM token数ではない。Source変更後は再indexが必要|
|W17|allowlist付き構造化Telemetry、rate/ring上限、accepted/dropped/evicted/rejected counters|Replayの必須入力/Stateは別のlossless経路。ログの近接だけで原因としない|
|W18|glTF2 TRIANGLES/POSITION/unsigned indices/baseColorFactorの限定cook、壊れたAssetの拒否、同Build/State画像Bundle|glTF meshの描画、skin/animation/texture等は未実装。診断canvasはW11 boxes|
|W19|実RunnerがSimulation/GPUを所有する別process、version/sequence IPC、実Kill後のConsole応答/paintと最終frame/log保持|Checkpointはexact prefix再構築で、一般ECS buffer/RNGを直接保存・復元する形式ではない|
|W20|metadata差Tick0とGameplay差Tick36、Entity/field差分、実Build/Source/input/test/Context/frameの失敗Artifact|凍結したScene設定不具合DOOR36対SUCCESS55。未公開code-bug benchmarkではない。検索/ログ性能は機能受入と別判定|

## 候補の実行と修正

失敗した証拠は上書きせず保存した。下記はdirty worktreeや既存Buildを用いた候補確認であり、保存Sourceの正式採用とは区別する。

|証拠|結果と修正|
|---|---|
|`w20-preflight-diagnostics-20261001-074211-233`|CPU 52検査成功。初期CoreCLR log負荷19.73%で5%未達|
|`w20-preflight-repository-20261001-074401-070` / `w20-repository-repair-20261001-075110-527`|小budgetのmetadataが上限を超えた候補を保存。省略理由/続き参照を残すbounded表現へ修正後cooker48検査成功|
|`run-20261001-080156-026`|既存W1〜W11/GPU成功、Repository restoreで共有lock contextが不一致。依存追加を意図してlockを作成後、cookerもwin-x64/PublishAot=trueでrestoreしCoreCLRでbuildするよう統一|
|`run-20261001-081214-153`|既存W1〜W11/GPUとquery fixture成功、2 cookの同code/span compiler診断が順序不一致。診断の全文/位置をtie-breakに追加し、unresolved IDも全文hashを含めて一意化|
|`w20-repository-candidate-20261001-082311-059`|87検査成功、2 cook/8 API/MCP/両Runtimeの全文一致。100k LOC p95はCoreCLR67.096ms、NativeAOT58.9859msで1秒目標達成|
|`w20-diagnostics-candidate-20261001-082631-455`|PowerShell自動変数Inputとの引数名衝突で停止。TapePathへ改名、失敗のstack/位置保存を追加|
|`run-20261001-083718-123`|既存W1〜W11/GPUとRepository87検査成功。Runner8 DLLは正しかったが検査の想定順がOrdinalと逆。集合/各SHA/集約BuildHashは維持して期待順を修正|
|`w20-repository-candidate-20261001-084337-158`|87検査成功、p95 CoreCLR68.6703ms/NativeAOT59.5339ms。更新Sourceからの実診断Contextを保存|
|`w20-diagnostics-candidate-20261001-084512-217`|82統合検査/33コマンド成功。各Runtime CPU52/UI19、実GPU3captureと実Kill/復元/実compiled診断を確認。log負荷CoreCLR19.1199%/NativeAOT24.4946%は未達|

ログ性能の改善ではイベント数・検証内容・3warmup/7交互sample/20全replay・5%目標を維持した。実装前に`telemetry-canonical-v1.json`の108受理/拒否観測を凍結し、既存52検査内で境界値を補強。RawのASCII canonical文法/同Int64 parse、UUIDのlowercase D文法/同Guid parse、Queue容量予約を採用し、検証用の文字列生成と再配置を削減した。

`w20-telemetry-preflight-20261001-085122-356`は両Runtime52/108観測・raw同値、CoreCLR26.1816%/NativeAOT19.6648%。別のstackalloc format候補`w20-telemetry-span-preflight-20261001-085615-816`も機能/raw同値でCoreCLR34.8318%/NativeAOT17.2002%。両方5%未達で、性能の一様改善は証明していない。測定方法のSource hashは変更せず保存し、選択理由は`w20-telemetry-selection-20261001-090000-543/selection.json`に残した。正式性能は保存Sourceのfresh/CIの各実測値を採用する。

## 再現と起動

PowerShell 7で`eng/bootstrap.ps1`、`eng/bootstrap-shaders.ps1`、`eng/verify.ps1 -Gpu`。新規runにRepository/Diagnostics/development-loopを既存回帰と一緒に保存する。`-Gpu`なしはGPU/UI未検証。

保存SourceをCommitして作業ツリーをcleanにした後、`eng/verify-clean.ps1 -Gpu`で同一PCの新規cloneを確認する。hosted CPU CIは別証拠。Sourceの実byteはGit blob、生成物はreportのSHA256と集合へ照合する。

検証済みGPU runを選び、次のコマンドで可視診断Consoleを起動できる。Evidenceを変更せず新しいplay sessionを作る。

```powershell
pwsh -File .\eng\open-diagnostics.ps1 -EvidenceDirectory artifacts/windows-foundation/<passed-run-or-clean>/execution
# CoreCLRを選ぶ場合は -CoreClr を追加
```

通常runの場合は`/execution`を付けない。Play/Pause/Step/Reset/Capture/Run input/Checkpoint/Restore/Kill Runner/Ping UIを備える。人間による可視操作・DPI・keyboard・他GPUの使用感はまだ受入していない。

## 保存Sourceの最終証拠

Source保存点: [`bae20ca11bbaf8cc0b1c4b8ac85cb2bcbd45a07e`](https://github.com/unagiHuman/LLMGameEngine/commit/bae20ca11bbaf8cc0b1c4b8ac85cb2bcbd45a07e)。Source候補の部品検証・独立レビュー後にCommitし、そのSourceのfresh cloneを初の完全統合正式runとした。

|対象|証拠と実測|
|---|---|
|同一PC fresh clone|[reproduction](../artifacts/windows-foundation/clean-20261001-090323-416/reproduction.json) / [全体report](../artifacts/windows-foundation/clean-20261001-090323-416/execution/report.json)。空NuGet cache・新SDK/Slang展開・両Runtime・実GPU、status passed。Source287件、declared生成物3980件＋root report、primary24commands/11checks|
|W1〜W11回帰|数値各3155とraw、Scene/ECS/CLI/Component/Runtime編集、実GPU/Compute/旧GameView、W11各116headless/35GPU-UI/13 cases×fresh2の全1988State/5 course frames/4 depth対照を維持|
|Repository|[report](../artifacts/windows-foundation/clean-20261001-090323-416/execution/repository/report.json): 統合87、cooker48、両Runtime query fixture各43、完全fixture14Symbol/5Call/2Hierarchy。2 cookと8 API/MCP全byte一致|
|formal binding|authoring/contracts/simulationはcomplete、coreはpartial/unresolved3、courseはpartial/unresolved125。明示compile profileでSource Generatorを全実行していないことをcoverageに保存|
|診断|[report](../artifacts/windows-foundation/clean-20261001-090323-416/execution/diagnostics/report.json): 統合82checks/33commands、各CPU52（canonical境界108も検証）/UI19/実GPU3captures。別process実Kill、State/frame/log保持、Checkpoint suffix、実compiled Source/test/Context/frame対応を確認|
|凍結不具合|[実compiled diagnosis](../artifacts/windows-foundation/clean-20261001-090323-416/execution/diagnostics/diagnosis-coreclr/diagnosis-report.json): metadata first diff0 / gameplay36、DOOR36対SUCCESS55、各Runtimeの全93State streamが一致。Build/Shader/Device/source/input/Contextの別物混合を拒否|
|G2|[development-loop](../artifacts/windows-foundation/clean-20261001-090323-416/execution/development-loop.json): 3公開smoke操作passed、重なるcommand wall timeを保存。実LLM/human/first-cause/failure-rate未取得をnull理由で保持、g2Status partial|
|hosted CI|[run 36840309154](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36840309154) success、同Source。Source287、生成物3435＋report。Repository87/診断CPU統合49、GPU/UI unverified|
|CIの独立byte監査|[22,399検査](../artifacts/windows-foundation/w20-ci-audit-helper/audit-36840309154-final/result.json) passed/failed0。欠落/余剰0、Git blob1,639,687bytes、36CPU payload・3976course State files・1298canonical bindings（diagnosis372を含む）・32 query/MCP各packet・257 Index Source・16 SPVを照合|
|独立Source/画像監査|[総括](../artifacts/windows-foundation/w20-independent-20261001-070029-148/final-handoff-20261001-bae20ca.json): W11回帰257、W20 fresh124、CI146検査成功。24 PNG全CRC/zlib/RGBAと凍結幾何1,555,160 interior pixelsを照合、不一致0。元のfailed監査とadapter補正理由も保存|

検索の固定100k LOC（warmup5/sample40、毎query全scope freshness含む）とログの固定3warmup/7交互sample/20 complete replayを機能成功と分けて測った。

|環境/Runtime|検索p50 / p95 (ms)|p95≤1000ms|log overhead|≤5%|
|---|---|---|---|---|
|fresh CoreCLR|65.2217 / 73.1722|達成|29.6649%|未達|
|fresh NativeAOT|61.9160 / 66.4233|達成|26.0428%|未達|
|CI CoreCLR|43.7132 / 75.7973|達成|40.0176%|未達|
|CI NativeAOT|33.8473 / 49.2235|達成|28.4399%|未達|

範囲はWindows限定の検索・診断Alpha先行受入。ARM64/Mobile、一般接触物理、glTF描画、一般MSBuild/全Roslyn binding、Prefab一般Graph、一般ECS/RNG直接Snapshot、人間の可視UI操作、G2の未測定指標、正式製品品質は未完了のまま残す。W21には着手していない。

CIの原CoreCLR host/semantic framework DLLのbyteはuploadされておらず、記録した来歴とlocal実byteの照合を区別した。framework167件はlocal実SHAとCI記録SHAが一致。production Motion3生成物は全文一致。positive local-collision fixtureの生成物は実sourceFile入力がhost別で、その文字列1箇所とsource-mapの派生hashだけが異なることを全byteで検査した。[分類と根拠](../artifacts/windows-foundation/w20-independent-20261001-070029-148/ci-positive-and-host-classification-20261001-bae20ca.json)。別hostの実PEを同一Buildと称さない。

## 証拠の保管

独立監査とCI照合helperをwrite-stopしてからmetadataへコピーし、ZIPの全entryを元fileの長さ・decompressed SHA256と照合した。SDK/cacheは含めない。採用した4監査と保持した旧failed/補正理由/性能選択の記録を同梱。ローカル保存であり、外部backupは未整備。

[保存内容の全検証](../artifacts/windows-foundation/archives-w20-bae20ca/archive-content-validation.json)。Source bundleは536,483bytes、SHA256 `1a9e1215653a7c580d7041a392e8eb28f4882d77512228aa39f700cba9b69e9c`。

|保存物|bytes / files|SHA256|
|---|---|---|
|[新規clone証拠ZIP](../artifacts/windows-foundation/archives-w20-bae20ca/w20-local.zip)|92,345,103 / 3987|`2ad7abd4f8ef6d42adbc2a6969ae97dc8e9b06566952b334b6f47836d2924909`|
|[CI証拠ZIP](../artifacts/windows-foundation/archives-w20-bae20ca/w20-ci.zip)|90,046,719 / 3436|`786d4eda8ddf1eafc48256b9eea0d37b6a2dd15aea986bc28c3c994bd6746e5f`|
|[metadata/監査ZIP](../artifacts/windows-foundation/archives-w20-bae20ca/w20-metadata-audit.zip)|2,839,248 / 61|`820b38fc34a3d74e2e1e5907a867e8763b736aa3cf7b704550e9c98ec22013d6`|

## 使用する採用Build

```powershell
pwsh -File .\eng\open-diagnostics.ps1 -EvidenceDirectory artifacts/windows-foundation/clean-20261001-090323-416/execution
```

CoreCLRは`-CoreClr`を追加。Queryは採用runの`repository/formal-a` Indexと`foundation/cli-coreclr`または`cli-native`を使う。Source変更後はfreshness拒否となるため新しいIndexへcookする。限定profileは[仕様](../spec/repository-diagnostics.md)を参照。

```powershell
$diagnosticEvidence = '.\artifacts\windows-foundation\clean-20261001-090323-416\execution'
& "$diagnosticEvidence\foundation\cli-native\Engine.Cli.exe" code search --root . --index "$diagnosticEvidence\repository\formal-a" --query CourseSession --pageSize 8
& "$diagnosticEvidence\foundation\cli-native\Engine.Cli.exe" context build --root . --index "$diagnosticEvidence\repository\formal-a" --id course-rule:kinematic-course-v1 --maxBytes 8192 --maxTokens 8192
```
