# C# LLM-firstゲームエンジン：104週の実装計画

**版:** 1.0 / **作成:** 2026-09-30 / **状態:** 提案・未実装  
**基準:** 人間1名・週20時間＋LLM実装担当最大2系統。104開発週＝人間2,080時間。別途26週＝520時間のリスク予備枠。開始日は未指定のため、すべて相対週で表す。

この表は、完成を保証する予定表ではなく、依存関係と受入条件を持つ実装バックログである。W1〜W12は直近計画、W13以降は4週ごとに更新する長期見通し。未完了項目を「対応済み」として後工程へ進めない。長期休暇・病欠・第三者SDK待ち・Store審査を104週に自動吸収するとは考えない。

## 共通運用

毎週20時間には、設計・Agent指示3時間、実装確認/修正6時間、検証/解析6時間、統合/CI3時間、文書/計測2時間を含める。Agent稼働時間を人間時間へ加算したり、Agent数で期間を割ったりしない。

すべての週の終了物は、対象Commit、実行Build、テストReport、必要なFrameBundle、既知不具合、次週への引継ぎ。外部API/SDKの採用は、その時点の安定版・サポート条件を確認してlockする。月次のmobile/AOT canaryとdeterminism suiteを通常CIに含め、正式移植週まで放置しない。

`G0`等はゲート。未通過なら後工程の依存タスクを保留し、scopeを黙って縮めず工数を再見積もりする。下記の低い確度は難しさの評価であり、成功確率の実測値ではない。

## 完成への節目

|週|到達点|
|---:|---|
|4|Runtime・数値・描画・端末Hostの成立性判定|
|8|本物のGameView＋CLI|
|12|LLMが変更・実行・検証できる最小版|
|20|検索・ログ・Replayを備えた診断Alpha|
|28|データ/Asset/コード更新と状態復元|
|48|限定形状の決定論的物理Alpha|
|64|指定Desktop/Mobile/QuestのPlatform Alpha|
|76|小型ゲームを完成できる描画・制作基盤|
|88|学習済みモデルの実推論を含むNeural Rendering Alpha|
|100|外部利用を経たBeta/RC|
|104|対応表と検証証拠を伴うv1.0|

## P0 — W01〜W04：成立性の検証と契約固定

数値契約・Runtime・描画・端末Hostの致命的リスクを先に調べる。  
期間見通しの確度：**中**。

|週|主題|その週の作業|受入条件|依存|
|---:|---|---|---|---|
|1|要件・SDK・実機棚卸し|v1範囲、所有コードC#の境界、OS/CPU/RID、ライブラリのライセンス、AGENTS、CI、SDK lockを作る。|空のCoreをWindows CoreCLR/NativeAOTで起動。所持していない実機・署名環境は未確保と記録。|なし|
|2|数値契約の試作|Fix64候補、Int128中間演算、十進文字列変換、丸め・overflow、最小球運動を試す。ARM64上で同じ入力を実行する。|同じ数値テストのraw結果をx64/ARM64で比較。精度と性能の採否記録。試験未実施のCPUは未検証。|W1・ARM64実行機|
|3|描画・Reloadの成立性試験|C# Vulkan Bindingで三角形、既存GPU Shader資産の再現ビルド、CoreCLRコード更新、Shader差し替えを試す。|三角形の実キャプチャと対応Commit。対応しないコード変更が診断される。|W1|
|4|モバイルHost・リスク判定 G0|Android/QuestのC# Host、OpenXR loader初期化、iOS AOT最小アプリを試す。将来NN用のCompute経路を確認。|成功/失敗/未検証を分けた対応表。固定小数点形式と初期BackendをADRで確定。赤リスクには再見積もりを付ける。|W2・W3・必要実機/SDK|

## P1 — W05〜W12：操作できるエンジンの核

CLI・ECS・Headless・最小GameViewを一巡させる。  
期間見通しの確度：**中**。

