# Build速度改善：区切り2b

## 範囲と結果

`codex/build-speed`、`artifacts/worktrees/engine-iteration`。実装commitは `de64f90`（SDK receipt）、`2eb3a69`（Shader profile・配布guard）、`ce67eba`（wrapper・exporter）、`a38e00d`（WebGPU起動診断）、`6561e33`（receipt path検査の補強）。区切り2のScene識別子分離は、今回の指示どおり行っていない。公開SDKや他worktreeは変更していない。

検査内容・診断・既定のShader cache予算、既存の検証adapterを維持した。時刻・CPU・上位process・GPU lock・別Build候補は各 `*-load.jsonl`、全計測の秒・CPU範囲・lock・重複判定は `timing-summary.json`、出力は各 `.log`。短いprocessのsampleは近傍値を用いる場合があり、summaryに区別する。監視初期は権限不足で他processのコマンド行を取得できず、重複なしを立証できないため `otherBuildObserved: null` とした。その後は権限を上げて読み取り、別作業または別の自分のBuildとの重複を `true` と記録した。samplingの隙間に短いBuildが走った可能性は残る。時間は個別工程のwall時間の和で、人間の編集・lock待ちは除く。各processの内部段階はその親processと同じCPU・lock sampleを共有し、同時刻の細分値ではない。

GPUを開くCook、Shader compiler、Build、起動・撮影は共通 `gpu.lock` を取得。他のlockは30秒間隔で待ち、削除せず、自己tokenを確認して解放した。全dotnet processには指定の3環境変数を渡した。Windows・証明書・電源設定は変えていない。結果は単回で、OS・driver・NuGet cacheと同時負荷は条件ごとに異なり、統計的な速度保証ではない。

## SDK検査：Build先頭の全量と同一実行内receipt

`build-game.ps1` は毎回、manifest／全payloadのhash、profile、追加file拒否を従来どおり全量検査し、SDK root・manifest hash・profile・全fileのsize／mtime・nonceを、そのBuildだけのreceiptに記録する。内側のCook wrapperとMSBuild propsはnonce、root、profile、manifest hashと一覧／size／mtimeを照合し、一致時だけhash済み結果を使う。差、root不一致、nonce不一致、receipt欠落は全量へ戻る。wrapper終了時に自分のreceiptを削除し、Buildをまたぎ再利用しない。通常Release Buildでは `SDK_BINARY_FULL_VERIFICATION` 1回と `SDK_BINARY_RECEIPT_MATCH` 2回を確認した。

独立SDKコピーで、追加・削除・size変更は拒否、mtimeだけの変更、nonce違い、root違い、receipt欠落は全量検査へ戻った。同じsize・mtimeの内容改変は**同じBuildの内側では検出しない**が、次のBuildの先頭で `SDK_BINARY_FILE_HASH` を返した。これは指示どおり事故防止の検査であり、Build中の意図的改竄を防ぐlockではない。fixture原本は `receipt-fixture-post-fix-results.json` と `receipt-root-results.json`。追加監査で特殊文字入りの空directoryについて、旧full検査は拒否する一方、初版receipt照合が一致として扱う差を再現した（`receipt-invalid-before.json`）。修正後は全量検査へ戻り `SDK_BINARY_PATH_SYNTAX` で拒否し、既存の追加・削除・same-mtime等のfixtureも再成功した（`receipt-invalid-after-result.json`）。既存のCook世代再利用検査も一致・不一致・破損拒否と旧世代保持に成功した。

## Shader iterationと配布拒否

既定は従来どおり `-O2` と `ShaderCookCacheBudget.Compatibility`。明示 `cook-game.ps1 -ShaderIteration`、`build-game.ps1 -ShaderIteration`（CoreCLR Debug）、C# `ShaderCookProfile.Iteration` は `-O0` を使用する。SPIR-Vには `OpModuleProcessed "engine.shader-iteration"`、WGSLには先頭commentを付け、通常とcache keyを分離する。標準Cookとiterationを同じcache親で行い、標準初回native 0 hit／5 miss・Web 0／7、次のiteration native 5／5・Web 7／7 hit・compiler 0を確認した。Vulkan実行時は `GAME_SHADER_ITERATION_ACTIVE` を1行表示する。WebGPUも同じ診断を1行出すよう追加し、mock deviceで通常module、iteration module、cache hitと別ownerを実行して一度だけ通知することを確認した。実Browser実行は未確認。

固定Slangの同じ大きなB Shaderの孤立processは、区切り2の `-O2` 21.469秒、`-O0` 0.469秒、今回の `-O1` 3.136秒。`-O1` はCPU 30.9–34.2%、GPU lock owned、他Buildの重複観測なし。短い単回値で、実GPU性能を示す値ではない。Bの実変更ではiterationの対象compiler 0.869秒、disk 13 hit／1 miss・compiler 1起動だった。

