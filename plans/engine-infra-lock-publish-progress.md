# lock分離とdetached SDK公開の修正報告

## 2026-10-26 再開：Physics閉包の意図と厳密検証

ユーザーの追加指示により、既存Physics回帰の期待値不一致を修正して統合・公開を再開する。以下の停止記録は初回の結果として保持する。

- 意図の根拠：`28df29de385b4907c400e745694abb90d4278076` は `Engine.Development/DevelopmentFixedStepLoop.cs` を `Engine.Gameplay.GameFixedStepClock` のadapterへ変更し、同時に `Engine.Development.csproj` のGameplay参照とCoreCLR／NativeAOT両lockを追加した。単なるDLL混入ではない。後続の `169fa96`（`259901d` でengineへ統合）では時計をCoreへ移したが、Gameplay参照とlockは現在まで保持されている。
- 仕様：`spec/game-host-v1.md` はGameplay所有の共通時計を定義し、`spec/game-engine-build-separation-v1.md` の「依存と受理」と `spec/binary-game-sdk-v1.md` は公開API一覧と実行時推移閉包を区別して全DLLを明示参照する。Physics開発profileの `Engine.Development -> Engine.Gameplay` はこの閉包へ含める。
- 修正：`eng/verify-development-engine-bundle.ps1` のGravity／Physics各CoreCLR／NativeAOTについて、明示したDLL名リストを大文字小文字込みで完全一致比較する。Physicsは11／9DLLでGameplayを含む。生成後のReferenceも同じ完全一致で確認し、追加・欠落・重複・名前違いを許可しない。件数だけの緩和や製品依存の変更はしない。
- 再開時のorigin/engineは `3fd1900` のまま。共有engine worktreeには書き込まず、専用branchとdetached統合・公開worktreeを使う。

再開の初回 `bundle-v2/` はDLL完全一致を通過した後、同じGameplay追加漏れでlock変換を拒否した（33条件中31成功）。`eng/private/development-engine-bundle.ps1` のPhysics用固定 `LockProjects` にGameplayだけを追加した。未知Project拒否・package version／hash保持は維持し、製品ProjectReferenceは変更しない。

再開の検証原本は専用worktreeの `artifacts/infra-lock-publish/` 配下。統合後の結果と公開記録は後続節へ追記する。

`7df9616` のcommit後、`bundle-v3/report.json` は **33条件すべて成功**、helperの実行前後hash不変。DLLの完全一致とlock変換、未知Project拒否、package version／hash保持、拒否時の無変更を含む。合成fixtureの検査であり実SDK Buildとは区別する。

統合・公開の最終記録は共通rootの `artifacts/engine-infra-lock-publish-last-message.md` に保存する。公開後のSDK id／merge commit／current.jsonと未確認範囲は同記録を参照する。

2026-10-26。作業指示書 `plans/engine-infra-lock-and-publish-workorder.md` とrootのdetached公開案に従って着手した。作業場所は共通root配下の `artifacts/worktrees/engine-infra`、ブランチは `codex/engine-infra-lock-publish`。基点は `origin/engine` の `3fd19009fa1e77b38f30560712338265a102d270`。

## 初回の結果と停止理由

lock修正と公開スクリプトの実装、直接関係する主要確認を実施した。追加のキャッシュ回帰で既存Physicsの期待値不一致を検出し、変更前の基点でも同じ2件が再現した。ユーザー指定の「今回と無関係な失敗では停止」に従い、**engineへのマージ・push・本番SDK公開は未実施**。失敗した既存期待値は変更していない。

共有 `artifacts/worktrees/engine` を実行先・出力先・編集先にしていない。公開用 `artifacts/worktrees/engine-publish-17ade74` も変更していない。一時 `engine-merge-tmp` は未作成のため片付け不要。専用 `engine-infra` は保存する。

## 原因と修正方式