|週|主題|その週の作業|受入条件|依存|
|---:|---|---|---|---|
|5|ID・Schema・正規入力|EntityId、ComponentId、FieldId、JSONC→検証→Typed IR、Revision、単位、移行版を実装する。|重複ID、未解決参照、未知フィールド、範囲外値が決まったエラーで拒否される。|前週までの共通基盤|
|6|最小ECSと固定Tick|generation付きEntity handle、型別Storage、Query、Deferred Command、決まったSystem順序を実装する。|生成・破棄・再利用・構造変更のテスト。Headlessで同じ入力列を再実行できる。|W2・W5|
|7|CLI・Command・Transaction|inspect、patch、run、test、captureの契約。Dry Run、expectedRevision、変更限度、保存の原子性を実装する。|古いRevisionと不正Patchを拒否。失敗時にAuthoringファイルが部分更新されない。|W5・W6|
|8|最小GameView G1|C# Debug Consoleの固定UI、実ゲーム描画、Play/Pause/Step、選択Entity表示、Captureをつなぐ。|CLIでSceneを変え、実フレームと値の変化を確認。単なるUIモックを合格にしない。|W3・W6・W7|
|9|生成コードとAOT登録|C# Component定義からSerializer、Field descriptor、Schema、AOT登録表を生成する。|手書き定義と生成物の対応が検索可能。NativeAOTで同じComponentを読み書きできる。|W5・W6|
|10|保存状態・実行状態の分離|Hierarchy、Inspector、保存値との比較、Runtime限定編集、Reset時の復元を実装する。|Runtime実験がAuthoringへ黙って保存されない。CLIとUIが同じHandlerを利用する。|W8・W9|
|11|最初のゲームとScenario|橋・扉・障害物を使う小型3Dコースを作り、固定入力、失敗Tick、復元を試す。複雑な動的物理はまだ使わない。|変更前は失敗、許可されたScene変更後は同じ入力で成功、復元すると元の結果。|W7・W10|
|12|LLM開発ループの基準値 G2|LLMにコード/Scene変更、ビルド、テスト、画像・状態確認を行わせる。初期タスクセットを凍結する。|少なくとも3種の操作を端から端まで実演。失敗率、介入時間、token、初回原因特定時間を実測。|W11|

## P2 — W13〜W20：検索と診断を製品機能にする

ソース、Asset、Runtime、テストを同じID体系でつなぐ。  
期間見通しの確度：**中**。

|週|主題|その週の作業|受入条件|依存|
|---:|---|---|---|---|
|13|テキスト検索とIndex版管理|全文/トライグラム検索、file hash、sourceRevision、ページング、除外パス、生成物分類を実装する。|変更直後の検索で古いIndexを黙って返さない。結果にファイル、範囲、Revisionを付ける。|前週までの共通基盤|
|14|Roslyn意味検索|Symbol検索、定義、参照、型階層、必要箇所の呼出関係を提供する。|同名Symbolを区別し、結果から該当Commitのコードへ移動できる。|W13|
|15|Code–Asset–Test依存Graph|Component→使用Prefab/Scene→System→Scenarioをつなぎ、影響範囲を取得する。|フィールド変更から影響するSceneと試験を限定取得できる。未解決関係は明示。|W9・W14|
|16|LLM Context Pack|必要なコード、Schema、診断、関連試験をtoken上限付きで集める。MCPは同じAPIの薄いAdapterにする。|全Repositoryを渡さず原因調査ができる。省略箇所と継続cursorを返す。|W15|
|17|構造化ログとTrace|EventId、RunId、Tick、System、Entity、CodeLocationを付与。集計、rate limit、ring bufferを実装する。|人向け文と機械用fieldを分離。欠落カウンタを確認。秘密情報・巨大配列が既定で流れない。|W6・W9|
|18|FrameBundleとAsset最小Import|build/asset hash、Tick、frame、補間率と画像・状態を束ねる。glTFのMesh/Material限定Importerを入れる。|壊れたAssetを診断できる。画像と別Buildの状態を組み合わせない。|W8・W17|
|19|Runner分離と初期Replay|Debug ConsoleをRunnerから分離し、低頻度Readback/IPCで表示。入力再実行・Snapshot形式を実装する。|Runnerを強制終了してもConsoleが生き、ログが残る。復元できない状態を成功扱いしない。|W10・W18|
|20|診断Alpha G3|最初に異なるTickの探索、Entity/field差分、失敗時Artifactをつなぐ。検索・ログの負荷も測る。|意図的な不具合を、画面・状態・ソース・試験の対応から再現できる。|W16〜W19|