Release Build／NativeAOT入口、`verify-game.ps1` に渡す完全検証adapter、`package-game.ps1` とZIPは目印を `GAME_SHADER_ITERATION_NOT_RELEASABLE` で拒否する。Bの独自DPV7を製品へ置いた実Release Build・verify・packageで拒否、新規ゲームのiteration世代をNativeAOT Buildへ渡して拒否を確認。通常製品ではguardを通り、fixture adapterとZIP工程が呼ばれることを確認した。これはadapterの配布正式受入ではない。ZIPにだけ目印を入れる負例も拒否した。DPV／TPB／SPIR-VとWGSLの目印は拡張子を変えても検出し、別名DPVのZIPも拒否した（TPBの確認は独立fixture）（`final-release-results.json`、`zip-entry-result.json`、`renamed-guard-results.json`）。MSBuildのRelease／NativeAOT guardはBuild・Publish出力を走査し、標準wrapperは指定Cook世代も走査する。Buildへ含まれず出力外に置かれた任意pathのpackageは、そのBuildでは把握できない。game独自の既存verify scriptを単独で実行した場合の自動接続はしていない。完全verifyはSDKの `verify-game.ps1` に元のadapterを渡す。任意の未知containerや実行fileへ独自に埋め込まれたShaderの探索は対象外であり、これらをSDKが包括的に検査済みとは扱わない。

SPIR-V validator 2021.1は標準Shaderも含む39本を `OpSource` の新しいSlang source-language値11で拒否した。製品は変更せず、検証用コピーのその値だけを0へ置換したところ、validator 2022.4／Vulkan 1.1で39本すべて成功、うち35本がiteration目印付き（`spirv-normalized-results.json`）。元byte全体を新しいvalidatorで検証したわけではない。B・新規ゲームの実Vulkan起動／描画でも目印付きShaderを実行した。

画像は同一Scene・時刻の比較。新規ゲームは1920×1080で全画素一致。区切り1報告の新規ゲーム解像度表記は1280×720だが、保存PNGの実寸は区切り1・2・2bとも1920×1080だった。Bは1920×1080中4,631画素で差、RGBA絶対差合計5,636、最大29階調。画像の基準や許容値は緩めておらず、Bのiteration画質は通常画像と同一と扱わない。GPU timestamp計測を有効にしたBのGPU stage時間は単一frameで通常14.809 ms／iteration 8.806 ms。新規ゲームの10 frame平均は通常1.535 ms（1.430–1.797）／iteration 1.709 ms（1.425–3.420）。別process・driver cache初回・単回の値で性能優劣の確定ではない。

## exporterとcacheの配置

ゲームごとの `.cache/render.work/exporter` にobj／binを保持し、Plan／Sceneの権威であるexporter実行は毎世代続ける。作者C#・生成project／source・SDK参照DLL・NuGet設定のbytesを前後hashし、変化時は明示Rebuildする。同じmtimeでShader埋込みC#を変更したfixtureでPlanが変わった。構文不良では候補Cookを失敗させ、以前の `reload.json` のhashを保持した。通常warm logic Buildのexporter準備／Build 1.083秒、実行0.342秒、surface Cook 2.106秒。Scene hash差による世代再利用missは残るがnative 5／5・Web 7／7 hit、compiler 0だった。

旧SDKでは互換cache内に明示予算の子directoryが混ざり、通常Cookのcache書込みが `AUTHORING_PERSISTENT_CACHE_PATH` で繰返し失敗することがあった。新wrapperは旧cacheを保持し、互換／明示予算／iteration／iteration＋予算のrootを分ける。既存混在時は `GAME_SHADER_CACHE_NAMESPACE_SPLIT` を表示して別rootをcold作成し、次回native 5／5・Web 7／7 hit、compiler 0を確認。通常cold 13.070秒、明示2 MiB cold 13.096秒、通常warm 6.133秒、iteration＋2 MiB cold 12.152秒。各GPU lock owned、CPUは順に26.9–44.3%、22.2–30.9%、17.6–26.8%、6.8–27.7%；最初は別Build重複を観測。cache budget値と検査は変更していない。

## 変更から絵まで

※は他Buildとの重複を観測。値は編集時間・GPU lock待ちを含まない工程の和。B shaderの区切り2bはDebug／iteration、それ以外の通常はRelease。新規shaderの区切り2bもDebug／iterationであり、直接の同条件速度差ではない。

|対象・操作|区切り1|区切り2|区切り2b|区切り2bの条件|
|---|---:|---:|---:|---|
|B logic|16.177秒|18.668秒|19.140秒※|restore 0.985＋Build 8.525※＋撮影 9.629|
|B Shader|50.733秒|18.818秒※|34.399秒※|restore 0.808＋Build 8.445＋iteration Cook 19.388※＋撮影 5.758※|
|新規 logic|35.040秒|38.569秒|29.630秒|warm通常Build 26.465＋撮影 3.166|
|新規 Shader|37.578秒|42.844秒|43.597秒※|iteration Build 38.212※＋撮影 5.385※|

