# 標準C#によるLLM向け描画制作 — 現状確認と再優先ロードマップ

2026-10-05のHot Reload依頼で、[C#描画制作のwatcherと常駐Compiler](render-live-authoring-progress.md)を追加した。[公開Module契約](../spec/render-live-authoring-v1.md)からScene／Shader／Passを制作し、全Emitの私有ALC候補・GPU全float検査・共有slot交換へ接続する。編集中のRestore／MSBuild／host再起動を省き、C#結果を画面反映に先行して取得する。実SceneのCompile約66〜99ms、Cache有の変更後Present約0.54〜0.68秒。Windows CoreCLR Showcaseでの初回接続であり、Console／SDK watcher、任意ゲーム状態移行、非同期Cook／長期容量／他Targetは後続。以下のwatcher未接続は対象と時点を区別して読む。

2026-10-05のRenderer初期化改善で、[Shader製品に続くGPU Pipeline Cache](build-startup-performance-investigation.md)を公開Rendererの任意設定とShowcase既定起動へ追加した。初期化stageとShader hash別の実vkCreate時間を取得でき、GPU／driverごとに検査したopaque dataを再利用する。CoreCLRの同Source比較はRenderer8.390→0.305秒、最終通常起動は0.275秒／first Present2.794秒。GPU画素同値・破損復旧・資源回収を確認した。作者Shader／Passの構成は変更せず、Shader Cook Cacheとdriver cacheの責務を分ける。初回・新しいShader／driverのCompileは必要で、他TargetやLLM制作評価の完成とは区別する。

2026-10-05のCoreCLR起動短縮「実装よろしく」で、制作Jobの[永続Shader Cacheと起動工程改善](build-startup-performance-investigation.md)を追加した。[公開契約](../spec/shader-cook-cache-v1.md)のPost／Material／G-buffer／Lighting製品を別プロセスでも依存検査して再利用し、工具全bytes検証をJob内で共有する。Showcaseは通常制作hostへ分離し、CLIの変更なしRestore／Buildも省く。同Sceneのfirst Present40.242→12.584／13.115秒、19 disk hit・0 Cook／Slang、GPU画素同値を確認。公開制作の検査とShippingのowned製品を維持する。残るRenderer初期化8.6〜10.4秒の内訳は未分解で、次の起動短縮候補とする。描画能力の追加工程10.13やDF5の制作評価とは別の工程である。

2026-10-05の再依頼「Deferred全体のGPU時間計測とメモリ削減」で、最新3 Cascade構成の[全段階計測と再利用](deferred-performance-and-memory-progress.md)を追加した。最新の現在地は10.13。History初期化uploadと診断poolを削減し、各Runtime内の変更前後全値一致を確認した。Runtime間の完全一致と通常Frameの速度改善は未達として分けて記録する。

2026-10-05の継続指示で[Cascade → Volume Fog → Scene反射Probe／GI](graphics-cascade-fog-probe-progress.md)を追加した。公開C#と型付き資源から組み立て、便利APIを同じ所有保存・候補交換へ接続する。最新の追加工程は10.12。以前の10.11以前の現在地・未実装記述は各時点の履歴として読む。

2026-10-05の「Deferred全体のGPU時間計測とメモリ削減」で[全段階の時間・容量改善](deferred-performance-and-memory-progress.md)を追加した。Geometry／Lighting／GuideとPostのGPU区間を同じ実frameへ結び、未使用Forward資源・packed容量・readback初期確保を削減した。通常1080pのnative割当108.056MiB／10.713%減、作者Shader・Pass・全公開中間値／4 Historyを維持。この工程の現在地は10.11。以下の全Deferred未計測・容量改善待ちは各時点の履歴として読む。

2026-10-05の「Console／Reload統合 よろしく」で[DeferredのConsole／Reload統合](development-deferred-pipeline-progress.md)を追加した。owned DPV5／Plan10を既存Asset経路へ接続し、実G-buffer診断、保持Capture、現在値保存・cold復元、Asset Reload／Runner再起動、GPU共有表示／consumer Resizeを確認した。Sample CoreCLR／NativeAOT／SDK v2 CoreCLR各51検査、統合137検査、各14実Present・通常画像転送0、正常producer33／consumer12 Renderer回収。10.10が最新現在地。全Deferred性能・容量削減・長期60FPSと品質／DF5／LLM制作評価は次工程。以下のConsole未接続記述は各時点の履歴として読む。

2026-10-05の継続「よろしく」で[Deferred G-bufferと公開画面効果](deferred-guides-progress.md)を接続した。同producerのDepth／exact ID、任意packingのowned numeric Normal／Roughness、実頂点製品・前完了frameのrigid Motionを既存Hi-Z／AO／SSR／空間filter／4 Historyへ公開C#から接続する。Windows両Runtime各128検査と共有probe各40、実1080p Present各12回・通常画像転送0、owned CLI各2・別PID cold復元を確認した。10.9が最新現在地。Guide付きは4serial submission、全Deferred時間／長期60とConsole／SDK／Reloadは次工程。以下のguide未接続記述は各追加時点の履歴として読む。

2026-10-05の「出来るところまでよろしく」で[DF3／DF4初回の公開Deferred Pipeline](deferred-pipeline-progress.md)を追加。[契約とC#例](../spec/deferred-pipeline-v1.md)のJob／Graph自動Cook、方式選択、HDR→作者Color／既存Post／UI／1080p実Present、現在値のPlan10／owned DPV5と別PID再描画へ接続。Windows CoreCLR／NativeAOT各68検査、実Present各12回・通常画像転送0、CLI各2ケースと正常観測資源の回収を確認した。10.8はGuide接続前の現在地。3serial submissionのtimestamp／barrier記録はPostだけで、性能・安定60／DF5は未確認。次は同View／frameの明示guide→AO／SSR／Motion等とConsole／SDK。

2026-10-05の継続「次よろしく」で[DF1読者側／DF2独立HDR](deferred-lighting-progress.md)の初回範囲を追加した。[制作契約](../spec/deferred-lighting-v1.md)の型付き同pixel読者、Compute BRDF／Light／Cube／Shadow、作者式の出力・所有製品／CLIを実GPUへ接続した。次の実装はDF3 Post／Present＋DF4の制作Job・全構成保存。10.1の不足は追加計画時点の監査、10.6／10.7は追加実装の現在地として読む。

作成・更新: 2026-10-05（日本時間）。版: 22。状態: 設計・再優先計画と追加実装の現在地。初回作成は文書のみ。その後の明示依頼で[標準C#制作APIの限定実装](rendering-authoring-workflow-progress.md)、[S3の公開Normal / Roughness](render-surface-data-progress.md)、[S4初回のNormal map・複数Light・静的環境IBL](material-lighting-environment-progress.md)、[S5初回の公開AO / SSR](screen-space-effects-progress.md)、[S3 / S5の公開Motion・数値History・TAA](temporal-rendering-progress.md)、[公開Temporal AO / SSR](temporal-screen-space-effects-progress.md)、[公開Hi-Z・SSR精密化・空間denoise](screen-space-quality-progress.md)、[16ステップ容量削減と1080p実測](screen-capacity-and-1080p-progress.md)を追加した。今回の実GPU最終結果は専用進捗で管理し、全段階の完成とは区別する。

入口: [計画書索引](README.md) / [長期描画設計](../spec/llm-rendering-development-architecture.md) / [UE能力ロードマップ](../spec/ue-rendering-capability-roadmap.md) / [現在の作業](current-week.md)。

2026-10-05の「DeferredをLLMが実装するのに足りないものを検討し、制作ロードマップに加えよ」で、[Deferred制作lane DF0〜DF5](#10-deferredを公開cから制作する追加lane)を追加した。公開Raster／MRT／Image、Surfaceと照明の分離、Forward色に依存しないHDR producer、画面側Light／Cube／Shadow Bindingが主な不足。現行コードの読み取りに基づく追加計画であり、Deferred実装・GPU確認の成果ではない。既存のCascade候補を取り消さず、必要な共通基盤をS3／S4／S5へ組み込む。

2026-10-04の最新追加は[公開Directional Shadow](directional-shadow-progress.md)。標準C#で名前付きproducerとMaterialを構築し、typed Visibility／対応LightのDirectへ接続、実Graph・所有保存・別PID復元を確認した。次は[独立Depth Resourceを使うCascade](../spec/shadow-resource-extension-plan.md)。最初の1 mapを設計上限にしない。AO／SSR・静的Probe GIに続く段階であり、長時間・一般品質／他Targetの受入とは区別する。

## 1. 判断と今回の調整

現行の型付きShader、公開Pass、所有Package、実GPU実行、検査・保存・診断・候補交換は、この方向に沿っている。これらを活かし、**標準C#で記述した描画の意図から、検査した候補の表示・変更・保存までをつなぐ制作工程**を次の中心課題にする。

Three.js / TSLからは、Sceneへ描画物を追加し、GeometryとMaterialを再利用し、値やTransformを変更し、Scene出力へ効果を接続する概念と操作順を採る。本エンジン固有の所有権・型・座標・色空間・Target契約を明示する。同名APIによる互換を装わず、全面的な記法移行を前提にしない。

優先順位を、次のように調整する。

1. 実装と探索情報のずれを解消し、比較する制作課題を小さく固定する。
2. C#宣言からCompile / Cook・Binding・所有Package・候補反映・保存までを自動化する。
3. 自然な変更APIと、原因へ辿れる探索・診断を整える。探索・診断は2の最小実装から並行する。
4. 公開画面データと一般Pass / Resourceを、制作課題に必要な単位で広げる。
5. 材質・Light・間接照明・反射・Volume・描画方式を、その公開契約の上へ足す。

Windowsを主経路として改善する。他Targetの契約を維持し、実機実行は別の依存で進める。高度な描画能力とUE相当の長期目標は保持する。原[104週計画](CSharp_LLM_First_Engine_Weekly_Plan_104w.md)と[長期計画](CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md)は原本を変更せず、本書を追加計画として使う。段階番号は暦週・工数・一括着手指示を表さない。

## 2. 現状をコードと確認結果に照合した評価

2026-10-04の初回計画作成時に作業ツリーを読み取った評価。下表は実装前の判断を保存する。その後のS0/S1/S2変更は[API見直し結果](rendering-authoring-workflow-progress.md)と下記6節の現在地で確認する。「不足」は、その基礎がないという意味ではなく、通常の制作工程に必要な接続や公開範囲が残っていることを示す。

|層・対象|利用できる現在の基礎|不足・次の変更|
|---|---|---|
|Scene / Camera / Geometry / Material / Light|[RenderSceneBuilder](../src/Engine.Rendering/RenderSceneBuilder.cs)でID付きMesh、Material、Texture、Camera、Instanceと単一方向Lightを登録。`SetTransform` / `SetCamera`、所有Frameを生成できる|追加中心のAPI。削除、Instanceの材質差替え、Material基本値・Texture・Lightの変更、Geometryと描画物の概念整理、階層・再利用Sceneは後続|
|Shaderの正規入口|[ShaderExpr / 契約](../src/Engine.Rendering/ShaderContracts.cs)、[ShaderGraphBuilder](../src/Engine.Rendering/ShaderGraphBuilder.cs)の型付き式、意味注釈、Surface、Sampling。`+ - * /`は実装済み|広い演算・制御フロー、共有関数Moduleの管理は後続。通常のC#関数で式構築をまとめることと、再利用IR Module・出所・版管理を提供することを区別する|
|Material変更|[MaterialProgramBinding](../src/Engine.Rendering/MaterialProgramBinding.cs)の`WithUniforms`でowned Bindingを差し替え可能。実GPU側は変更値を既存Uniform資源へ書く|利用者はBinding再作成・Sceneへの再bindを行う。型付きParameterと材質変更の一貫した入口を補う|
|色・数値Pass変更|[SetColorUniforms](../src/Engine.Rendering.Vulkan/RenderPipeline.cs)はCook / Graph再構築なしで更新し、現在値をExportできる|辞書の名前・component数を制作側が合わせる。型付きParameterからBindingを生成する上位入口が必要|
|公開Pass / Resource|[Forward構成](../spec/render-target-composition-v1.md)、色DAG、Sampling、History、[一般Compute / Copy](../spec/general-render-passes-v1.md)。数値BufferはFloat4 / None、独立extent、usage、単一writer、実Barrierへ接続|Geometry producerは単一Forward。一般Image / subresource / layout / atomic / 任意dispatch / Queue / Raster Passは未対応。色DAGを任意の照明方式の完成としない|
|Targetと実Device|[Target宣言移植性](../spec/render-target-portability-v2.md)と実Rendererの能力照会。Windowsは実行、Linux / Android / Quest3はoffline Compile|Apple Metal、他OSのloader / surface / Present / lifecycle、XR、SDK統合は後続。宣言Compile、Backend実装、実Device検証を別に示す|
|Cook / Package|IR、固定Slang、Reflection、owned Shader / Texture / Plan、DPV2 / DPV3がある|IR保存→CLI Cook→製品load→名前付きBinding→Plan→DPVの配線が制作側に残る。依存判定・Cache・制作Jobで統合する|
|候補交換 / 保存|[PipelineDevelopmentSession](../src/Engine.Rendering.Vulkan/PipelineDevelopmentSession.cs)のRevision検査、候補GPU検査、失敗時旧版保持。Console保存・別Runner復元・Historyのcold再蓄積|C#変更からこの交換境界までを統合していない。成功候補のHistoryは現在cold開始。GPU History pixelsのcheckpointは別工程|
|探索 / 修正用診断|Shader診断はCode / Node / Source / Expected / Actual / Hint。CLIでPackage、Pass、実frame→Shader / IRを局所Inspectできる|公開APIカタログは分散・手書き。Pass / Scene等はCode中心。接続経路と共通の修正用schema、表現要求→選択方式→実出力の追跡を補う|
|Source位置|一部の構築入口にCallerFilePath / Line、明示Source指定がある|演算や演算子では明示Sourceなしに`<constructed>`となる場合がある。式の失敗を実C#位置へ辿る手段が必要|
|描画表示 / 診断|Consoleの独立1080p共有GPU表示、通常画像転送ゼロ、要求時Capture、Pass時間・資源の出所がある|新しい構成ごとの長期性能・安定60FPS、一般AOV、すべての宣言と性能情報の対応は別に確認する|
|LLM制作評価|最小例、数値参照、実GPU検査、失敗保持の確認結果がある|LLMが初見の制作課題を完遂する成功率、修正回数、操作数、完成時間は今回測定していない|

実装の主な証拠は[Material Program進捗](material-program-bindings-progress.md)、[View進捗](render-view-progress.md)、[History保存進捗](development-history-progress.md)、[一般Pass進捗](general-render-passes-progress.md)。最後の一般Pass DirectはWindows CoreCLR / NativeAOT各86検査、Consoleは3経路の保存・復元・実1080p Presentを確認した。この結果を、他Target実行やLLM制作評価の成功へ読み替えない。

数値BufferのSamplingは現在Color / Computeの経路である。Material Programの公開Bindingはnumeric UniformとTextureで、数値BufferをMaterialへ直接bindする契約は未対応。一般Bufferの追加を、すべてのShader StageへのBinding達成と扱わない。

具体的な探索情報のずれとして、[ShaderCommands](../src/Engine.Rendering.PipelineProbe/ShaderCommands.cs)の`colorPlanScope`には、一般Bufferが保存契約外という旧説明とschema3表記が残る。現在はschema5に限定数値Bufferを保存する。まず説明を現契約に合わせ、続いて契約登録から探索情報を生成する計画にする。**この指摘は計画上の残務であり、今回CLI実装を修正したものではない。**

`BuildFrame`は現在、Mesh / Material / Instance配列を所有copyする。安全なSnapshot契約は維持し、静的Assetと動的変更の世代を分けて再利用する設計を検討する。今回そのallocation量や速度への影響は測定していない。

## 3. 四層の責務と共通契約

|層|責務|利用者に見えるもの|
|---|---|---|
|制作API|Scene、Camera、Geometry、Material、Light、Shader、Passの構築・変更|標準C#、型付きhandle / Parameter、再利用関数・Scene・便利なMaterial / Effect|
|型付き宣言|Shader式、Stage、入出力、色空間・座標、Resource依存・usage・History、表現要求|所有宣言、stable ID、Source Map、依存と期待契約|
|実行計画|Targetと実Device能力の検査、Cook、Binding、資源確保、同期、GPU実行|生成Shader / Layout / Graph、選択理由・不足能力、実Pass / 資源 / 時間|
|開発支援|探索、変更影響、候補反映、Capture / Inspect、計測、保存・復元|版付きCatalog / 診断、Revision、局所Context、Artifact参照、変更結果|

便利APIと詳細制御用の公開Pass / Resource APIは、同じ型付き宣言へ到達する。便利用の隠れた固定Pass列やSample専用分岐を増やさない。生成されたBinding・資源・同期はInspectでき、詳細編集後も同じ検査・候補交換・保存を使う。

「標準C#」は、通常のC#から公開APIを呼び、型付きShader式と描画宣言を構築する意味である。任意のC#メソッド本体・副作用・CPU制御を自動でGPUへ変換する契約へ広げない。Native Shader / Pass / Backend拡張はStage・署名・access・Capabilityを明示した別の拡張口として残す。

C#ソースと制作Assetを編集の正本とし、IR / Cook製品 / owned Runtime Packageは由来・版を持つ生成物にする。保存したPackageだけから実行・復元できることと、元C#へ編集として戻れることは別の要件である。再編集に必要なソース参照・宣言・版を制作側で保存し、PackageがC#ソースを完全復元できると約束しない。

人間用UIとLLM用CLIは同じ変更・検査入口を使う。GPU結果・タイミングから権威あるSimulationを直接変更しない。公開Snapshotの隔離、色空間、寿命、有限値、予算、Cook済み実行とNativeAOTは継承する。

## 4. 通常の制作工程を自動化する設計

以下は将来の工程であり、新しい公開API名・CLIコマンドの実装済み例ではない。

```text
標準C# / 制作Assetの変更
  → 所有宣言と変更Revisionを取得
  → 型・所有・依存・Targetの静的検査 / 変更影響の分類
  → 変更依存だけIR生成・Cook / Reflection・Binding生成
  → owned候補Packageと実行計画
  → 必要な候補GPU検査・Preview
  → Revisionを再照合してFrame境界で反映 / 失敗時は旧版保持
  → Capture / Inspect / 計測 / 制作宣言と成功Packageの保存
```

Shippingは同じ宣言から事前Cookした製品を使い、CompilerやLLMをRuntime必須依存にしない。開発時にC#を再build / Reloadする経路とShader依存をCookする経路を連携させる。NativeAOTに任意C#の動的実行・動的アセンブリ生成を要求しない。

|変更|実行の方針|確認すること|
|---|---|---|
|Uniform、Transform、Camera等の値|既存の更新口と動的世代を利用。Shader意味 / layoutが変わらなければ再Cook不要|型・範囲・有限値・owner。現在値の保存 / Export。GPU使用中領域の安全な更新|
|Texture内容、Geometryデータ|変更Assetと依存だけを再生成・upload。形式 / layout変更を分類|共有参照・由来・upload完了・旧資源の寿命、画像 / 出所、容量|
|Shader式、Pass接続、Resource形式、Materialモデル|候補宣言をCompile / Cookし、実GPU検査後に交換|依存・ABI / Binding / Capability・有限性・要求した品質、失敗時の旧版保持|
|Target / Profile / 必須表現|共通宣言を非破壊で再Compileし、許可した選択を記録|実Device facts、必須 / 任意、未対応の具体理由。独自Passの暗黙削除や無許可の代替を防ぐ|

制作Jobは、Source / 宣言 / Compiler / Target / 依存hashをCache keyへ含める。Cache hitは型・製品由来の検査を省く理由にしない。変更されなかったShaderを再Cookしないことを記録で確認する。

Jobに期待Revisionと対象範囲を持たせ、Compile待ち中に新しい編集が来た場合、古い完了結果を最新として反映しない。watchは明示的に有効化し、重複変更をまとめ、キャンセル・失敗・再試行を観測可能にする。CPUの制作JobとGPU所有threadを分離する設計とし、GPU並列Queueや描画thread化を、この自動化の必須条件にしない。

候補失敗時は旧表示・旧Plan・旧Stateを維持し、候補資源を回収する。成功時のHistoryは現行のcold開始を既定にし、将来の互換History保持は別の公開契約とする。通常の値更新に全画像・全Tensorのreadbackを毎回要求せず、候補検査と要求時診断を通常表示から分ける。

## 5. 自然な変更、探索、診断の設計

制作APIでは、Scene内の描画物、Geometry、Material、Camera、Light、Pass / Resourceを型付きhandleとstable IDで参照する方向を採る。具体的な型名は実装前の限定仕様で決める。既存のstring ID入口は互換経路として保ち、handleのowner・世代・削除済み参照を検査する。

Sceneへの追加・削除、Transform、描画物のGeometry / Material差替え、Material値 / Texture、Camera / Light、Pass接続の変更を同じ変更結果へまとめる。失敗時には部分更新を残さず、期待Revision・影響範囲・再Cookの有無を返す。変更可能な制作Sceneと、所有済みFrame / Packageの不変性を分ける。静的Assetの共有は利用者の公開配列を再利用することではなく、内部所有の版付き資源で成立させる。

CatalogはAPI / schema版、入力・型・意味・Stage、使用可能Resource、制限・予算、必要Capability、TargetのCompile / Runtime / 実機確認状態、最小例と診断を返す。手書き説明を別々に増やす代わりに契約登録から生成する方向を採る。実Device factsは取得元とquery世代を持ち、Target名や利用者の宣言だけで実機確認済みと扱わない。

ShaderとScene / Pass / Resource / Bindingの診断を共通の版付き形式で返す。既存Codeは維持し、対象ID、原因Node / Parameter、Source位置、入力から利用Passまでの接続経路、Expected / Actual、修正候補、Target、Job / Revisionを補う。判明しない位置は不明と示し、推測した行番号を出さない。演算子のSource位置は明示Source、構築helper、生成支援の小さな案を比較し、Roslyn等の追加依存を先に必須化しない。

宣言Passから生成Shader / Package SHA、実GPU Pass、入力 / 出力Resource、Capture、GPU時間を同じRevisionで追えるようにする。CPU wall time、Cook時間、GPU timestamp、待機、Presentは分けて返す。型の診断だけで黒画面原因が分かるとはせず、実出力とvalidityを確認できるようにする。

API例はゲーム側だけで構築できるものを残す。便利なEffectの例に加え、同じ結果を公開Shader / Passで作る小例を置く。一般的なC#関数や既存演算子で十分な場面を優先し、swizzleや関数Module等の記法追加は、小さな比較で修正容易性が改善したものから採用する。

## 6. 再優先した実装段階と完了条件

以下は段階ごとの成果物と完了条件。探索・診断と制作課題の記録は各段階に伴い、全面Catalogや総合Editorの完成待ちにしない。

|段階|成果物・依存|その段階の完了条件|
|---|---|---|
|S0 現状と課題の固定|現契約に一致する探索情報の最小修正、制作工程のbaseline、下記課題のpilot定義。既存APIを利用|限定数値Buffer / 保存 / Target状態を正しく取得。実装に合う最小例へ辿れる。制作の手動工程と未測定指標を記録|
|S1 制作Jobの最小統合|C#でScene / Material / 独自ColorまたはComputeを構築→変更依存Cook→Binding / owned候補→反映→保存。S0の必要範囲|低水準IRファイル・Cook製品・名前辞書を利用者が毎回配線せずに一巡。型 / GPU失敗・stale Revisionでは旧版保持。保存製品だけで別Runner復元。Cook済みNativeAOT実行を維持|
|S2 変更APIと修正の一貫性|値 / Asset / topologyの分類、型付きParameter / handle、追加・削除・差替え、局所Catalog / 共通診断。S1を再利用|値変更は再Cookなし、構造変更は候補交換。共有MaterialとInstance変更、削除参照、失敗で部分変更なし、Source / 接続経路の修正課題を通す。現在値と宣言を保存|
|S3 画面データとResource拡張|Normal / Roughness、rigid Motion / 数値Historyに、固定 / Render相対extentの公開Hi-Z、条件付きfetchとDepth単調性query、明示Buffer予算・所有保存を追加。一般Image / mip / subresource・独立extentの拡張は課題ごとに選ぶ|ゲームC#で独自の画面効果を作り、意味・座標・extent / validity、独立参照・実GPU・Inspect・所有保存を確認。新構成の実1080p・短時間性能を確認。長期性能、複数View / 一般変形は別の受入|
|S4 材質と照明の制作|Normal map / 最大16 Light / 環境IBLに、6方向HDRの静的Diffuse Probeと公開1〜2 donor合成を追加。次は公開Shadow producer / Light別visibility → Cascade、Lightmap / 動的GI。S1 / S2と必要Resourceを使う|Material / Light / 環境の変更→Preview→原因追跡→保存を完遂。固定Sceneの画質・単位・予算を事前基準で確認。専用Sample内分岐を要求しない|
|S5 高度な方式・規模|Hi-Z / AO16 / SSR16・4 / 空間filter / 4 Historyを公開helperへ統合。raw / spatial / resolved producerとtyped Parameter、owned保存・実1080p Present・Console / SDK接続を確認。階層ray traversal、画面外反射 / Volume、Clustered / GPU-driven / Streaming / RTは後続|公開宣言で組立・変更できる制作例、品質 / 時間 / Memory、失敗復帰、制約・許可した代替を残す。点ごとのHi-Z判定を階層探索の達成とせず、長時間・動画品質と全域完了は別に判定|
|DF Deferred制作lane|S1／S2を再利用し、S3の公開Raster／ImageとS4のSurface／LightingをDF0〜DF5で接続。G-bufferの構成、照明式、後段PassをゲームC#から変更できる。詳細は10節|エンジン内部を編集せず、Geometry→G-buffer→独自照明→HDR／Postを実GPUへ出し、Inspect・所有保存／別Runner復元・失敗保持まで一巡。品質／性能とLLM制作指標は別々に測る|
|T 他Target実行|既存offline Compileを維持。Windowsの制作改善と独立したTarget laneでloader / surface / 実Device query / lifecycle / 配布を追加|共通Scene / Computeの実GPU出力、Present、終了 / 再開 / 資源回収を対象機で確認。Quest monoとOpenXR / stereo、Apple Metal、SDK条件を別に判定|

2026-10-04の追加実装では、S0の限定Catalog/共通診断、S1の同期C#→Cook/Binding/Material・Compute/Color候補反映/current保存、S2のtyped Scene edit/Parameterを実GPUへ接続した。主要経路は[実装結果](rendering-authoring-workflow-progress.md)へ保存。その後の「次よろしく」で[S3の公開Normal / Roughness](render-surface-data-progress.md)を、同UV Depth / 実MRT / Color・View・Compute / 所有保存へ接続した。さらに「その順で実装よろしく」で[S4初回](material-lighting-environment-progress.md)のderivative TBN / Normal map、最大16 Directional・Point・Spot、HDR Cube / mip / 静的Diffuse・GGX IBLを実GPU・合成可能なLightingRadiance・現在Bindingの所有保存へ接続した。Windows両Runtime各88検査と関連制作API各128検査が成功し、別PID復元と正常資源回収を確認。S0の制作baseline/LLM pilot、S1のConsole制作UI・watcher、S2の一般変更モデル/IR Module/Undo/Redo、S3のMotion / 複数View / 一般Image、S4の新Light Shadow / 動的Probe / Bake provenance / 作者Tangentは残る。次の制作候補は公開AO / SSR、その後にMotion / 再投影 / TAAと体積Fog / GIの必要依存を選ぶ。各段階全部の完了やLLM成功率改善を宣言しない。

S1の値変更は既存`SetColorUniforms`とMaterial GPU更新から最小限つなぎ、S2で一貫した制作モデルへ広げる。S3以降のBackend機能追加は必要範囲で並行できるが、その制作・変更・診断をS1 / S2へ接続する。Godotを参考にした再利用Scene・Prefab / overrideはS2の所有・参照・変更契約を使うゲーム制作層の別工程とし、描画基盤の置換や照明全体の必須依存にしない。

同日の次の明示依頼で[S5初回の公開AO / SSR](screen-space-effects-progress.md)を追加。任意UVのDepth位置復元 / 元VP投影 / Texel中心 / Orthographic入射方向、current-frameのAO visibilityとSSR Radiance・hit / confidenceをColor / Compute / 所有保存へ接続した。固定Passを追加せず作者が公開式を合成する。次はMotion / jitter / 前frame Camera・Object / 再投影の公開契約を選び、TAAとAO / SSRの時間方向改善へ進む。Hi-Z / denoise / 複数View / 一般BSDFと画面外反射は別の依存であり、S3 / S4 / S5全体を完成扱いしない。

その後の継続「次よろしく」で[S3 / S5のMotion・数値History・TAA](temporal-rendering-progress.md)を追加した。[v1限定契約と制作例](../spec/temporal-rendering-v1.md)の現在可視点→前完了frameのUV / device Depth / validity、pixel jitter、前Camera / rigid object世代、数値Depth History、同じNearest donorのDepth検査とRGB近傍ClampによるTAA resolveを公開C#から構成する。Color / 数値Compute / Store / 合成順を作者が宣言し、専用の固定Pass列を変更させない。IR schema10 / Plan schema8、Inspect / Reset、候補失敗の旧warm保持、現在値・所有製品の保存とcold再開を同じ制作基盤へ接続した。Windows CoreCLR / NativeAOT各50検査と関連制作各128検査、Motion独立参照最大誤差1.7881393E-07 / TAA最大誤差0、別PID cold画像一致、新機能・関連・childの正常資源回収を確認。数値 / lifecycleの主要経路確認と動画品質の受入を分ける。

この初回は単一View・不透明rigid・Nearest donorの限定である。一般skin / deformer / 透明、同一深度で重なる別Surfaceの完全識別、reactive / velocity mask・exposure / variance、TAAU / TSR、Console / SDK / 他Target、動画品質・性能・LLM制作効果は未認証。前段落の「次はMotion / TAA」は実施時点の履歴として読む。次の制作候補は公開Motion / Historyを使うTemporal AO / SSRと、Hi-Z / refinement / denoiseを必要範囲で選ぶ。体積Fog / GIや方式変更の依存をこの限定TAAへ一律に従属させない。

継続「よろしく」では[S5の公開Temporal AO / SSR](temporal-screen-space-effects-progress.md)を追加した。[限定契約](../spec/temporal-screen-space-effects-v1.md)のexact Surface Identityを既存Motion bindingから読み、Depth / World Normal Guideと同じNearest donorで照合する。Float4 / Noneへuintのlow16 / high16を厳密整数として記録し、登録世代はMotion validityで検査する。作者はGuide / Identity / AOのNumericHistoryとSSR色Historyを合計4枠で宣言し、AO visibilityとSSRのRGB / Confidenceを別々に蓄積・合成する。現在3×3の有効AO / hit近傍へvisibility / RGBをClampし、Confidenceは別にblend、SSR current missでは旧反射を残さない。保存信号の合成も公開ApplyAmbientOcclusion / AddReflectionで構築でき、制作側のShader文字列を要求しない。新操作のみIR schema11、Plan8 / Motion-only schema10と既存ABIを維持し、同じ制作Job / 検査 / 保存・cold復元へ接続した。

Windows CoreCLR / NativeAOT各76検査と旧Motion / TAA各50検査、Motion / Decisionの独立参照とAO / SSR Resolve差0、旧warm失敗保持、値変更再Cook / native新規0、所有DPV3 397,363 bytesの別PID cold復元、各15 Rendererの正常資源回収を確認。Catalog v5は17契約 / 32,508 UTF-8 bytesで32KiBを維持した。制御静止信号のフレーム間差二乗比約0.04は限定fixtureの測定であり、一般的なノイズ除去・ghosting・動画品質や性能の達成値へ読み替えない。

これは現在可視Surfaceの再投影であり、SSRが当たった反射元のMotionを追跡しない。回転物体のWorld Normal比較は保守的に履歴を拒否し得る。効果設定・照明・roughness / 反射元が急変した時のResetは作者が宣言する。Hi-Z / refinement / 空間denoise、bilinear全donor / variance / exposure / reactive mask、動画品質・性能、Console / 他Targetは別の依存と受入で進める。前段落の「次はTemporal AO / SSR」は履歴として読む。TAAのdonor識別強化は、今回公開したIdentityを自動的にTAAへ適用したものではなく、別工程として選ぶ。

その後の継続では[S3 / S5の公開Hi-Z・SSR精密化・空間denoise](screen-space-quality-progress.md)を追加した。[限定契約と標準C#例](../spec/screen-space-quality-v1.md)に従い、作者が公開Float4 / None BufferとCompute Passから、device Depthのmin / max / anySurface / allSurfaceを構築する。元extentは各軸1〜512の固定寸法、縮約はceil(size / 2)、NPOTの端と元texelに対応するlevel座標を明示する。`SampleWhen` / `SampleDepthWhen`は実fetchを分岐内に置き、falseでは明示fallbackを返す。UV / LODの有限性はfalseでも検査し、他のupstream式は既存の実行・検査契約を保つ。新操作だけIR schema12を選び、旧IR / ABI / sourceを維持する。

`DepthIsMonotonic`は固定UVでdevice DepthからViewDepthへの正の傾きと、[0,1]でhomogeneous Wにpoleがないことを保守的に判定する。Hi-Z minimumを実DepthのNearest texel中心で復元し、rayのViewDepthと比較する。証明できない場合は通常Depth取得へ戻り、全背景セルまたは証明した手前の点だけをskipする。SSRは固定march中の最初の同texel負→非負bracketを保存し、march後に一回binary refinementを行う。有効で旧hitより手前の結果だけを採用し、独立した旧coarse hitをfallbackとして保持する。これは点ごとのcullであり、階層ray traversalではない。

空間filterは同じNearest donorのDepth / World Normal / exact ObjectIdを照合する3×3。AO visibilityを有効tapで正規化し、SSRは受理したmissも含むweight総和Wとconfidence総和CからRGBをconfidence付きで正規化、出力confidenceをC / Wとする。中心SSR missは0を保ち、色alphaは型付き合成時に保持する。空間filterと既存Temporal resolveを一つの構成へ統合した画質・性能の受入は別工程で、最大4 History・16 PassとHistory併用時の計画予算を維持する。実GPUの最終結果・保存 / 失敗復帰 / 回収の確認状況は[専用進捗](screen-space-quality-progress.md)で管理し、本書に成功数や完成認証を先取りしない。前段のHi-Z / refinement / denoise未実装・「次」は各時点の履歴として読む。

今回の依頼で[16ステップ容量削減と1080p実測](screen-capacity-and-1080p-progress.md)を追加した。O2と可逆DPV4保存で16 / 4の品質fixtureを367,967 Bへ収め、実AO16を含む新構成も412,875 Bへ保存した。作者が公開Render相対ResourceとBuffer予算を宣言し、schema9の所有保存・Target再構成を使う。Windows CoreCLR / NativeAOTの2秒warmup＋6秒測定は実1080p Present各84.02回 / 秒、通常画像転送0。長期60FPS、空間＋Temporal、一般Scene品質、Console / SDKの新構成統合は個別の次工程とする。先の固定extent・16 / 4保存超過・1080p未測定は初回時点の履歴である。

高度な機能の依存は一列に固定しない。

|制作能力|先に必要な基盤|
|---|---|
|画面AO / SSR|Depth、Normal / Roughness、Sampling、位置復元、画面外 / hit validity。Temporalの限定Motion / Surface Identity / Guideと4 History構成に、公開Hi-Z・安全な点cull・同texel refinement・3×3空間filterを追加。今回の確認状況は専用進捗。次は既存予算内の空間・時間統合、反射元追跡、動画評価と必要な資源を個別に選ぶ|
|一般Image / mip・階層探索|固定 / Render相対Float4 BufferによるHi-Zと明示予算を基点に、一般Imageのmip / subresource access・独立extent・寿命 / 同期を公開契約として選ぶ。階層ray traversalは別Algorithmとし、実fetch / bandwidth / GPU時間の比較で性能を判定|
|TAA / 時間方向拡大|rigid Motion、pixel jitter、前完了frame Camera / Object、数値Depth History / resetとNearest TAA resolveのv1を限定実装。一般変形・透明、donor / mask / exposureの拡張、TAAU / TSR、動画品質・時間予算の受入は別に進める|
|環境反射 / IBL・Scene由来の反射|Cube / mip / prefilter、照明単位、Material Roughness、環境更新の由来。Planar / 動的Probeには別View / Render targetとScene更新、Ray方式にはGeometry / AS更新・Capability・denoiseを必要部分から足す|
|焼き込み / Probe GI|Asset / Bake Job、Light / Geometry依存、Probe / Lightmap、更新無効化。DeferredやMotionを一律に必須化しない|
|体積Fog|3Dまたは専用格子資源、密度 / 散乱 / 透過、Light、Depth合成。時間方式ならHistory / 再投影|
|Deferred方式|[DF0〜DF5](#10-deferredを公開cから制作する追加lane)：Surface適合性、公開MRT／sampled Image／Raster、照明前の属性layout、独立HDR producer、画面側BRDF／Light／Cube／Shadow Binding、方式に依存しないView／画面データ、所有保存と制作診断。Clusteredや全Closureは初回必須にしない|
|Clustered / Visibility方式|Light list／overflow、必要なtyped Buffer／Image／layout／Raster、共通Materialの方式別loweringと制限診断。最小Deferredに一律従属させず、必要な能力ごとに進める|

現在のFloat4 Buffer / 固定8×8 Compute / 単一writerを将来の設計上限にせず、新能力は版付き契約として追加する。一般Image、atomic、任意layout / dispatch、async Queue、複数Geometryを一括実装する前提にはしない。

## 7. LLMフレンドリーであることの評価

現在のGPU数値検査は実行の正しさを支える。これとは別に、同じ制作課題を旧APIと改善APIで実行し、制作・修正が容易になったかを測る。**以下は評価計画であり、結果や達成値ではない。**

|課題群|初期pilotの課題|成功の判定|
|---|---|---|
|新規制作|Geometry / Materialを共有した小Scene、独自距離Fog、独立数値Compute→Copy→色消費|エンジン内部を編集せず、指定した見た目・数値結果を公開C#で実GPUへ出す|
|値 / 構造変更|Material / Uniform / Transform変更、独自Pass追加・接続変更|要求した箇所が変わり、共有参照 / 保存値が正しい。値変更の不要なCook、構造変更の暗黙削除がない|
|故障修正|型 / 色空間 / owner / Bindingの誤りから修正、未対応Target / Capabilityの判定|診断から原因を特定して有効な候補へ修正。未対応要求は具体的に拒否し、旧版を保持する|
|保存と再開|成功構成の保存、authoring製品参照なしの別Runner復元|課題が要求する状態・宣言・出力を復元。Historyはcold契約を守り、warm画像同値を条件に混ぜない|

pilotは各群から少数を選び、記録方法と検証器を確認する。少数一回の成功を統計的な優位や本試験の受入と扱わない。正式比較では未公開課題、別Scene、別の誤接続配置、複数試行を使う。API例にholdoutの解答を埋めない。

比較では条件ごとのSource / API版、提供文書・例と、共通のTask / Scene / Camera / 入力、検証器hash、Agent / model / prompt / tool版、時間 / token予算、Target / Runtime / Deviceを固定して記録する。試行ごとに新しいContextを使い、他条件の解答や会話を持ち越さない。条件の実施順を交替または無作為化し、Cache / warmupの条件も合わせて記録する。API条件だけを比較したい場合は、両条件の情報量と診断粒度を合わせる。基盤全体の改善を比較する場合は、増えた情報も変更として明示する。

|指標|定義と記録|
|---|---|
|成功率|要求を満たした試行数 / 全試行数。失敗・timeout・中断も分母に含め、制作 / 修正 / 未対応判定を分ける|
|修正回数|最初の候補から完了までのedit→Compile / Preview→判定のcycle数。初回成功と原因特定までのcycleも記録|
|操作数|制作・検索・Inspect・候補反映・保存等の意味上の操作数。低水準tool call数と手動Binding / Cook工程は補助記録|
|完成時間|全wall time、Agent作業、Compile / Cook待ち、GPU / Preview待ち、人手介入を分ける。成功試行だけの平均で失敗を隠さない|
|介入 / コスト|人手の回数・時間、token、依存再Cook数、Cache hit、変更時allocation / 資源再作成など必要な範囲|

成功の必須条件は、課題の契約、課題が要求する実GPU結果または具体的拒否と旧版保持の確認、要求した保存 / 復元、資源安全性である。未対応判定だけの課題に未実装GPU出力を要求しない。検証器・承認baseline・エンジン内部を評価Agentが変更して通すことを成功に数えない。画質・性能の既存予算は維持する。

S0で現在値と実施可能な課題を確定し、比較回数・目標改善幅・時間上限を実装比較の前に固定する。記法案は同じ意味の小課題で比較し、成功率を落とさず修正回数 / 操作数 / 完成時間が改善するかを判断する。コード行数やThree.jsに似た名前の数は合格基準にしない。

## 8. 元の計画・UE対応表への接続

|本計画|既存の主な依存 / 領域|
|---|---|
|S0 / 探索・診断|P2 W12〜20、P6 W75、UE D0 / D10 / D12、A15 / A18|
|S1 制作工程|P6 W65 / W66 / W69 / W73 / W75、D1 / D3 / D4 / D10、A03 / A04 / A05 / A07 / A14|
|S2 変更とScene再利用|P6 W70 / W72 / W73、D5 / D10、A02 / A03 / A04 / A16|
|S3 / S4 / S5|P6描画とP7 Resource / Compute / MLの共有依存、D1〜D9、UE R項目の方式別依存|
|DF0〜DF5 Deferred制作|S1／S2の制作・変更・保存、S3のRaster／Image／View、S4のMaterial／Lighting。UE D1／D2／D3／D4／D5／D6／D7／D8／D10とR01／R02／R03／R05／R06。P6 W65／W66／W74／W75を基点とする追加工程で、原104週内の全方式完成を約束しない|
|T Target実行|既存Target計画とD11、R35 / R36、E16。Windows先行と実機棚卸し後回しの合意を継承|
|制作評価|原W12の基準とP8 W92へ接続。D12 / A18。正式評価を待たずpilotの結果を次の設計判断に利用|

UEロードマップM0の契約確定とM1の実用入口は限定実装が進んでいる。色調整DSLの最初の縦切りを再実装せず、M1の残務をS1 / S2による制作の一巡として具体化する。M2以降は、その入口から機能を組み立て、変更し、確認できることを機能結果と合わせて評価する。原計画の未達ゲートを、この追加計画で自動的に達成済みへ変えない。

## 9. 次の実装範囲と確認の量

初回の第一候補だったS0の必要範囲とS1の最小統合は、[限定実装](rendering-authoring-workflow-progress.md)でScene・Surface・Compute/Copy/Colorの一巡へ接続した。S3の[Normal / Roughness](render-surface-data-progress.md)、S4の[Normal map・複数Light・静的IBL](material-lighting-environment-progress.md)、S5初回の[公開AO / SSR](screen-space-effects-progress.md)、[rigid Motion / jitter / 前Camera・Object / 数値History / TAA](temporal-rendering-progress.md)、[公開Surface再投影と別AO / SSR蓄積](temporal-screen-space-effects-progress.md)も制作Job / 探索 / 診断 / 保存へ接続し、関連主要経路を確認した。今回追加した[公開Hi-Z・SSR精密化・空間denoise](screen-space-quality-progress.md)の実GPU最終結果は専用進捗に従う。次の優先候補は、現在の4 History / 16 Passと所有保存予算内での空間・時間統合、またはそれに必要な一般Image / mip / 独立extentである。階層ray traversalの性能、反射元追跡、Scene由来の反射 / Volume、TAAのdonor / mask / exposureと動画品質は、目的・資源・Camera / Light / Geometry依存を満たす範囲で個別に選ぶ。全候補を次回一括実施する保証ではない。制作pilotとS2修正は成功率等を測る別の課題として残し、画面データを固定エフェクト専用の入口にしない。

新能力の実装前には公開境界、対象Runtime、保存版、Revision / 失敗 / History、Cook依存、計測条件を限定仕様へ固定する。文書の将来工程だけを着手許可に読み替えず、ユーザーの実行範囲に従う。

通常開発は[検証方針](../AGENTS.md#検証の範囲と完了判断)に従う。変更した制作の一巡、対応するRuntime / SDK、関係する失敗保持・保存 / 再開・回収を確認する。静的Catalog / 文書だけの修正は整合確認でよい。無関係な全回帰・fresh clone・全Target・多重アーカイブを毎回追加しない。pilot評価も設計判断に必要な少数から始める。

完了後は実装済み / 主要経路確認済み / 正式受入済み、測定した改善 / 未測定、残る契約を分けて更新する。具体的な重大不具合がなければ次の制作能力へ進み、全体受入はリリース・保存点・正式評価の段階でまとめる。

## 10. Deferredを公開C#から制作する追加lane

2026-10-05追加。**目標は、LLMがゲーム側の標準C#でG-bufferの出力・照明式・Pass接続を組み立て、結果を調べて修正できること。** エンジン拡張を行うAgentがBackend能力を追加する工程と、制作Agentがその公開契約だけで表現を作る工程を分ける。現在は後者に必要な公開境界が不足しており、`Deferred()`という固定テンプレートだけでは目標を満たさない。

### 10.1 コードに照合した不足

下表はDF追加計画時点の作業ツリーの読み取り結果。追加実装の現在地は10.6節で区別する。過去のForward／画面効果のGPU確認をDeferredの実行証拠へ転用しない。

|境界|再利用できる実装|Deferred制作に不足するもの|
|---|---|---|
|Geometryと方式選択|[RenderTargetComposition](../src/Engine.Rendering.Vulkan/RenderTargetComposition.cs)のScene／View／要求／Device／Profileと所有宣言|producerは単一Forward、geometry選択も`forward-v1`のみ。照明を実行しないGeometry Passと、作者が宣言したattachmentへ出すRaster実行、Forward固定のCompile／Recompileの一般化|
|MRTとG-buffer|[MaterialScreenData](../src/Engine.Rendering/MaterialScreenData.cs)のColor／uint ObjectId／必要時Normal・Roughness、既存Vulkan MRT／Depth|BaseColor／Metallic／Emission等の照明前属性、任意の名前付き出力・形式・packing・意味・背景validityを宣言する契約。既存の照明済みColorとNormal・Roughnessだけでは元のSurfaceを復元できない|
|Materialの意味|[ShaderMaterialSurface](../src/Engine.Rendering/ShaderContracts.cs)の5属性と任意LightingRadiance、型付きIR／Uniform／Texture／Normal map|Surface属性評価と照明評価の分離、G-bufferへの表現可能範囲の検査。任意LightingRadianceを捨てたり、任意Materialを同じBRDFへ置換したりしない|
|照明とResource|[MaterialLighting](../src/Engine.Rendering/MaterialLightingShader.cs)の明示Surface／位置／視線からのGGX、最大16 Light、Cube IBL、名前付きDirectional Shadow|[ShaderCompiler](../src/Engine.Rendering/ShaderCompiler.cs)と[RenderShaderAuthoring](../src/Engine.Rendering.Vulkan/RenderShaderAuthoring.cs)はLight／Cube／ShadowをOpaque Fragment Surfaceへ限定。画面側の型付きBinding、Compute用ABI／descriptor／Reflection／同期が必要。Stage拒否だけの解除では足りない|
|照明の出力|[制作Job](../src/Engine.Rendering.Vulkan/RenderAuthoringJob.cs)のMaterial／Color／数値Compute、線形色→Post／Present|Color Passは入力RenderColorが必要で、SceneColorはForward HDR抽出由来。**G-bufferだけを読む照明Passから線形HDR色を生成する入口**を追加し、ダミーのForward照明を実行させない|
|資源と同期|[一般Pass](../spec/general-render-passes-v1.md)のFloat4数値Buffer／固定8×8 Compute／Copy／single writer／実barrier、既存sampled Depth画像|作者所有のrender-relative 2D attachment／sampled Image、typed texel read、Raster→Computeのaccess／layout／寿命。現在のGraphが持つ検査と、作者が実行可能なResource種別を区別する|
|画面効果とView|位置復元、Normal／Roughness、rigid Motion／exact Identity、AO／SSR／History|読者が固定Forward資源IDへ結び付く部分を、同じGeometry／View／frameの明示handleへ接続する。G-bufferのguideを使えるか、既存固定経路に依存するかを検査|
|制作支援と保存|制作Job、候補失敗時の旧warm保持、所有DPV、Catalog／Source／Node／ConnectionPath／Revision診断、Console GPU表示|layout／Geometry・照明製品／全Binding／方式・現在値の所有closure。G-buffer channelから元Surface Node／実GPU出力を追跡するInspect、容量内のCapture、局所Catalogと独自構成の保存／復元|

### 10.2 初回の公開契約

初回はWindows／単一View／不透明rigid Geometry／sample count 1／単一Queueとし、現在のGeometry・頂点契約を再利用する。照明は共通metallic-roughness GGXを基点に、最大16 Lightから始める。Normal mapとFragment専用derivativeはGeometry段階で評価し、最終World Normalを保存する。ComputeでTBN／derivativeを再現したことにしない。

G-buffer layoutは版とstable IDを持ち、各fieldの型・意味・保存先attachment／channel・encode／decode・精度・clearを宣言する。基準構成はLinear BaseColor、Metallic、World Normal、Roughness、Linear Emission、exact ObjectId、sampled device Depthとcoverage／validity。単一照明モデルの初回に可変長Closureや必須Material IDを導入しない。モデル追加時はmodel tag／必要属性／表現予算を別契約にする。World Positionは同じViewとDepthから復元し、jitter・座標系・背景判定を共有する。

RGBへBaseColor、AへMetallicを詰める場合も、RGBだけが色でAは数値というfield単位の意味を保つ。Roughnessは作者値を保存し、照明評価時の既存floorとは分ける。EmissionのHDR範囲、Normalの正規化／座標空間、Depthの方向／範囲／背景clear、露出・pre-exposureを適用する地点を共有契約へ含める。照明前属性へToneやsRGB変換を掛けない。

現行Shader値型に汎用UIntはない。初回ObjectIdはuint attachmentへの既存専用出力と、既存exact Identityのlow16／high16操作を再利用し、新しいproducer／layoutの位置・型・read Bindingへ接続する。IDを一つのfloatやRGBへ丸めず、整数attachmentのReflectionと読み取り契約を検査する。汎用整数値／演算の追加は別の型・IR契約として扱い、初回の必須条件にしない。

最初の2D Imageはrender-relative extent、mip0／layer0、同一sample countの限定から公開する。既存RGBA32F／uint ID／Depthを基準にするが、必要なformat／usageの組合せを実Deviceで個別queryする。Shader出力location／scalar種別／componentとattachment形式、depth test／write／compare、cull、clear／load／store、色空間・meaning、所有権、producerとreaderの世代を検査する。新しいRasterやG-bufferの固定列をSample内部へ埋め込まない。

Light／Cube／Shadowは画面側Shaderから明示handleでBindingし、Scene／View／producerとの一致を検査する。BRDFは明示Surface／位置／視線を取る型付き関数として再利用し、作者は直接光・IBL・独自照明項・Emissionを接続できる。既存の固定8×8 Computeと単一writerでも初回照明は構成できるため、任意dispatch／atomic／async Queueを先に必須化しない。

**既存Material全ての自動Deferred変換は約束しない。** 視線等へ依存するSurface属性はGeometryで評価した値を保存する。任意LightingRadiance、Fragment専用Native関数、追加Closure等について、Geometry側評価・照明側評価・保存すべき値と再構築できる意味を宣言する。表現不能なら原因Node／Stage／不足fieldを返して候補を拒否する。旧legacy照明の省略時挙動も明示recipeへ写し、意味を黙って変えない。作者による照明Passへの移設、prelit格納やForward併用は明示方針として設計し、初回に無許可のfallbackを提供しない。

### 10.3 実装順と完了条件

DF番号は本追加laneの段階であり、UE対応表のD番号、暦週、実装済みModule名ではない。各段階に必要な探索・保存・診断を伴わせ、最終段階まで制作入口を後回しにしない。

下表のS3／S4依存は既存能力と今回必要な追加部分を指し、各段階全体やCascade／GI等の完成待ちを意味しない。

|段階|実装するもの・依存|主要な完了条件|
|---|---|---|
|DF0 Surface／layout適合性|Surface／照明の評価境界、版付きG-buffer field・layout、encode／decode、必須属性／対応モデル／Stage／recipe。S1／S2と既存Surface IR|対応Surfaceの属性式・Normal map・現在値を保ち、lightingの暗黙削除を検出。異なるNode・layout・Stageの失敗から具体的に修正できる。公開名と診断schemaを限定仕様へ固定|
|DF1 公開Raster／MRT／Image producer|Scene／View／共通Geometry／Material→複数attachment。typed Image／Depth、出力Reflection、Raster state、実Device形式query、資源・総容量・access／barrier。DF0とS3|ゲームC#だけで照明前G-bufferを実GPUへ出力。作者がchannel配置を変更できる。uint／float取り違え、format不足、extent／view／owner不一致、feedback／未初期化readを拒否。各fieldを独立参照・Inspectで確認|
|DF2 公開画面照明／独立HDR producer|G-bufferのtyped decode→Surface再構築／View位置→共通BRDF・Light／Cube／Shadow／独自式→Linear HDR。新ABI／Cook／descriptor／同期。DF1とS4|Forward色や固定照明Passを要求せず照明結果を作る。対応LightだけのShadow、IBL／Emissionの合成、背景validityを確認。Light値更新はlayout変更がなければ不要な再Cookをしない。任意の照明項を作者Passで追加できる|
|DF3 実行計画／既存効果へ接続|Forward固定producer／選択／Recompileを方式別計画へ一般化。G-buffer View／guide→AO／SSR／Motion／History、HDR→Tone／Bloom／AA／UI／Present。DF2|同じ対応Scene／Surfaceで方式を明示選択。独自Pass・資源を保持し、必須不足と不許可代替を拒否。Depth／Normal／Identity／Motionの同じView・frameとResetを確認。初回に既存Forward照明との二重実行を要求しない|
|DF4 制作Job／所有保存／Console|新layout・Geometry／lighting製品・Light／Cube／Shadow・現在値・方式のowned closure、Cache依存／ABI、局所Catalog、候補交換、Console／SDK Capture／Inspect。DF1以降へ段階的に接続|元Cook参照なし別Runner復元、失敗候補の旧Plan／warm History／Revision保持、Resize／Reload／Runner再起動後の再接続・資源回収。宣言field→Material Node→Shader製品→実attachment→lighting→GPU時間を追える|
|DF5 制作課題／品質／1080p計測|最小Deferred、packing変更、独自照明追加、誤接続修正、保存再開の公開例と少数pilot。固定Scene／Cameraと独立参照、GPU時間／容量・実Presentを計測。DF3／DF4|対応範囲のForward対照と独立BRDF／field参照が事前許容差内。通常画像転送0、実1080p Present・Pass時間・GPU資源回収を確認。LLM成功率／修正回数／操作数／完成時間を別途記録。速度向上や安定60FPSは実測で判断|

DF1は照明を除いたG-buffer producer、DF2はその読者、DF3／DF4は通常制作の一巡として小さく受け入れる。DF4の保存・診断の設計はDF0から行い、実装は追加される各Resource／Passに追随する。必要な主要経路が通れば次へ進み、毎段階で全旧機能・全Targetの正式受入を繰り返さない。

### 10.4 制作・診断・予算の受入

最小公開例は「共通Scene／Surface→作者指定G-buffer→作者指定lighting→独自Color Pass→既存Post／Present」をC#だけで完結させる。便利なDeferredテンプレートと、同じ出力を公開Raster／Resource／Shaderから組む例を並べる。以後の照明項やpacking変更に、エンジン固定Pass列・Shader文字列・Sample分岐の編集を要求しない。

LLMのpilotには、新規構築、Normal／Roughnessのpacking変更、Direct＋IBL＋Emissionへの独自項追加、整数IDを色として読む／別Viewを結ぶ／未対応LightingRadianceを移す故障修正、保存・再開を含める。成功・失敗・timeoutを含めて7節の指標を使い、評価Agentが検証器やbaselineを書き換える成功は数えない。黒画面はfieldのclear／coverage／数値範囲／lighting入力と接続経路から調べられるようにする。

Catalog v9の全体はLF込み32,608 bytesで32KiBに近いため、Deferredの詳細を全件返信へ詰め込まない。既存の局所取得を使い、layout／field／Pass／Capabilityを選択取得する版付き情報へ整理する。未対応はAPI名を推測させず、Stage／期待型／形式／要求能力／対象ID／原因Node／修正入口を返す。Captureは必要なattachment／channel／ROIだけを容量内で取得し、通常表示へ全G-buffer readbackを加えない。

Image／G-buffer／HDR／History／既存Bufferを分けてbyte数と寿命を記録し、全体のGPU memory予算も持つ。例えばRGBA32F×3＋uint ID＋4byte Depthという参考layoutは56 bytes／pixel、1920×1080で約110.7MiBの論理量になる。これは提案layoutの算術値で、native allocation／tile圧縮／帯域の実測や採用決定ではない。既存64MiB等の数値Buffer予算を総VRAM予算と見なしたり、silentに上限を広げたりしない。形式圧縮やtransient aliasの効果は別計測とする。

所有保存の512KiB、製品・wireの既存予算は維持し、新Shader／layout／bindingを含むpayloadを早期に見積もる。超過時は依存共有・可逆encodingや作者の明示構成変更を選び、Pass／属性の暗黙削除をしない。保存するのは宣言・製品・現在値であり、G-buffer pixelsをSimulation checkpointへ追加しない。別Rendererでは再描画し、GPU Historyは既存cold契約を守る。

Plan／Material Package／owned保存／ABIの新契約は版を明示し、既存schemaの読込を維持する。旧Runtimeが未知のDeferred kind／layout／ABIを受理してForwardへ化けることはなく、具体的に拒否する。GPU時間・実allocation・性能counterで得た帯域と、論理byteから見積もった転送量は別の観測として記録する。

### 10.5 初回後の発展と他工程との関係

初回後は、compact format／Normal encodingと精度、total memory・bandwidth削減、Tiled／Clustered Light listとoverflow、明示Hybrid Forward／透明、MSAA resolve、複数View／XR、skin／deformer、追加Closure／Decal／layerを、それぞれ必要な公開契約と実測へ接続する。これらを最小Deferredの完成条件へ一括で入れない。低機能／mobile向けForwardは維持し、WindowsのDeferred成功をQuest等の実機受入に読み替えない。

Cascade ShadowはDF2から再利用する照明資源の拡張であり、DF0／DF1の必須先行ではない。Lightmap／静的Probe GIやVolumeへDeferredを一律に要求しない。一般Raster／Image／typed照明を共有能力として足すことで、Deferred以外の方式へも接続できる設計を保つ。

### 10.6 DF0／限定DF1の実装現在地

2026-10-05の「ロードマップに加えたら、出来るところまで実装せよ」により、[公開Surface Raster／G-buffer v1](../spec/deferred-gbuffer-v1.md)を追加した。[実行結果と残務](deferred-gbuffer-progress.md)を参照する。これはDF0とDF1の実用的な最初の範囲であり、DF1全体やDeferred描画全体の完成ではない。

共通SurfaceからBaseColor／Metallic／World Normal／作者Roughness／Emission／Coverageを、作者指定の名前とchannel配置のRGBA32F attachmentへ出す。別uint IDとsampled Depth、実Device形式query、所有Package／layout、実Vulkan Raster／shader-read barrier、GPU-only Draw、保持画像のROI read、値変更と旧Forward共存を接続した。Surface内の任意LightingRadiance／Light／Cube／Shadowを具体拒否し、照明を黙って削除しない。

C#制作例、`shader gbuffer build`／`inspect`、field→Surface Node／Source・製品の局所診断、所有Package／Material Binding／Textureからの別PID再描画を用意した。Catalog v9の全件返信と旧DPV／ColorPlanは変更していない。GPU pixelsやScene／Simulation Snapshotを新Packageへ保存しない。

**この時点の次工程はDF1読者側とDF2の縦切りだった（10.7で初回実装を追加）。** attachmentを読む型付きGPU Binding、描いたView／frameに一致する位置復元、Color／Compute用Light／Cube／Shadow ABI、Forward色なしの独立HDR出力を揃える。まず公開C#でG-buffer→独自Lighting→HDRが実GPUに出ることを確認し、その後DF3のPost／PresentとDF4の制作Job・owned全構成／Consoleへ接続する。任意Raster state／format、compact packing精度、1080p性能、LLM制作pilotは別の残務として維持する。

### 10.7 DF1読者側／DF2の実装現在地

継続依頼で[独立HDR照明](deferred-lighting-progress.md)を追加した。`RenderGBufferLightingBuilder`とIR14／専用Compute ABIから、同pixel Surface／Depth／exact Identity、保存CameraによるWorld Position・Surface→Eye方向、共通BRDF／最大16 Light／Cube IBL／1Directional Shadowを接続する。`Build`は作者の式をそのまま実行し、`BuildRadiance`は明示recipeでEmissionを一度加える。背景ではGraphを呼ばずblack／alpha1。作者指定packingをdecodeし、独自Native式も公開契約から実GPUへ出せる。

Windows両Runtime各141検査・CLI各5ケース、独立参照／別packing同値／現在値変更／失敗保持／所有製品・Light／Cube bindingの別PID再描画／正常GPU回収を確認した。通常Draw画像転送0、Uniform／Light変更の再Cook・native新規0。これは単Viewの限定producer／reader経路であり、旧ColorPlanをDeferredへ変更したものではない。固定Renderer製品・fixture Sceneを使う別PID検査をDPV全構成closureへ数えない。

**次はDF3の独立HDR→作者Color Pass／既存Post／UI／Presentと、DF4の制作Job・owned保存を接続する。** 初回は照明前Geometryと独立照明を選択できる通常制作経路を作り、Forward照明を二重に実行しない。引き続きG-buffer guideをAO／SSR／Motion／Historyへ明示接続し、同じView／frame／Resetを検査する。失敗候補の旧warm・Revision保持、全製品／現在Bindingの所有保存・別Runner再描画、Console／SDK・Resize／Reloadの再接続を段階的に確認する。

任意Raster／形式、compact packing／bandwidth、Clustered／Hybrid／透明／MSAA／複数View、1080p実Present・性能、他Target、制作pilotと正式受入は別残務。S4のCascade／GI／Volume等の計画も保持し、今回のlimited DF2を全機能の完成へ読み替えない。

### 10.8 DF3／DF4初回の実装現在地

継続依頼で[公開Deferred Pipeline v1](../spec/deferred-pipeline-v1.md)を追加した。`RenderAuthoringComposer.Deferred`は共通Surfaceと登録済みMaterialのG-buffer製品、作者のlighting製品・現在Bindingを自動Cookして、公開`RenderTargetCompositionBuilder.Deferred`と同じ実行計画へ接続する。作者が選ぶchannel配置・lighting式・Color Pass／数値Compute／Copy／Color・数値Historyを保ち、`WindowsDeferred`／`deferred-surface-v1`の明示選択からBloom／Tone／FXAA／UI／出力へ進む。旧Forward Color／legacy Shadow／HDR extractを二重実行しない。

ColorPlan10／Composition v3、所有DPV5（logical PayloadVersion4）を追加し、旧schema／ABI／DPV1〜4読込を維持した。Geometry／Lighting／fixed UI・effects製品、layout、現在Light／Cube／ShadowとMaterial／Post／Lighting値、独自Pass／History宣言を閉じた保存へ含める。元Cook参照・Compilerなしで別PID再描画でき、GPU Historyはcoldから再蓄積する。Scene／Camera／SimulationとGPU pixelsは保存対象を分ける。Uniform／Light値変更の不要な再Cook・native新規を避け、static資源・構造変更は候補交換、失敗時は旧Renderer／Revision／warm Historyを保持する。

Dedicated MemoryBudgetは既定64MiB／最大256MiBでG-buffer＋HDR＋own Light／Cube／Shadow等の論理量を合算し、Postの既存予算と分ける。通常HDRはPost rootへaliasし、readback／CPU転送／HDR copyを追加しない。`InspectDeferredGeometry`／`InspectDeferredLighting`、field→Node、実Pass／Resource名、必要時ROIを公開し、owned全構成は`render pipeline inspect-deferred`で局所探索できる。Catalog v9の32KiB全件返信を無理に膨らませない。

**今回確認したのはDF3／DF4の最初の縦切りである。** Windows CoreCLR／NativeAOT各68検査、実1920×1080 Present各12回（共有probe各40検査）、owned CLI各2ケース、通常画像readback／CPU転送0を確認した。標準DPV5は44,274 bytes、named Material／Cube構成は84,217 bytes。正常観測fixtureのRenderer Created／Destroyedは各1,908／1,908、Present producer各153／153・consumer各25／25、別PID restore各141／141でlive／allocation0。constructorの容量拒否でteardown観測がnullの経路はこの回収集計へ含めず、静的cleanup確認と分ける。原本・失敗run・検査範囲は[専用進捗](deferred-pipeline-progress.md)を参照する。

実行はG-buffer／lighting／Postの3serial submissionで、GPU timestamp／ExecutedBarrier記録はPost部分だけ。producerも含む全Deferred GPU時間、帯域、1080p性能・長時間の安定60FPSを測定済みとしない。Depth／World Normal・Roughness／exact Identity／Motion・View guide読者は初回具体拒否する。Color／数値Historyの使用は許可するが、G-buffer guide付きAO／SSR／Temporalの接続を完了したものではない。

**次は明示G-buffer guide→既存AO／SSR／Motion等と、Consoleへの接続。** 同じproducerのView／frame／Camera、exact ID／登録世代、前完了frame、cut／Resetを公開Resource契約へ揃え、旧Forward attachmentへ暗黙接続しない。まず現有のAO／SSR／Temporalをゲーム側C#だけで追加できる例とInspectを用意し、その後Console／SDKの候補反映・保存／Capture／Resize／Reload／Runner再起動と正常回収を確認する。compact packing／general Image・Raster／Clustered／Hybrid／透明／MSAA／複数View・XR、他Target、DF5の品質・性能・LLM制作pilot、正式保存点は残る。Cascade／GI／Volume等の既存計画も維持する。

### 10.9 同G-buffer guideからの画面効果・時間方向の接続

[実装記録](deferred-guides-progress.md)と[契約・C#例](../spec/deferred-pipeline-v1.md)を追加した。`RenderDeferredOutputs`の公開Depth／Normal／Roughness／Motion、共通`IRenderScreenOutputs`と`ScreenSpaceEffectsComposition.Source`により、既存の画面効果を同じ制作順序で構築できる。Camera／Scene／所有者と前完了frameを明示し、旧Forwardのattachmentへ黙って接続しない。

任意channel配置は型付きCurrentPixel readerの数値Guide製品で復号し、GPU buffer→imageで既存Normal／Roughness ABIへ渡す。照明のLinearColor規約を数値dataへ適用せず、照明側には引き続き非負RGB／alpha1を要求する。正規Guide recipeのIRとlayoutを検査し、作者の照明結果からSurfaceを偽装しない。Composerの自動Cookとoptional owned GuideのDPV5、現在値の保存・別PID cold復元、失敗候補の旧warm保持へ接続した。旧GuideなしColor-only保存と公開宣言の読込も維持する。

今回の主制作構成はHi-Z3→AO16／SSR16・4→空間filter→4 History→合成→Toneの17ステップ。診断は同Sceneの別小構成へ分け、上限を増やしたり独自Passを黙って落としたりしない。Windows CoreCLR／NativeAOT各128検査、独立Motion／空間／Temporal参照、任意packing同画素、owned497,973bytes／497,927bytesの全bytes一致と別PID復元、実1080p Present各12回・通常画像転送0、正常GPU／NT資源回収を確認した。Catalog v10／Plan10の18項目は32KiB以内。

Guideは32bytes／pixel＋496bytesを専用論理予算へ含める。Guide付きは4serial submissionで、GPU timestamp／barrier記録はPostとGuide copyのみ。1080p producerのpeak native allocationは約1.06GBであり、Dedicated MemoryBudgetや全VRAM使用量と区別する。容量削減・全Deferred性能・品質・長期安定60FPSは未測定。**次はConsole／SDK／必要時Capture／Resize／Reload／Runner再接続。** その他Target・方式・DF5／LLM制作pilotの残務は10.8と上位ロードマップを維持する。

### 10.10 Console／SDK・Reloadと同G-buffer診断

[実装記録](development-deferred-pipeline-progress.md)と[統合契約・C#例](../spec/development-deferred-pipeline-v1.md)を追加した。制作Jobのowned DPV5を既存render-pipeline Asset候補として接続し、ゲームSnapshotのScene／Camera／Material／rigid MotionIdentityからGeometry→作者照明→公開画面効果→Postを実行する。Sample専用のDeferred効果分岐は追加しない。

完全Captureは実G-bufferのDepth／exact IDと最終Colorを読む。History／Motion付きの同じ保持frameへはcopy-onlyで同期し、Geometry／Lighting／Guide／Post／Historyを再advanceしない。旧ShadowDepth planeはlegacy producer不在を示すhost clear-oneであり、作者独立Shadow Mapへ暗黙代替しない。Consoleで実producer／製品hash／layout／View／Revision／native imageを確認でき、旧Material情報と実G-buffer製品を区別する。

WindowsのSample CoreCLR／NativeAOT／SDK v2 CoreCLR各51検査、統合script137検査が成功。現在値・完全Snapshotを所有保存し、2別PIDのcold診断、同じcold蓄積順の表示、Asset Reload／exact Runner再起動、候補拒否時の旧状態・GPU接続保持を確認した。各14実Presentは1080p13回とconsumer1280×720の1回で、producer1920×1080は固定する。通常画像readback／CPU転送0、要求時1080p画像は別artifact、正常producer33／consumer12 Renderer・NT資源の回収を確認した。

**次はDeferred全体のGPU時間・容量の計測と改善。** 4serial submissionと約1.06GBのproducer peakを実測対象にし、Postだけのtimestampを全Deferred時間として扱わない。実Geometryの描画数はdeferred.geometry.drawCallsを参照する。一般動画品質／反射元追跡／skin／deformer／透明／MSAA／複数View、独立Shadow MapのConsole選択・ROI、producerの任意Resize、GPU pixels checkpoint、SDK NativeAOT／他Target、LLM制作pilot／DF5・正式保存点は別の残務として維持する。Cascade／GI／Volume・Clustered／Hybridの長期計画を取り消さない。

### 10.11 全Deferred GPU時間と契約を保つ容量改善

[実装・実測](deferred-performance-and-memory-progress.md)と[計測・容量契約](../spec/deferred-performance-and-memory-v1.md)を追加した。10.10の次工程を実施し、Geometry／Lighting／Guideと全Postを実Pass・SourceDrawRevision・完了Submission・raw Queryへ結び付ける。各submissionのcompletion区間合計と、CPU／Fenceのgapも含むGeometry開始→Post完了spanは別の値で保存する。optional Shadow計測hookは実装したが、今回の代表構成はShadowなし。

未実行ForwardのColor／Depth／IDとlegacy Shadowを1×1のdescriptor互換画像へ縮小し、診断readbackを要求時拡張、mode5のpackedを1uint/pixelにした。作者の実G-buffer／独立照明Shadow／全公開Tensor／8本のHistory bufferを維持する。Windows CoreCLRの通常native資源割当は1,008.61→900.56MiB、108.056MiB（10.713%）減。GPU区間平均は11.095→10.978ms、削減後のPostは10.630msで全GPU区間の96.83%を占める。2秒warmup＋6秒の実1080p PresentはCore60.200／Native60.028回/秒、通常画像転送0。短時間の平均は長期安定60FPSの認証とは分ける。

Direct両Runtime各202検査で16中間Tensor／4 History／Color・Depth・ID・互換Shadowの全bytes一致、Console3測定のraw Query・実Presentと正常GPU／NT回収を確認した。Core同製品before/afterの1080p画像は全bytes一致。Console跨Runtimeの21pixel最大channel差1は既存許容内で、微小差の原因は未特定として記録する。全中間値の保持と253.125MiBの8 Historyが容量の主因として残る。

次の性能・容量改善は、計測結果から次の順で検討する。

1. SSR／AO／空間filterのShaderとbandwidthを実Pass単位で見直す。解像度・march数・品質を暗黙変更せず、同じ公開宣言・診断で比較する。
2. typed numeric GuideのBuffer→sampled image copyを減らせる公開Image／Resource producer契約を設計する。専用内部分岐やSample限定処理で迂回しない。
3. Scalar／少channel／形式指定、明示retained／transient寿命を公開型・Capability・Inspect・保存・診断へ揃え、作者が容量と取得可否を選べるようにする。現在の全Tensor取得契約を壊す隠れたaliasは導入しない。

一般動画品質とLLM制作pilot／DF5、長期安定60、Cascade／GI／Volume、Clustered／Hybrid、他Targetと正式保存点は、それぞれの既存依存に従う別工程として維持する。この時点で後続だったCascade／GI／Volumeの初回能力は次節で追加した。

### 10.12 Cascade → Volume Fog → Scene反射Probe／GI

2026-10-05の継続指示に従い、[実装・主要経路・再現入口](graphics-cascade-fog-probe-progress.md)を追加した。現行のWindows Vulkan／single View／opaque rigidを基礎に、この順で公開能力を進める。

|順|今回の公開制作能力|後続との境界|
|---|---|---|
|1 Cascade|1灯の1〜4独立Depth、Camera距離split／対称blend、Perspective／Orthographic Fit／texel snap、Forward／Deferredのtyped visibility、所有保存・Map別Inspect／GPU時間hook|Camera移動・投影変更は明示再fitと候補交換。per-frame無再確保更新・Point／Spot／接触影・一般品質は後続|
|2 Volume Fog|標準C#でray・Height／Box／任意密度・散乱式を宣言し、8／16 stepの透過／散乱Recordを公開Compute Bufferへ出す。Scene Depth clip→Color合成、Parameter変更・owned復元|初回は影なしsingle scattering。froxel／時間蓄積／多重散乱／light shaft、既存最大17 Pass＋History構成へ追加する容量拡張は後続|
|3 Scene反射Probe／GI|既存6面HDR CaptureからGGX全mipをBakeし、Forward／Deferredの1〜2 local donor、距離fade／overlap／outside、任意AABB projection、specular／diffuse／directの明示合成|静的・shadow-free capture。visibility／一般parallax品質／動的更新／多bounce／Lightmap、独立Probe provenance保存は後続|

API探索は`render-authoring-v12`／20契約。全体32KiB・個別8KiBの既存容量を維持し、FogのRecord／Lightの制約／再Fit／Probeの明示再Bakeを取得できる。効果の固定列やSample専用分岐を足さず、同じShader／Pass／Resource／所有Packageから構成する。

次は公開契約を保って組み合わせの実用性を高める。まず実測する同一SceneでCascade＋Fog＋反射／AO／SSRの候補を作り、必要Pass／Buffer／Context容量とGPU区間を見積もる。現行17 Pass＋Historyを超える構成は明示拒否を維持し、事前仕様と容量・保存・診断の上限を揃えた次Profileとして拡張する。その上で影付きFogの公開Light／Shadow sampling、Shadowを含むProbe capture、投影の値更新・camera移動、Probe provenanceの単独保存と再Bake工程を順に補う。

動的／多bounce GI・一般反射品質は、可視性／scene acceleration／image資源・履歴／Capability／出所Inspectを先に公開する。一般Sceneの品質比較、DF5のLLM制作pilot、長期安定60と他Targetはそれぞれ独立の完了判断を保つ。

### 10.13 最新Cascade構成の全計測と再利用

[追加実測・残課題](deferred-performance-and-memory-progress.md)と[再利用契約v2](../spec/deferred-memory-reuse-v2.md)に従い、同じowned DPV5の3 Cascade（64／96／128角）、Hi-Z／AO／SSR／空間filter／4 History／Toneを測定した。Fog／Probeはこの主構成へ加えていない。Geometry・各Shadow・Lighting・GuideのSource6区間と全21 Postを実Pass ID／raw Query／revision／submissionへ対応付け、map別・Shadow合計・各Pass分布・全spanを保存する。

非zero Historyを16byte seedからGPU内で展開し、Geometry／Lighting／Guide／Shadowの要求時stagingをRenderer所有poolへ共有した。8 History／公開GPU出力をaliasせず、Fence後に独立CPU配列へexportする。1080p warm Reset upload66,355,200→16bytes、診断保持量3MiB、未使用UI73,712bytesの削減を区別する。Direct保持Captureの再描画も修正し、各Runtimeの変更前後全raw値・非advance・失敗候補保持を各314検査で確認した。

3 Console測定1,045frameと正常GPU／共有handle回収を確認。通常の全GPU区間平均はCore10.786ms／Native10.674ms、Core Post10.412ms（96.53%）。SSR raw2.194ms、AO raw1.114ms、AO spatial1.108ms、SSR spatial0.802ms、Guide copy0.635msが次の比較対象となる。実PresentCore54.280／Native56.763回/秒で、通常速度の改善・安定60は確認していない。

総合集計のRuntime間完全hash一致はfailedを保持する。1080pは158pixel・最大channel差29があり、限定cold1frameではCPU逆行列とAO系floatにも微小差があった。これは各Runtime内の容量変更前後一致とは別の残課題であり、許容値変更や品質低下で解消扱いにしない。

次の優先順は、まずRuntime間の座標・逆行列と画像差の原因を限定して修正し、次に同じ品質でSSR／AO／空間filterと外側CPU／RPC／Present時間を短縮する。その後、公開Image producer、Scalar／少channel・数値形式、明示retained／transient寿命をCapability・保存・Inspect・必要時取得へ揃える。作者が容量を選べる基盤の上でCascade＋Fog＋Probeの組み合わせを進め、現行上限は明示拒否を保って次Profileを設計する。長期安定60、一般品質、DF5のLLM制作評価、他Target・正式保存点は別の完了判断を維持する。

### 10.14 座標一致・同品質Sampling・Image・環境の組み合わせ

「では、これらの作業に取り掛かってください」で、10.13の4項目に着手した。[実装と主要結果](render-resources-and-environment-progress.md)、[資源契約](../spec/render-image-resources-v1.md)を参照する。Viewの固定順数値計算、同品質float4 Buffer読取、R32／RG32／RGBA32の公開Image producer、保持／一時寿命、Plan11／Catalog v13と明示Extended Profileを追加した。

新Color-only closureのDPV6は完全な製品を可逆圧縮し、wire512KiB／展開8MiBの既存compressed予算を維持する。旧DPV2と旧Standard上限は変えない。Sessionの候補検査は一時／Image出力を内部で全値確認し、現在値保存はpacking Shaderも所有する。任意Passを削らず、所有／型／format／容量違反を具体的に返す。

同SceneのCascade3／static specular・diffuse Probe／AO16／SSR16＋4／空間filter／4 History／Fog8／Toneは15 authored＋Tone Passと4 Store。公開C#のJobから構成し、所有保存・cold復元・1080p実Presentへ接続する。初回Fogは影なし、Probe Captureはshadow-free静的のまま。Extendedは明示選択し、旧Profileの容量拒否を維持する。

数値・主要経路の結果と、一般品質／速度を分ける。SamplingのCore比較は全値一致とGPU平均の小幅減を確認したが、表示速度改善と安定60は未確認。FrameTransientは契約まででnative aliasは未実装。次は安全な実メモリ再利用・少channel演算／Guide copy削減とCPU／通信／Present連携、続いて影付きFog／Shadow Capture・Projection値更新・Probe provenance保存を進める。DF5／LLM制作pilotと他Targetの受入は維持する。

### 10.15 一時Bufferの実メモリ共有と計測経路

「のこっている残務にとりかかってください」で、[非重複native slotと全finite保持](../spec/render-transient-reuse-v1.md)、[profile writerと試験pipe待ち](../spec/gpu-profile-output-v2.md)を実装した。[主要結果](render-transient-and-profile-progress.md)を参照する。Retained取得とHistoryを維持し、明示FrameTransientだけを3 Graphの寿命で共有する。既存owned fallback・保存／Target再Compileを維持し、作者の論理予算と512KiB／4MiBを変えない。

公開AO／SSR recipeは`IntermediateLifetime`で選べる。両Runtimeの同品質3frameと全123跨Runtime hashが一致し、1080p実割当約31.64MiBを削減した。検査のGPU scan費用でGPU平均は増え、短時間平均約65 Present／秒でも安定60は未認証。profile部品は準備後allocation0、全receiptとFlushを維持する。productionが既に使う非同期pipeと試験pollingを区別する。

次は少channel演算ABI／Guide copy削減と通常Consoleのmetadata／逐次Fence連携を計測する。描画機能は一般Computeの型付きShadow samplingを公開して、影付きFog、Shadowを含むProbe Capture、Projection値更新、Probe provenanceの保存・再Bakeへ進む。新ImageのConsole／Reload統合、長期安定60、一般品質・LLM制作pilot／DF5、他Target・正式保存点は未完として維持する。

### 10.16 少チャネル演算・Guide直読と一般Shadow

「残る優先科目にとりかかってください」で[Buffer形式／Guide直読](../spec/render-packed-buffers-and-guide-v1.md)と[一般ShaderのShadow／影付きFog](../spec/render-generic-shadow-fog-v1.md)へ進んだ。[実装・主要結果・再現](render-packed-guide-shadow-progress.md)を参照する。作者がR32／RG32／RGBA32の実容量を指定でき、取得・Sampling・全finite検査・Cook／Reflection・予算・保存・Inspectを同じ公開契約へ揃える。既定RGBA32、旧製品、AO／Hi-Zの必要成分は維持する。

公開recipeの`GuideStorage=Buffer`はDeferredと同frameのGuideを直接読み、Image読者がない場合だけ専用Imageとcopyを外す。cold／warm／移動の全保持値と最終画像の一致、実1080p割当の約33.75MiB削減を確認した。全GPU平均は減ったが、実Presentの分布改善や長期安定60の認定とは分ける。独自数値recipeの約63.28MiB削減を同じDeferredの差へ合算しない。

一般ShadowはColor／数値Computeへ型付きVisibilityを公開し、既存PCF／Cascade、Scene／宣言hash／producer、全Mapの同期と所有保存を接続する。Fog専用の内部分岐を足さず、作者のmedium callbackで散乱radianceへ掛ける。DeferredはLightingの同じMapを再利用する。IR17／Plan13／Catalog v15と旧Material製品を区別し、既存ProfileとDPV／wire上限を維持する。

次はShadow付きProbe Capture、Projectionの値更新／camera移動、Probe provenanceの単独保存・再Bake。通常Consoleのframe metadata確保・逐次Fence連携、新ResourceのConsole／SDK・Reload、長期安定60、一般品質とLLM制作pilot／DF5、他Target・正式保存点は引き続き個別の受入に残す。

### 10.17 宣言Shadowを含む静的Probe Capture

「つぎよろ」で[Shadow付きCapture契約](../spec/shadow-probe-capture-v1.md)を実装した。[主要結果・再現](shadow-probe-capture-progress.md)を参照する。公開CaptureOptionsの明示opt-inから、既存typed Shadow producerを使う6面HDR→Diffuse／GGX生成→公開Forward／Deferred照明へ接続する。Probe専用の固定Lighting分岐は追加しない。

所有Frameの`WithDirectionalShadowSelectionCamera`で、Raster Viewと宣言Shadowの選択Viewを分ける。通常のCascade照合・既定の拒否・旧影なしhashを維持し、現在Binding・CastShadow・実宣言／選択のprovenanceを検査する。Map／slice外のlitは既存規則であり、全方向のcoverageは作者の宣言で決まる。

Windows両Runtime各173検査、親31＋別PID2 Rendererの正常回収、限定Capture24 raw＋復元Color2ファイルのRuntime間全bytes一致を確認した。既存保存・wire・Catalog予算を維持する。静的Captureの主要数値確認と、一般GI品質・動的更新・長期性能・LLM制作評価は分ける。

次はProjection値更新／Camera移動、その後Probe provenanceの単独保存・再Bake。通常Consoleのmetadata／逐次Fence、新ResourceのConsole／SDK・Reload、1080p／長期安定60、一般品質／DF5、他Target・正式保存点は個別の受入を維持する。

### 10.18 Shadow Projectionの現在値とCamera移動

「Shadow Projectionの値更新とカメラ移動への対応」で[公開現在値契約](../spec/shadow-projection-values-v1.md)を実装した。[主要結果・再現](shadow-projection-values-progress.md)を参照する。標準C#から同じMap構成のVP／split／bias／PCF／blend／選択Cameraを作り、作者がCamera変更→再Fit→Frame Binding更新→expected Revision付きsetterを構成する。追従方式やHistory resetを暗黙固定しない。

Material、Deferred lighting、一般Color／Compute／Fogのmetadataと所有保存を、元製品のまま受理した現在値へ閉じる。失敗時は旧値／出力／warm Historyを保持し、成功時は旧pixelsを新値として取得させない。元所有handleとexact現在hashを区別し、独立producerのtarget別Mapは保持する。Map数／size／ID／Light direction変更は候補交換へ進める。

Windows CoreCLR／NativeAOT各219検査、各21 Renderer（別PID4含む）の正常回収、移動・回転Cameraの独立Depth／Fog／Color／Material参照、4構成owned cold／別PID復元を確認した。更新時のCook／native Created／allocationとMap・Shader handleは変化せず、通常画像転送0。限定20 rawファイルは両Runtime全bytes一致。Catalog v17／21契約、旧保存／wire／Profile予算を維持する。

次はProbe provenanceの単独保存と再Bake recipe。Console／SDKの新操作／Preview実統合、1080p更新性能／長期安定60、一般Shadow／GI品質、通常metadata／逐次Fence、新Resource Reload、LLM制作pilot／DF5、他Target・全旧回帰／CI／正式保存点はそれぞれ別の受入として維持する。