## P3 — W21〜W28：ホットリロードと状態移行

CoreCLRでの反復を速くし、失敗時の復元を確実にする。  
期間見通しの確度：**中〜低**。

|週|主題|その週の作業|受入条件|依存|
|---:|---|---|---|---|
|21|Data Hot Reload|編集TransactionをTick境界で適用し、変更理由・旧値・新値を記録する。|実行中の数値変更とUndoを試験。失敗Patchが半適用にならない。|W7・W20|
|22|Asset/Shader Hot Reload|Texture/Mesh/Shaderを新旧Resourceで管理し、GPU完了を待って旧資源を回収する。|壊れたShaderでは旧表示を維持。RenderEpochが更新され、リソースリークを測定できる。|W18・W21|
|23|CoreCLR method更新|サポート可能なメソッド変更を適用し、非対応変更を分類する。|対応例は継続実行、非対応例は再起動または移行へ正しく誘導。黙って旧コードを実行しない。|W3・W21|
|24|CodeとStateの分離|Gameplay Systemを状態非所有の処理にし、StateはHost所有buffer/DTOと安定IDで保持する。|reload可能コードへの外部参照、static cache、native callbackの所有関係が検査できる。|W9・W23|
|25|Assembly差し替え|collectible ALC、実行停止点、delegate/callback解除、timeout付きアンロードを実装する。|アンロード成功と失敗を検出。失敗時はRunner再起動へ移行し、無限待ちしない。|W24|
|26|Component Layout移行|追加・削除・改名をFieldIdとSchema版で扱い、明示的MigrationまたはResetを選択する。|不互換Layoutを古いメモリに重ねない。migration失敗時に元の実行版へ戻れる。|W5・W25|
|27|再起動＋状態復元|CoreCLR/NativeAOTの再ビルド再起動、Snapshotの互換判定、入力再実行、Code/SimEpochを実装する。|AOTでコード差し替えを偽装しない。コード変更後の実行は元Replayと別branchに記録する。|W19・W26|
|28|Reload Alpha G4|100回のData/Asset/Code更新、compile失敗、migration失敗を連続試験する。|状態保持・リーク・時間の実測Report。NativeAOTとの差を明記して公開できる。|W21〜W27|

## P4 — W29〜W48：決定論的3D物理

固定小数点と順序制御による限定形状の物理Solverを実装・検証する。  
期間見通しの確度：**低**。

