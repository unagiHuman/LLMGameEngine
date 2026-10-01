# W4以降: Windowsのエンジン核

更新日: 2026-10-01。ユーザーの「W4以降も進めれるところまで」に従いWindowsで独立して実装/検証できる工程を進める。原計画の全Platformゲートと達成範囲を分ける。

## 現在の範囲

|週|Windows実装|状態|
|---|---|---|
|W4|Vulkan StorageBuffer Compute、初期数値/GPU使用範囲のADR|保存SourceのCoreCLR/AOT実GPU試験成功。G0全体はMobile/ARM64未検証で保留|
|W5|stable Entity/Component/Field UUID、JSONC検証→readonly Scene IR、Revision、単位/移行版descriptor|両Runtime54検査成功、正規payload一致。限定1軸Scene v1|
|W6|型別Storage、generation handle、固定System/Deferred/Tick、Headless replay|両Runtime154検査成功、121状態のfresh replay/全payload一致|
|W7|inspect/patch/run/test/capture、共通Handler、expectedRevision/dryrun/scope/limits/原子保存|両Runtime17保存検査、121全状態比較、State captureを確認|
|W8|実Win32固定UI・GPU GameView、CLI Scene変更との対応|両Runtimeで実GPU/実controlsを確認。1軸proxy限定、可視操作未確認|
|W9|C# Componentからserializer/descriptor/schema/AOT登録/source map生成|両Runtime55検査、3生成物の再現、13拒否fixture、正例の隔離compile/型付きroundtrip成功|
|W10|保存値とRuntime値の分離、共通編集Handler、Reset/拒否原子性|両Runtime21CPU検査、W8と合わせ各32UI/GPU検査、4Capture成功|

基準は[Windows先行受入](../spec/windows-foundation-acceptance.md)、使用範囲の判断は[ADR 0004](../adr/0004-windows-foundation-selection.md)。表はWindows限定の受入結果。全週・全Platform・原計画の全ゲート完了を示さない。

## 保存Sourceからの最終実行

