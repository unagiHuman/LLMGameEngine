# W12〜W20: 検索・診断Alphaの進捗

更新日: 2026-10-01。ユーザーの「W20まで進めれるところまで」に従い着手。Windowsを先行し、原計画/実装/実行証拠を分ける。

入口: [現在の週](current-week.md)、[事前受入](../spec/w12-w20-windows-acceptance.md)。Source開始点は`632f572`、W11実装の受入点は`e1b2230`。

W12の公開smoke課題はScene合法修正、C# Asset Importer、診断不具合の3種を実装前に固定。LLM実token/人間時間等の取得不能を実測値にしない。G2全体と未公開30課題評価は未完了。

W13〜W16は再構築可能なRepository Index/Roslyn cooker/query/impact/Context/MCP、W17〜W20はbounded telemetry・Asset cook・FrameBundle・別Runner・Checkpoint/Replay差分を実装した。W1〜W11証拠は維持。候補の機能試験は成功しており、保存Sourceの統合・fresh clone・CIを確認中。ログ負荷の5%目標は予備測定で未達。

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

統合検証・独立監査・Commit/fresh clone/hosted CIと証拠ZIPの結果を採用後に追記する。ARM64/Mobile、一般接触物理、glTF描画、全Roslyn binding、G2の未測定指標、正式製品品質は未完了のまま残す。