B logicのCPUはrestore 23.6%／lock other、Build 28.3–33.0%／other、撮影14.8–36.7%／owned。Buildは自分の新規ゲームBuildと重複。B shaderはrestore 15.5%／absent、Build 5.0–34.3%／absent・other、Cook 99.1–100%／owned、撮影19.9–55.7%／owned。Cook・撮影は別worktree Buildと重複。新規logic Build 6.2–32.0%・撮影14.9–15.8%／ともにowned、別Build重複は観測されなかった。新規shader Build 33.8–100%・撮影97.7%／ともにowned、別worktree Buildと重複した。過去区切りの負荷条件は各報告を参照する。

新規logic 29.630秒は目安5秒まで24.630秒残る。Build内訳は先頭SDK検査4.452秒、Cook wrapper 4.718秒（うち内部SDK照合1.155、exporter Build 1.083、exporter実行0.342、surface Cook 2.106）、restore 1.073、ゲームcompile 8.052、製品一覧／receipt 7.564、source hash／コピー計約0.141、撮影3.166秒。括弧内は親の内訳なので二重加算しない。iterationでのlogicは26.147＋3.263＝29.410秒（Buildは別の自分のBuildと重複）。

Shaderの目安10秒にはBで24.399秒、新規で33.597秒届いていない。Bのiteration Cook内では作者job 6.373秒、従来どおり通常最適化のbase materialまでさらに約5.322秒、package構築・書出しとprocess終了が残る。新規iterationの変更BuildはSDK検査4.722、Cook wrapper 16.697（exporter準備／Build 2.893、実行2.114、surface Cook 10.499）、restore 0.797、ゲームcompile 8.783、製品一覧／receipt 6.516、撮影5.385秒。GPU／CPU負荷が高く単回のため、profileによる全体速度向上を断定しない。目安に近づけるには、残るCompile・製品記録・再起動と、区切り3の常駐Reloadを実測して減らす必要がある。

## 追加確認と未受理

標準SDK・C#のlocked Build、通常とiterationのCook、実GPU画像、通常製品のRelease Build、失敗時旧世代保持を確認した。shader cache混在の失敗原本と、古いSPIR-V validatorの失敗、新規比較scriptのPowerShell自動変数衝突、Release guardのWindows末尾バックスラッシュ不具合、画像比較script初回の参照不足は各logを保持し、修正後を再実行した。最初のgenerator restoreはRID／AOT指定不足で失敗し、固定lockとwin-x64／PublishAot条件で成功した。

正式配布の全ゲーム固有verify／ZIP suite、全Target、長期性能・画質の受理は行っていない。SceneとmotionIdentityの分離は今回の指示で対象外。別worktreeと禁止されたゲーム、共有engine worktreeへの書込み、engine merge・push・SDK公開は行っていない。

## 通常経路の検証用SDK

commit `ce67eba` から通常SDK Buildを非公開の `artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2b-export` へ実行し、678.811秒で成功した（CPU 0–98.7%、GPU lock owned、別worktree Buildと重複。0% sampleは計数の限界がある）。manifest SHA-256 `9cc51423e902cd9ecec4eef661ec04e1ddd35d69307627736d09865ac9066ed5`。このSDKから新規ゲームを生成し、通常Build 38.268＋撮影3.329秒（CPU 8.1–38.0%／14.8–24.4%）、iteration Build 32.238＋撮影3.113秒（CPU 14.1–33.6%／10.0–19.9%）で、全工程GPU lock owned・別Build重複は観測されなかった。1920×1080画像は全画素一致し、NativeAOT入口でiterationを拒否した。WebGPU起動診断を含む `a38e00d` からのSDK再Buildは非公開 `artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2b-export-v2` に524.821秒で成功した（CPU 3.1–100%、lock owned、別Build重複）。manifest SHA-256 `c0accb75755e2ea3d8d066ab02fb4cd6b7eebbb791b490b53134203db5894c29`。SDK内browser-surface／browser-sceneの両WebGPU moduleをmock deviceで確認した。新規ゲームの通常Build 42.387＋撮影2.873秒（CPU 11.4–98.0%／22.9–36.8%、Buildは別Build重複）、iteration Build 32.138＋撮影3.032秒（CPU 13.7–28.4%／7.1–22.4%、重複観測なし）、各GPU lock owned。両画像は1920×1080で全画素一致し、NativeAOT入口はiterationを拒否した。


そのSDK出力の後でreceiptの空directory検査をcommit `6561e33` で補強した。固定lock条件のgenerator Build、修正を反映した別の試験SDKでの負例・既存receipt fixtureと通常Release Buildは成功したが、この最後の小修正後にSDK全体を再Buildしていない。後者のRelease Buildは22.160秒、CPU 7.4–29.5%、lock absent／unreadable、別Build重複は観測されなかった。これらは非公開の検証用SDKであり、公開済みSDKではない。