- 通常SourceのCoreCLRは、NativeAOT用の `Microsoft.DotNet.ILCompiler 10.0.12` を含む既存 `packages.lock.json` を選択していた。`PublishAot=false` の依存宣言と一致せずNU1004になる。
- `Engine.Core`、`Engine.Rendering`、`Engine.Rendering.Vulkan`、`Engine.Rendering.PipelineProbe`、`Engine.Rendering.Live.Contracts`、`Engine.Rendering.Live`、`Engine.GraphicsShowcase.Live` の各csprojへ、`EnableGameDevelopment != true` かつ `PublishAot != true` の場合だけ `packages.source-coreclr.lock.json` を選ぶ宣言を追加した。NativeAOTは既存名の `packages.lock.json` を使う。
- 対象を7projectの依存閉包へ限定し、既存の開発用lockとWeb用の明示指定を維持した。rootの共通propsへ特殊なプロジェクト名条件を追加せず、各projectの宣言で適用範囲を明示した。コマンドラインから明示する `NuGetLockFilePath` はMSBuildのglobal propertyとして優先される。
- Liveの既存NativeAOT lock2件へContractsのProjectReferenceを反映し、Contractsには通常Sourceの両Runtime用lockを追加した。package versionと既存packageのcontentHashは変更していない。
- SDK用の開発bundle検査は、上記と完全一致するlock選択宣言だけを、Compileに影響しない条件として許可した。それ以外のRuntime依存宣言を拒否する規則を維持し、未知のlock条件を拒否する回帰を追加した。
- `publish-engine-sdk.ps1` は `engine` またはdetached HEADを許可する。detachedでは `-AllowUnpushed` を即時拒否し、fetch後の実HEADと `origin/engine` の一致を必須とする。他の名前付きブランチを拒否し、自動checkoutはしない。
- Build前後の追跡変更・lock検査とコピー先の実generatorによる検証は維持した。公開記録は `branch=engine`、実HEADの `commit`、実Build先の `builtIn` を維持する。export側のGitにも `-c safe.directory=*` を適用した。

## 確認結果

固定.NET SDK 10.0.401、Windows x64。lockの意図的な生成後は `RestoreLockedMode=true` を使用した。GitおよびGitを呼ぶ確認は最初から昇格権限で実行し、Gitは `-c safe.directory=*` を指定した。

|確認|結果|
|---|---|
|ProbeのCoreCLR locked Build（backlogの再現入口）|成功、警告0・エラー0。参照する4projectもBuild成功|
|ProbeのNativeAOT設定 `PublishAot=true` のlocked Build|成功、警告0・エラー0。今回はIL BuildでありNative実行製品のpublishではない|
|GraphicsShowcase.LiveのCoreCLR locked Build|成功、警告0・エラー0。Live／ContractsもBuild成功|
|GraphicsShowcase.LiveのNativeAOT設定locked restore|成功。Liveの既存CoreCLR専用Build制約は維持|
|全Source lockのBuild前後比較|139fileのSHA256が全件不変|
|対象14lockのpackage比較|既存packageのversion／contentHashを基点と照合。変更なし|
|detached一致の公開制御|成功。一時storeの記録・実HEAD・builtIn・manifest hashを照合|
|detached＋AllowUnpushed、不一致、追跡変更、他ブランチ|全4条件で想定の拒否、各拒否で一時current.json不変|
|engineブランチ互換の実行確認|開始したが、下記の停止条件成立時に子processを終了。成功とは扱わない|
|engineのAllowUnpushed互換|Source読取りで従来の分岐保持を確認。実行確認は未着手|
|開発bundle回帰（変更後）|33条件中31成功・2失敗。追加の未知lock条件拒否は成功|
|同回帰（未変更の基点）|32条件中30成功・同じ2失敗|
|差分検査|CRLFを考慮した `git -c core.whitespace=cr-at-eol diff --check` 成功|

公開制御テストは `eng/verify-engine-sdk-publication.ps1` を追加した。ネットワークのoriginと分離したローカルbare repositoryを使い、fixtureのBuild入口は既存の検証済みSDKをコピーする。公開スクリプト本体とコピー先の `--verify-binary-sdk` は実行する。**実SourceからのSDK再Build成功を意味しない**。使用した既存SDKは `20261025-230601-3fd1900`。