|週|主題|その週の作業|受入条件|依存|
|---:|---|---|---|---|
|29|決定論数値の製品実装|W2の数値型を固め、vector/quaternion、sqrt/normalization、丸め、overflowの全契約を実装する。|golden raw値とproperty test。OS・ISA依存float経路をSimulationから除去する。|W2・W4・W28|
|30|剛体Stateと積分|位置、回転、速度、質量、慣性、force/impulse、境界条件を固定小数点化する。|解析解で確認可能な自由落下・定速・単純回転を誤差予算内で通す。|W29|
|31|Broadphase|AABB、静的空間構造、動的候補抽出、BodyId順のpair生成、重複除去を実装する。|同じ入力から候補pairの順序と内容が一致し、全探索と照合できる。|W30|
|32|Sphere系Narrowphase|Sphere–Sphere、Sphere–Plane、Sphere–Boxと退化ケースを実装する。|接触点・法線・貫通深さの定義済みケースが一致。zero distanceを処理できる。|W31|
|33|Box–Box接触|回転Box、SAT、接触点生成、同順位の選択規則を実装する。|面・稜線・頂点接触、接触直前、完全重なりのgolden caseを通す。|W32|
|34|CapsuleとCompound|Capsuleの必要な組合せ、primitive compound、形状上限と拒否診断を実装する。|characterとragdoll用形状を構成可能。未対応形状は明示的に拒否。|W33|
|35|静的TriangleとMesh Cooking|静的三角形との限定衝突、固定されたMesh Cooking、BVH、feature IDを実装する。|同じ入力Meshとcook版から同じ物理Assetが生成される。動的凹Meshは非対応。|W34・W18|
|36|Contact Manifold|永続Contact、feature ID、点の選択・削減順、上限を実装する。|同一面上の接触点がランダムに入れ替わらず、manifoldをDumpできる。|W35|
|37|Impulse Solver基礎|固定反復回数の順次Impulse、非貫通、反発、有効質量を実装する。|二体衝突とstackの範囲内安定性。決定性と物理的妥当性を別々に判定。|W30・W36|
|38|摩擦・Warm Start|摩擦制約、接線方向の選択、蓄積Impulse、sliding/restingを実装する。|床上の静止・滑りを検証。warm-start cacheがSnapshotに含まれる。|W37|
|39|安定化・Substep|固定Substep、位置誤差補正、極端な質量比と速度の対応範囲を調整する。|指定stack/衝突で発散しない。範囲外は警告ではなく決まった失敗/制限動作。|W38|
|40|Ball Socket・Hinge|剛体間Joint、anchor、軸、誤差とImpulseの可視化を実装する。|振り子、扉、接続剛体の回帰。Joint errorをCLIで取得できる。|W39|
|41|Joint Limit・Motor|角度制限、速度/姿勢追従の限定Motor、飽和を実装する。|Motorとlimit競合、ゼロ質量相当条件の診断。単純ragdollを組める。|W40|
|42|Island・Sleepと実行順|island構築、sleep/wake、安定したConstraint順序。まずsingle-thread基準を確立する。|sleep counterと内部順序を含む完全Stateで再実行一致。|W41|
|43|Queries・限定CCD|Raycast、shape cast、sphere/capsule sweepによる限定CCD、kinematic controllerを実装する。|指定速度域で貫通を抑制。CCD非対応の形状と条件をManifestに記載。|W35・W42|
|44|Physics Snapshot・first divergence|bodyだけでなくContacts、Impulse、sleep、ID再利用、pending command、RNGを保存する。|途中Snapshotから再開して未中断runのraw Stateと一致。|W19・W43|
|45|クロスRuntime/CPU認証|固定solver版、同じcooked assetと入力で、x64/ARM64・CoreCLR/AOTを比較する。|定義済みsuiteの各Tick hashが一致。異なるbinaryそのもののhash一致は要求しない。|W44・試験機|
|46|最適化と決定性回帰|allocation低減、メモリ局所性、独立island並列化を評価する。|高速化ごとに基準raw結果と比較。worker数非依存が通らなければsingle-threadを認証構成とする。|W45|
|47|Physics Lab|stack、振り子、ragdoll、階段、外乱、斜面の固定Scenarioを整備する。|raw一致に加えて関節誤差、貫通、エネルギー、処理時間の基準を設定。歩行学習は対象外。|W46|
|48|Physics Alpha G5|複数seedの長時間・再起動・復元試験を行い、対応形状・範囲・CPUを確定する。|決定性証明書（実測範囲）と安定性Report。失敗時は8〜24週単位で再見積もり。|W29〜W47|

## P5 — W49〜W64：モバイル・Quest・Apple・Linux

実機でビルド、描画、入力、Lifecycle、状態一致を検証する。  
期間見通しの確度：**低**。

