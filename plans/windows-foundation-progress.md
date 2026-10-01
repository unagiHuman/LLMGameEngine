# W4以降: Windowsのエンジン核

更新日: 2026-10-01。ユーザーの「W4以降も進めれるところまで」に従いWindowsで独立して実装/検証できる工程を進める。原計画の全Platformゲートと達成範囲を分ける。

## 現在の範囲

|週|Windows実装|状態|
|---|---|---|
|W4|Vulkan StorageBuffer Compute、初期数値/GPU使用範囲のADR|candidateのCoreCLR/AOT実GPU試験成功。G0全体はMobile/ARM64未検証で保留|
|W5|stable Entity/Component/Field UUID、JSONC検証→readonly Scene IR、Revision、単位/移行版descriptor|両Runtime54検査成功、正規payload一致。限定1軸Scene v1|
|W6|型別Storage、generation handle、固定System/Deferred/Tick、Headless replay|candidate両Runtime154検査成功、121状態のfresh replay/全payload一致|
|W7|inspect/patch/run/test/capture、共通Handler、expectedRevision/dryrun/scope/limits/原子保存|candidate両Runtime17保存検査、121全状態比較、State captureを確認|
|W8|実Win32固定UI・GPU GameView、CLI Scene変更との対応|candidate両Runtimeで実GPU/実controlsを確認。1軸proxy限定、可視操作未確認|
|W9|C# Componentからserializer/descriptor/schema/AOT登録/source map生成|candidate両Runtime55検査、3生成物の再現、13拒否fixture、正例の隔離compile/型付きroundtrip成功|
|W10|保存値とRuntime値の分離、共通編集Handler、Reset/拒否原子性|candidate両Runtime21CPU検査、W8と合わせ各32UI/GPU検査、4Capture成功|

基準は[Windows先行受入](../spec/windows-foundation-acceptance.md)、使用範囲の判断は[ADR 0004](../adr/0004-windows-foundation-selection.md)。Source Commit、最終clean source run/CI/監査は後述へ追記する。以下は作業中candidateであり最終認証ではない。

統合candidate `artifacts/windows-foundation/integrated-candidate-20261001-053100/report.json`はlocked restore・両Runtime・実GPUを含め成功。生成器は正例をBCL-only隔離projectで警告をerrorとしてcompileし、typed7field/登録codec/凍結canonical全byteを確認した。全21 Runtime caseのbefore/after State byte、全4 GameView raw/State byteもRuntime間で一致する。保存Commit後のfresh clone/CI/独立監査を続ける。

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

Scene v1は既存W2数値契約を使う1軸sphere。3D座標/カメラ/コース・接触物理・Prefab・migration実行・NNモデル/学習・本番配布は未実装。W11の実3DコースとW12の回帰指標は未着手。原計画のG0/G1全項目完了ではない。

GameViewはhidden実HWNDで自動操作/paintを確認する。人間が可視windowを操作した使いやすさ、DPI/keyboard/accessibilityは未検証。Vulkan validation layer、他GPU、swapchain/HMD loop、GPU timestamp性能も未検証。

Patchは協調writerの単一file transaction。複数file/crash durability/非協調writerとのraceを完全保証しない。生成器はliteral-onlyの固定MotionComponent/3型の限定subsetで、一般C# Component全構文を処理するものではない。Resetは保存motionへ戻すがhandle無効化のためallocator generationはfresh Worldと異なる。