## 今回とは無関係な既存失敗

`eng/verify-development-engine-bundle.ps1` の `Physics-CoreCLR-closure-and-lock` と `Physics-NativeAOT-closure-and-lock` が `Unexpected engine DLL closure.` で失敗した。変更前の `origin/engine` を `git archive` で別ディレクトリへ展開し、そのままのスクリプト・Sourceで同一の2件を再現した。

実際のPhysics閉包はCoreCLRが11DLL、NativeAOTが9DLLだが、検証器の期待値は10／8のまま。閉包には `Engine.Gameplay` も含まれる。今回のlock宣言はProjectReferenceを変更しておらず、未変更の基点の失敗により切り分けた。期待値だけをこの作業で変更して成功扱いにはしない。

## 証拠と再開点

証拠はすべて専用worktreeの `artifacts/infra-lock-publish/` 配下に保存した。

- `branch/`：意図的生成・各locked Build／restoreのlog、139fileの事前hash、package照合結果、製品。
- `bundle-v1/report.json`：変更後の33条件。`bundle-baseline-source/artifacts/bundle-check/report.json`：未変更基点の32条件。`baseline-physics-closure.json`：実際の閉包名。
- `publication-control-v1/`：一時Git／storeと各log。engine互換の試行は停止条件による中断であり、公開スクリプトの不具合と分類しない。

再開時は既存Physics回帰の不一致を別途解決し、必要な範囲を確認した後、作業指示の統合段階へ進む。一時detached `engine-merge-tmp` で `--no-ff`、merge後のlocked確認と第1段階A〜Dの短いCoreCLR確認、fetch後の基点確認、fast-forward push、公開専用worktreeでの実Source Build／SDK公開はすべて未実施。GPU動作・全Target・Native実行製品・全旧回帰・性能の受入は今回実施していない。

本番 `current.json` は更新していない。今回の新規SDK idとmerge commitはなし。既存の `20261025-230601-3fd1900` を指したまま保存した。

## 再開後の統合確認（push・公開直前）

短命ブランチへ `7df9616`（PhysicsのDLL名完全一致と固定lock許可リスト）と `981e99e`（検証結果・案内）をcommitした後、`origin/engine=3fd1900` から一時detached `engine-merge-tmp` を作り、`--no-ff` で競合なく統合した。

|確認|結果|
|---|---|
|開発bundle（commit後）|`engine-infra/artifacts/infra-lock-publish/bundle-v3/report.json`、33／33成功。合成製品による境界検査|
|公開制御|`publication-control-v2/report.json`、7／7成功。detached一致・4拒否・engine互換・engine AllowUnpushed互換。隔離Git／既存SDKコピーfixtureで、本番storeは変更なし|
|統合後のProbe CoreCLR／NativeAOT設定locked Build|両方成功、警告0・エラー0。NativeAOTはIL Buildであり実行製品のILC／linkではない|
|統合後のLive CoreCLR locked Build／NativeAOT locked restore|両方成功。CoreCLR Buildは警告0・エラー0|
|短いCoreCLR第1段階A・B|`merge-verification-v1/phase1ab/report.json`、33／33成功。GPU未実施。初回は一時worktreeのSlang工具接続漏れで停止したため、失敗原本を `phase1ab-setup-missing/` へ残し、既存固定工具を接続して再実行|
|Source lockのBuild前後比較|139fileのSHA256が全件不変|

原本は残す専用worktree `engine-infra/artifacts/infra-lock-publish/` に保存した。一時統合worktreeの検証原本も同所へコピー済み。再fetchで基点が進んでいないこととfast-forwardを確認して `HEAD:engine` をpushし、その先端を公開用 `engine-publish-17ade74` にdetachedで取得する。実SourceのSDK Build・本番公開は改善済みscriptをそのまま実行し、結果とSDK id／merge commit／current.jsonは共通rootの `artifacts/engine-infra-lock-publish-last-message.md` に保存する。