|週|主題|その週の作業|受入条件|依存|
|---:|---|---|---|---|
|49|Android C# Host製品化|初期canaryを本Runtimeへ統合し、lifecycle、surface、権限、入力Queueを整理する。|アプリ停止/再開、surface再生成でWorldとGPUが整合する。|W4・W28・W48|
|50|Mobile入力・Audio境界|touch/controller、audio lifecycle、端末clockとSimulation Tickの分離を実装する。|入力時刻を量子化し記録できる。Audioの完了順が物理Stateに影響しない。|W49|
|51|Mobile Vulkan|モバイルTexture、圧縮Asset、メモリ予算、GPU Validation、低負荷Forwardを整備する。|指定Android実機で実フレームを描画し、GPU時間とmemoryを取得する。|W3・W49|
|52|Android配布・保存|APK/AAB生成、署名手順、save/load、background/process kill復帰を確認する。|clean環境からbuild/install/launchが再現。鍵はRepositoryに置かない。|W50・W51|
|53|Quest OpenXR|instance/session/action setup、swapchain、predicted display time、stereo frameを実装する。|Quest実機で正しい両眼描画。NativeAOTとCoreCLRの状態は別記。|W4・W51|
|54|XR入力・相互作用|head/controller pose、action binding、haptics、grab用入力adapterを実装する。|Pose入力の記録・量子化・再生。実物Poseの未来値をゲーム結果と混同しない。|W53|
|55|Quest描画Profile|multiview、foveation capability、解像度/品質選択を実装する。|非対応拡張を要求しない。設定とGPU時間を対応付けて記録する。|W53|
|56|XR LifecycleとPause|装脱着、focus、再center、Simulation Pause、Frame loop継続を実装する。|Pause時にもHMDの追従を維持し、不快な完全画面固定を避ける。|W54・W55|
|57|Remote GameView|認証したDebug接続、縮小画像、Telemetry、capture requestを実装する。|画像と対応Tick/pose/frameを取得。HMD最終合成やpassthroughを取得済みと偽装しない。|W18・W56|
|58|Quest性能・耐久|固定scene、warmup、30分動作、GC、thermal、frame misses、72Hz予算を測る。|基準sceneの実測Report。Remote debug ON/OFFの計測差を分離する。|W57|
|59|macOS Metal Backend|C# Binding経由のbuffer/texture/pipeline/queueとwindow接続を実装する。|Winと同じSceneをMetalで表示。Shader変換の非対応機能を分類。|W4・Rendering共通契約|
|60|macOS ConsoleとReload|C# Consoleの入力・DPI・画像転送・再起動・Metal資源更新を接続する。|MacでもGameView、CLI、Data/Code更新、失敗Artifactを使用できる。|W59・W28|
|61|iOS Runtime/Metal|NativeAOT、touch、orientation、app lifecycle、GPU Resource、saveを統合する。|指定iOS端末で起動し小型Sceneを実行。CoreCLR JITは要件にしない。|W4・W59|
|62|iOS配布とDevice test|署名、device install、診断接続、memory pressure、sleep/resumeを検証する。|native symbolsとmanaged source mapを可能な範囲で同梱/保管。取得不能な情報は未取得とする。|W61|
|63|Linux Desktop|Vulkan、window/input/audio、Console、packageを最小構成で検証する。|固定Linux distro/GPUで描画とHeadless/CoreCLR/AOT試験。未検証distroまで保証しない。|W19・Rendering共通契約|
|64|Platform Alpha G6|Windows/macOS/Linux/Android/iOS/Questの対応matrixとReplay suiteを更新する。|指定Targetで同一入力の物理hash確認。未対応Runtimeを合格扱いせず、v1阻害条件を明示。|W49〜W63|

## P6 — W65〜W76：小型ゲームを完成できる描画・基盤

RenderGraph、PBR、Animation、Audio、UI、Asset処理を揃える。  
期間見通しの確度：**低**。