Source Commitは[`3e2f8364cb124c5f04d025b622abb023a5711b48`](https://github.com/unagiHuman/LLMGameEngine/commit/3e2f8364cb124c5f04d025b622abb023a5711b48)。`eng/verify-clean.ps1 -Gpu`で同一PCのfresh clone、固定SDK/Slangのhash再確認・再展開、空NuGet cacheからlocked restoreして成功した。

- [再現記録](../artifacts/windows-foundation/clean-20261001-032652-912/reproduction.json)、[全実行report](../artifacts/windows-foundation/clean-20261001-032652-912/execution/report.json)。Source Commit一致、作業ツリーclean、Build/cache持込false。
- source205件、生成物725件をreportへSHA256付きで記録。主21command/8check、W3/W4 20command/17check、生成器24command、Foundation32command/67check、GameView10command/38checkが成功。
- 数値3155、Scene54、ECS154、Component55、保存17、Runtime21を各Runtimeで確認。W3各17描画/交換、W4各8Compute、W8/W10各32実UI/GPU検査を実行。RTX 4070 Laptop GPU / Vulkan1.4.341 / driver610.78、SDK10.0.401/runtime10.0.12、Windows26200.9550/x64。
- [初期画像](../artifacts/windows-foundation/clean-20261001-032652-912/execution/gameview/gpu-coreclr/capture-0001/frame.png)、[Runtime限定編集](../artifacts/windows-foundation/clean-20261001-032652-912/execution/gameview/gpu-coreclr/capture-0002/frame.png)、[Reset](../artifacts/windows-foundation/clean-20261001-032652-912/execution/gameview/gpu-coreclr/capture-0003/frame.png)、[CLI保存変更](../artifacts/windows-foundation/clean-20261001-032652-912/execution/gameview/gpu-coreclr/capture-0004/frame.png)。各FrameBundleが同じTick/State/source revision/Shader/Buildへ対応する。
- Source bundle SHA256 `821f59d394f24e3c4b2e1f27c95c59ca37306118494960acc0d1896102120899`。同一PC/同じnative toolchainであり、別PC/他GPUの成功へ一般化しない。

[GitHub CI run 36810537414](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36810537414)の実行は同じSourceで成功。Windows build26100/x64、PowerShell7.6.6、固定SDK/runtime。source205件・artifact638件をreportへ記録したが、download artifactは隠し生成file `.NETCoreApp,Version=v10.0.AssemblyAttributes.cs` 1件を欠く。旧run/ZIPは欠落付きの記録として保持し、別runで修正を検証する。upload actionの[固定版input定義](https://github.com/actions/upload-artifact/blob/b7c566a772e6b6bfb58ed0dc250532a479d7789f/action.yml)でhidden除外の既定値を確認し、`095ad25`で検証フォルダに`include-hidden-files:true`を追加した。差分はworkflow1行だけで、エンジン/試験コードは変えない。

ローカルと旧CIのreport/log/画像/Buildを[証拠ZIP一覧](../artifacts/windows-foundation/archives-3e2f836/execution-archives.json)へ保存した。[ZIP entry照合](../artifacts/windows-foundation/archives-3e2f836/archive-content-validation.json)で元fileの長さ/SHA256を確認（local732件、旧CI638件。旧CIのmanifest欠落を補完したものではない）。新CIと監査の完了記録は後述へ追記する。

## 独立監査

[Source/生成器監査](../artifacts/windows-foundation/independent-audit-20261001-3e2f836/final-provenance-and-w9.json)の19check成功。205 sourceがGit blob・作業file・freshcloneで一致し、正式725 artifactの実SHA/size、source bundle、clean来歴、生成器の3products/13拒否/positive隔離compile/型付きroundtrip/source mapを確認した。

[Compute/画像/State監査](../artifacts/windows-foundation/independent-audit-20261001-3e2f836/final-compute-and-gameview.json)の48check成功。各Runtime1000個の独立式誤差0、24guard/1024input全bit維持。8PNGのsignature/CRC/zlib/filterを復号してraw全byte一致、全524288画素の固定geometry/色でmismatch0。State/Tick/revision/保存source/Shader/AppBuild/実CLI processへ対応し、CLI/UI・両Runtime・candidate/freshcloneの完全Stateと画像が一致した。監査AgentはGPU/UIを再実行せず保存byteを独立して確認した。

[修正後CI run 36811598262](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36811598262)は`095ad25c276726413b5c7a792c3e846709a06915`で成功。[最新CI監査](../artifacts/windows-foundation/independent-audit-20261001-3e2f836/ci-36811598262-verified-source-artifacts-cpu.json)の46check成功。全205 sourceがそのCommitのGit blobと一致し、ローカルとの共有204 sourceは全byte一致、差分はworkflow1行だけ。全638 artifactの実SHA一致、download639file（report含む）で欠落0。数値/Scene/ECS/Componentのpayload全文、CLI121 State、Runtime21caseのbefore/after State、SPV6種、Motion生成物3件もローカルとCIで一致した。CIのGPU/GUI操作は未検証のまま。

正式に採用する監査は上記3 JSONで合計113check成功。[選別一覧とSHA256](../artifacts/windows-foundation/archives-3e2f836/selected-audits.json)を保存した。監査用PowerShellの空診断配列/不存在checks配列の列挙とreport schemaの取り違えによる補助JSONは修正前も保持し、verified版を採用する。補助索引の集約count=nullは採用しない。実装・baseline・実行証拠はこれらの監査修正で変更していない。

## 最終証拠の保存

|保存物|内容・照合|
|---|---|
|[local ZIP](../artifacts/windows-foundation/archives-3e2f836/windows-foundation-3e2f836-local.zip)|freshclone実GPU/両Runtimeの全report/log/Build/画像とsource bundle。59,934,577 bytes、全732entry byte照合済み|
|[最新CI ZIP](../artifacts/windows-foundation/archives-3e2f836/windows-foundation-095ad25-ci.zip)|欠落0の最新CI全file。58,672,765 bytes、全639entry byte照合済み。[SHA256記録](../artifacts/windows-foundation/archives-3e2f836/ci-fixed-archive.json)|
|[metadata・監査ZIP](../artifacts/windows-foundation/archives-3e2f836/windows-foundation-metadata-audit.zip)|CI状態/job log、独立監査全版、採用一覧、archive manifest。406,208 bytes、全19entry byte照合済み。[SHA256記録](../artifacts/windows-foundation/archives-3e2f836/metadata-archive.json)|

local ZIP SHA256 `d00f974c53fe9a3faa3af29cb63497e6a642ef34b5b9333d6b53e465661d31f8`、最新CI `c16a6111784a3595b5df132c0ebec2f766860f0951fe9a6c5542bcb458431f5b`、metadata `87c88b3759c5a7c26c49f371d96102463c581b392c69e5ebcbd3888c93fe5223`。SDK/NuGet cacheをZIPへ含めていない。GitHub artifactは14日保存、長期保管はこのPCのZIPであり外部backupは未整備。

統合candidate `artifacts/windows-foundation/integrated-candidate-20261001-053100/report.json`はlocked restore・両Runtime・実GPUを含め成功。生成器は正例をBCL-only隔離projectで警告をerrorとしてcompileし、typed7field/登録codec/凍結canonical全byteを確認した。全21 Runtime caseのbefore/after State byte、全4 GameView raw/State byteもRuntime間で一致する。以下のcandidateは開発過程の証拠として保持する。

## 作業中の実行証拠

- W4: `artifacts/windows-foundation/w4-candidate-20261001-024400/report.json`。W3描画/Reloadを維持し、Compute CoreCLR/AOTの各8検査成功。各1000論理要素、24guard、入力全1024bit保持。最大絶対誤差0、4つのraw bufferが両Runtimeで一致。GPUはRTX 4070 Laptop GPU。sourceはW3最終HEADからの未commit候補。
- W5: `artifacts/windows-foundation/w5-candidate-20261001-032000/report.json`。40 fixture＋14 invariant/boundaryの54検査を各Runtimeで成功、rawPayload全文一致。CoreCLR build/NativeAOT publish警告0。
- W6/W7: `artifacts/windows-foundation/w6-candidate-20261001-034800/report.json`。ECS各154検査、121状態、世代再利用/Reset旧handle拒否/Deferred batch失敗原子性/不正Unicode拒否。rawFingerprint `1694857f808f6b961b9b758be6af3e22ce1e3ae59f66db4e09354091d42b4dd7`。CLI各17保存検査、fresh121状態、State capture byte/hash成功。新しいshared RuntimeSession接続は最終runで再確認する。
- W9/W10: `artifacts/windows-foundation/w9-w10-candidate-20261001-051600/report.json`。Scene54/ECS154/Component55/保存17/Runtime21を両Runtimeで成功。Runtime全21caseのbefore/after canonical Stateが両Runtimeで一致し、拒否では部分更新せず保存source/revisionを保持する。
- W8/W10: `artifacts/windows-foundation/w10-gameview-candidate-20261001-051900/report.json`。各32検査、4Capture（initial/runtime=-2/Reset/CLI保存patch=-1）成功。別CLI processとUIの初期/編集後State全文が一致。Scene revisionは7/7/7/8。実Win32 controls/message/GDI paintと実Vulkan readbackを使用し、全4raw画像が両Runtimeで一致する。
- W9の独立レビューでescaped keyword/record予約名、reference localの衝突、non-generic constraintのsemantic errorを発見。限定subsetの拒否とordinal temporaryに修正し、negative fixture13とRoot/Writer/Valueを含むpositive1を固定。受理したpositiveは隔離projectでwarn-as-error compileと型付きroundtripを行う。
- 統合buildの生成nullable context漏れ（CS8669、050600）と試験local変数衝突（CS0136、051300）を修正。失敗log/runは保持し、修正後051600で両Runtime55/21検査成功。元の数値/Scene/ECS基準を緩めていない。
- W10の移動後背景sampleを実GPU試験前の幾何レビューでx80からx79に訂正。x80は半径2のtriangle内部に残る。camera/radius/色許容差とcenter96は維持する。
- 統合candidate052600はW3検証器がstage=vertexでW3/W8両Shaderを選択してhash比較に失敗した。描画probe自体は17検査成功。W3の固定asset pathで1件を指定するよう検証器を修正し、失敗runを保存して再試験する。
- Unicodeの孤立surrogateでGetString例外となる入力穴は独立レビューで発見し、限定decode事前検査と5 fixtureを追加した。INPUT_UNICODEへ拒否し、正常pairは受理する。
- World直APIのName孤立surrogateがUtf8JsonWriterでreplacement scalarへ変わり、異なるNameのState hashが衝突する穴も独立レビューで発見した。Create/QueueCreate前に拒否し、正常pair/U+FFFDの区別を含む6検査を追加した。
- 最初のfixture期待値不足: `entity-null`はnullの型不正に加え、残したreferenceも未解決となる。`w5-candidate-20261001-030800`の失敗を保存。入力/実装を変えず、SCHEMA_TYPEを維持してREFERENCE_UNRESOLVEDも期待値へ追加した。閾値を緩めず両不正条件を検査する。

## 残る境界

ARM64 raw/性能、Android/Quest Host/OpenXR、iOS署名/Metal起動はユーザー指示で後回し。MacとApple署名環境の所有は確認済みで、実行結果はない。Windows限定成功を他Targetの認証へ広げない。

Scene v1は既存W2数値契約を使う1軸sphere。W11は別形式の3D座標/カメラ/コースを追加し、[W11進捗](w11-progress.md)へ受入を記録する。一般接触物理・Prefab・migration実行・NNモデル/学習・本番配布とW12の基準測定は未実装。原計画のG0/G1全項目完了ではない。

GameViewはhidden実HWNDで自動操作/paintを確認する。人間が可視windowを操作した使いやすさ、DPI/keyboard/accessibilityは未検証。Vulkan validation layer、他GPU、swapchain/HMD loop、GPU timestamp性能も未検証。

Patchは協調writerの単一file transaction。複数file/crash durability/非協調writerとのraceを完全保証しない。生成器はliteral-onlyの固定MotionComponent/3型の限定subsetで、一般C# Component全構文を処理するものではない。Resetは保存motionへ戻すがhandle無効化のためallocator generationはfresh Worldと異なる。
