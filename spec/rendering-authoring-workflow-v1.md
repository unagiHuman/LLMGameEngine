# 標準C#描画制作APIと開発Cook — v1限定契約

2026-10-04、ユーザーの「設計に従って既存APIを見直しLLM用に修正」に対応する実装前契約。[再優先計画](../plans/llm-rendering-authoring-roadmap.md)のS0 / S1とS2の必要範囲。型名と実装・結果は後続の[進捗](../plans/rendering-authoring-workflow-progress.md)へ記録する。長期設計全体の完成とは区別する。

## 対象

- ゲーム側標準C#からSceneの登録・変更、Shader式・値・Sampling、公開Forward / Color / Compute / Copyを構築する。
- Sceneのownerと登録世代を持つ型付き参照、成功編集だけ進むRevision、無効編集の旧状態保持を追加する。既存string IDとowned Frame隔離は維持する。
- Shader宣言に型付きUniform値とSampling接続を持たせ、低水準辞書の作成、IRファイルの保存、CLI Cook、Package loadを制作入口が処理する。式は既存`ShaderGraphBuilder`、生成Planは既存公開Graphの契約へ到達する。
- 開発Cookは明示したプロジェクトroot / 出力先 / 固定Compilerで行う。C#の任意メソッド本体のGPU変換、NativeAOTへの動的アセンブリ生成を要求しない。
- 制作Jobの静的検査・Cook失敗とGPU候補失敗を共通の機械可読診断へ接続する。GPU候補交換は既存`PipelineDevelopmentSession`を利用し、失敗時旧warm版を維持する。
- API Catalogと局所例をCLIから取得できるようにし、実装のschema / ABI / capabilityと探索情報を合わせる。宣言Compileと実Device / Runtime確認を区別する。

## 値、所有、変更

Uniform handleは名前・型だけでなく所有宣言と結び付ける。同名・同型の別Graphを拒否する。値は有限float、型とcomponent数は既存ABIどおり。返却配列・辞書で内部の現在値を変更できない。

SamplingはTexture / Color / 数値Buffer / Depth / Historyの既存handleを使い、名前辞書は制作宣言から生成する。producer / owner / usage / 色空間の検査は既存Builderへ委譲し、無視や自動代替を加えない。Materialの数値Buffer直接Binding、一般RW Image、任意layout / dispatch / atomicは対象外。

Sceneの共有材質変更は参照するInstanceへ反映し、過去Frameは変更しない。使用中参照の削除、別owner、削除・再登録前のhandleは具体的に拒否する。transactionが失敗したとき、部分変更やRevision増加を残さない。Simulation / Build identityはcallerの既存契約から受け取る。

値だけのShader変更はIR / Shader意味を変えず再Cook不要とする。構造変更は新しい所有宣言と候補へ進む。値変更後の保存は現在値を含むExportを使い、制作時の古いPlanを保存しない。候補検査と通常表示を分け、通常描画に画像readbackを加えない。

## Cook、候補、保存

Cook前の依存keyは版・IR・生成Source・Compiler ID / SHA・ABI・Shader Target / Profileを含む。Uniform値、Sampling実資源、extentはABI不変ならCook依存へ加えない。既存Packageの製品CacheKeyは別に保持する。

Cacheは有限件数・容量とし、hitでもowned Packageの由来・Source・Reflection・SPIR-Vを再検査する。成功した製品だけ登録し、失敗や中断を成功として再利用しない。Compiler起動は引数配列を使い、ログとSource Mapを診断へ対応付ける。

制作Jobは新しいBuilderで構築し、期待RevisionをCook前と反映時に検査する。static / Cook / GPU失敗は旧表示・Plan・Stateを保持し、候補資源を回収する。成功候補のHistoryは現行cold開始を維持する。GPU History pixels checkpointは追加しない。

保存は既存DPV2 / DPV3のowned Shader / Texture / Plan / fixed製品を使い、512KiB payload、1MiB Asset、4MiB wire等の予算を維持する。別Renderer / Runner復元・ShippingはCooker、authoring folder、LLMを要求しない。保存Packageから元C#の編集ソースを完全復元する契約ではない。

## 検査する主要経路

Sceneの共有材質変更・削除・世代/owner・transaction失敗保持・Frame隔離、typed Uniform / Samplingの所有・型・値、探索情報の整合をCPUで確認する。

Windows CoreCLR / NativeAOTで、公開C#のCompute / Copy / Colorまたは距離Fogを実GPUへ出し、既存低水準経路と出力比較、値だけの変更で再Cook0、失敗候補の旧warm保持、現在値の所有保存・authoring参照なし復元、GPU回収を確認する。通常表示時画像readback0は直接Draw経路で確認する。影響する既存CLI Cook / Inspectも確認する。

LLM制作成功率の改善は、この機能検査だけでは認証しない。制作例と機械可読Catalogを整え、再優先計画の同じ課題でのpilotへ接続する。Opaque Surface Materialの限定自動Cookも追加したが、全旧回帰 / 全Target / 長期60FPS / 正式保存点 / 全Material closure自動Cook / watcher / async制作Jobは今回の一括条件にしない。

実装結果と現在の型名・例は[進捗](../plans/rendering-authoring-workflow-progress.md)を参照。Scene CPU編集とGPU候補交換は別の境界。`SetParameters`は値の型/有限性と同一IR/Resourceを検査し、任意式の出力領域をGPU再評価しない。領域を変える編集は候補`TryApply`を使う。legacy PostはSettingsが値を供給するためtyped Builderで拒否し、旧Cookを保持する。