|週|主題|その週の作業|受入条件|依存|
|---:|---|---|---|---|
|65|RenderGraph正式化|resource access/lifetime、barrier、pass label、frame captureを公開契約へ整える。|read-before-write、use-after-free、未定義resourceを診断できる。|W64|
|66|PBR・Material・ライト|glTF Material、色空間、基本Light、shader layout生成、C#側bindingを整備する。|参照Sceneの材質・色空間比較。MaterialからShader/source/Assetを追える。|W18・W65|
|67|Shadow・Forward品質Profile|限定Shadow、解像度/品質profile、mobile向け簡略経路を実装する。|同じゲームがDesktopとMobileで意図した品質差になる。予算超過が見える。|W66|
|68|Skeletal Animation|skin、clip、blend、CPU/GPU skinningの一方を主経路にし、Game側状態を分離する。|アニメーションから物理への入力は事前量子化/記録。見た目のfloat値を物理へ逆流させない。|W66・Physics契約|
|69|Asset cache・依存再Import|content hash、importer版、settings、dependencyによるcache、最小streamingを実装する。|変更された依存のみ再build。物理cookと見た目Assetの版を区別。|W18・W68|
|70|描画CPUコスト・Instancing|RenderWorld extraction、culling、sorting、instance描画と負荷計測を整備する。|対象sceneで0定常allocation目標を測る。診断のための例外allocationは別集計。|W65・W69|
|71|ゲーム用UI・Audio・Input|C# UI最小部品、sound再生、volume、controller/touch remappingを整備する。|title/pause/options/goalの一連をゲーム側コードで作れる。|W50・W68|
|72|Scene・Prefab・Save移行|Scene遷移、Prefab参照・override、save format/version、migrationを整備する。|ゲームを閉じて再開可能。saveの互換性失敗を構造化通知する。|W5・W26・W71|
|73|SDK・Package境界|engine/game分離、project template、依存version、NativeAOT登録生成を利用者向けにする。|新規ゲームをテンプレートから作り、engine内部の直接patchなしでbuildできる。|W72|
|74|Visual Regression|固定Camera/露出/seed、Color/Depth/ObjectId取得、許容誤差、baseline承認を実装する。|テスト更新とbaseline更新を別承認にする。異なるGPUの画像にbit一致を要求しない。|W65・W73|
|75|GameView診断の仕上げ|RenderGraphビュー、Profiler、field provenance、code jump、最小Scene selectionを統合する。|遅いPass・黒い画面・値上書きをConsoleから調査できる。複雑なScene Editorは対象外。|W20・W74|
|76|Gameplay/Rendering Alpha G7|小型物理パズルを、titleからclear/saveまで通しで仕上げる。|音・UI・Asset・物理・配布を含む作品が実行可能。単なるレンダリングサンプルではない。|W65〜W75|

## P7 — W77〜W88：機械学習レンダリング

実際の学習済みモデル1系統をGPU上で動かし、品質と時間を測る。  
期間見通しの確度：**低**。

|週|主題|その週の作業|受入条件|依存|
|---:|---|---|---|---|
|77|ML効果・モデル契約の選定|小型denoiser等1系統を選び、配布可能な学習済み重み、演算subset、データ権利、目標を固定する。|学習済みと確認できる重み・評価データ・licenseを確保。形だけのNeuralPassは不可。|W4・W76|
|78|CPU参照推論とBaseline|対応演算をC#で参照実装し、holdout画像/連続frameで非NN手法と比較する。|入力shape、layout、精度、期待出力、品質・時間を保存。品質基準を実装後に都合よく緩めない。|W77|
|79|Model Asset Compiler|選定形式/限定ONNX subsetをversion付きmodel packageへ変換する。未知opと過大shapeを拒否する。|重みhash、op list、workspace、入出力契約をCLIで検査できる。万能ONNX実装に広げない。|W78|
|80|Compute推論Kernel|Conv/MatMul/Activation等、選定モデルに必要なGPU Kernelを実装する。|CPU参照と許容誤差で比較し、NaN/Inf・layout不一致を検出する。|W79・W65|
|81|単一GraphへのML統合|texture/tensor view、resource lifetime、synchronization、GPU内入出力をRenderGraphに載せる。|毎フレームCPU経由copyが隠れていないことを計測。GPU書込み依存が正しい。|W80|
|82|Neural Debugビュー|tensor shape/layout/dtype、min/max/mean、選択slice、weight/source版、history状態を表示する。|LLMがtensor全体でなく要約から異常を特定し、必要sliceのみ取得できる。|W81・W75|
|83|Vulkan能力別最適化|FP16やcooperative matrix等は実機能力がある場合だけ追加する。|汎用Computeとの出力比較。拡張なしでも非NN fallbackへ正しく切替可能。|W80・実GPU能力照会|
|84|Metal ML経路|まず共通Computeでモデルを実行し、OS/機種が対応するML/Tensor APIの最適化可否を試す。|同一モデルの実出力を確認。native ML未実装時はCompute対応と明記する。|W59・W81|
|85|画質・ちらつき・速度判定|holdout、camera motion、細線・透明物などを評価し、GPU時間/メモリを比較する。|品質と速度の両方のReport。非NNより遅い効果を無条件にONにしない。|W82〜W84|
|86|Mobile/Quest ML評価|縮小モデル/低解像度と非NN fallbackを試し、thermal/frame budgetを確認する。|端末ごとのaccelerated/generic/fallback/unsupportedを出力。Quest専用AI機能を存在確認なしに使わない。|W58・W85|
|87|Model安全性・更新|モデルsize/shape/op制限、hash、ライセンス、無効化、更新時history resetを整備する。|壊れた/過大なモデルで実行不能になる前に拒否。Model更新が物理hashを変えない。|W79・W86|
|88|Neural Rendering Alpha G8|学習済みモデル1系統の全経路、CPU参照、GPU測定、比較UIを仕上げる。|少なくともWindows/Metalの指定GPUで実推論。Questは予算を満たす経路か明示的fallback。|W77〜W87|

## P8 — W89〜W100：自分以外が使えるBeta

複数の利用例、LLM評価、安全性、耐久、外部利用を検証する。  
期間見通しの確度：**低**。

|週|主題|その週の作業|受入条件|依存|
|---:|---|---|---|---|
|89|Physics Lab利用検証|第三者がstack/ragdoll/joint外乱を構築し、replayから原因を調べる手順を作る。|物理APIが内輪のコード修正なしに利用可能。既知の物理制限を再確認。|W48・W88|
|90|小型ゲーム完成|物理パズルのcontent、UI、音、save、performanceを完成させる。|新規projectとして再構築し、配布版で開始→clear→再開ができる。|W76|
|91|Quest利用例|XR物理展示/操作sampleを作り、HMD装着、controller、pause、restore、診断を通す。|実機操作を第三者が再現できる。XR入力を保存した物理Replayが一致。|W64・W89|
|92|LLM評価の本試験|未公開の変更/不具合タスク、固定Agent版・prompt・予算で成功率と介入工数を測る。|W12の基準と比較。試験問題/検証器を実装Agentが書き換えない。|W12・W90|
|93|故障注入と原因説明|stale index、bad asset、競合Patch、誤ったpass依存、欠損trace等を注入する。|事実とLLM仮説を区別し、取得していないLast Writer/原因を捏造しない。|W92|
|94|Native Interop耐久|callback lifetime、ABI、pinning、GC、resource destruction、Unicode/path、例外境界を確認する。|異常終了とLeakを再現するsuiteを用意し、重大問題を解消する。|W64・W88|
|95|権限・Secret・配布監査|ローカル認証、リモート認証、scope、sandbox、SBOM、鍵、ログの秘匿を監査する。|任意C#実行とScene編集の権限を分ける。公開portやRepository内の鍵がない。|W7・W57・W94|
|96|速度・token・ログ量改善|検索latency、Context量、Reload、capture、diagnostic overheadを測定改善する。|数字を固定benchmarkとともに保存。LLM向け機能を切るだけの性能改善を禁止。|W92・W95|
|97|ドキュメント・チュートリアル|最短導入、CLI reference、Component追加、hot reload、物理debug、ML導入を文書化する。|文書のコマンドがCI/clean環境で実行できる。サンプルとSchema版が一致。|W96|
|98|外部利用テスト|少人数の利用者に新規小型ゲーム/不具合修正を試してもらう。|開発者の口頭補助が必要な箇所を記録。外部者未確保なら未達とし、自己試験で代用済みにしない。|W97・試験協力者|
|99|API凍結と移行修正|公開APIを整理し、schema upgrade、deprecation、重大UX/動作バグを直す。|安定版候補の互換性方針を固定。新しい大型機能を入れない。|W98|
|100|Beta/RC判定 G9|対象別の機能、決定性、性能、LLM課題、Reload、配布の証拠を集約する。|Criticalが残ればRCを出さず、26週予備枠への再計画を作る。|W89〜W99|

## P9 — W101〜W104：v1.0の受入・配布

再現可能な配布手順、対応表、既知制約を確定する。  
期間見通しの確度：**低**。

|週|主題|その週の作業|受入条件|依存|
|---:|---|---|---|---|
|101|Clean環境の再構築|依存lock、SDK、shader/model compiler、cooked assets、NativeAOTを新しい環境で再buildする。|手動の隠れた作業がない。署名timestamp等によりbinary hashが変わる箇所は分けて記録。|W100|
|102|最終長時間・全Target試験|決定性10万Tick級、Reload連続、device lifecycle、OOM/Crash、Release性能を確認する。|認証matrixの全必須セルが証拠付き。未達は対応表から除くかreleaseを延期する。|W101|
|103|配布・Release Notes|package、symbols、SBOM、known issues、start guide、対応GPU/OS/RID、モデルlicenseをまとめる。|サンプルゲームとエンジン配布の両方を検証。Store審査完了を予定の前提にしない。|W102|
|104|v1.0 G10・次版計画|受入条件を再確認しtag、ドキュメント、検証証明書、2.0 backlogを確定する。|要件に対応する実装と実行証拠があり、小型ゲームをengine改造なしで制作・配布できる。|W103|

## 予備枠と再計画

追加26週は最初から特定の機能へ使い切らない。大きなリスクは、固定小数点3D Solverの安定化、C#モバイルHost、CoreCLR/NativeAOTの差、Metal/QuestのGPU挙動、選定したNeuralモデルの実用性である。各ゲートで未解決量から再配分する。

W48の物理が未達なら、8〜24週の再実装/検証を別WBSとして見積もる。元の104週の後半を無理に詰めたり、非決定論Backendへ黙って置換したりしない。予備枠を超える場合は完成予定も延びる。Android NativeAOTの正式サポートは外部依存であり、待っても確約できる日付は設定しない。

## 毎週の作業カード

```yaml
week: 1
goal: この週の単一の主要成果
owner: integration
allowed_paths: []
blocked_by: []
acceptance_tests: []
required_artifacts: [commit, build-manifest, test-report]
security_sensitive_changes: []
human_hours_budget: 20
actual_human_hours: null
status: planned
known_issues: []
next_week_handoff: null
```

2年先までAPI詳細を固定しない。ただしC#の所有境界、決定性の保証対象、正規データ、証拠の形式、受入条件を緩める変更はADRと明示的な承認が必要。

## 参照

仕様・技術的根拠・完成条件は同梱の `CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md` を参照。機械処理用の同一バックログは `CSharp_LLM_First_Engine_Backlog_104w.json`。
