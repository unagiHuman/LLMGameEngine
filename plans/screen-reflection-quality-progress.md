# SSR hit・反射先filter・Temporalの改善

2026-10-06の後続は[roughness対応GGX filterの進捗](screen-reflection-ggx-progress.md)。以下のGGX未実装／二重Trace等は当初の結果として読み、原本を維持する。

反射先検査の後続最適化は[共有hitの最新進捗](screen-reflection-source-performance-progress.md)。以下の二重Trace・時間は変更前の履歴で、外れ値も保持して読む。

2026-10-06。ユーザーの「hit精度とfilter／Temporalの改善」に対応。[公開C#・CLI契約](../spec/screen-reflection-quality-v1.md)。Windows CoreCLRの代表GPU確認を完了した。既存RoomとProbeを使い、2 Probeの完全保存容量は対象にしない。

## 実装

- `ScreenSpaceReflectionProjected.Trace`で投影UV等間隔追跡、異なるtexel間のbracket精密化、midのDepth再取得と最終hit再検査を追加。旧`TraceRefined`は変更しない。
- `ReflectionSignalFilter.Reflection`はreceiverのID／Depth／Normalと反射先exact ObjectIdが同じtapだけをconfidence付き3×3平均へ使う。current missを埋めない。
- `ReflectionHistoryValidation.SourceRecord/RequireSource`はreceiver再投影に反射先IDと現在sourceの登録／Motion有効性を追加。current missは即fallback、sourceの新登録は旧Historyを拒否する。
- `ScreenReflectionAuthoring.Build`は公開Shader／Color／Compute／Resource／HistoryからRaw→Filtered→Resolvedを作り、中間handle、実Pass、typed Parameterを返す。入射RGBの段階でfilter／Temporalを行い、作者のColor合成でreceiver応答を一度掛けてProbe反射と交換する。

Scene、Material、Deferred、独自合成Passはゲーム側C#で構築する。固定Sample分岐、旧Pipeline列やShader ABIの変更は不要。Buffer guide／Projected32／refine4／source-aware filter／History0.8を代表構成とした。既存4 History・DPV512KiB・Catalog32KiB上限を維持する。

## 実Sceneの比較

同じ9instanceのRoom、reflection-only metal床、256×144、保存済み単一Probeで比較した。SPBのSource最新性は本工程で再証明していない。4出力は同じ完了frameから読み、比較専用の既存Extended Profileを明示する。旧SSRは16step／4refine、新追跡は32／4なので方式単独・同GPU予算の比較ではない。

|Camera|旧SSR hit画素|新追跡 hit画素|旧合成の参照MAE|新追跡|filter|Temporal|
|---|---:|---:|---:|---:|---:|---:|
|0、8frame jitter後|3,036|7,646|0.194381|0.126604|0.126599|0.127242|
|1、Camera cut直後|3,352|5,128|0.002185|0.001921|0.001924|0.001924|

参照はGPU Depthから再構築した床位置と独立triangle first-hit、既知emission×既存白metal応答。固定疎ROIは28query／25実hit、visible24／offscreen1／hidden0。新追跡は正しいsource21、visible miss3、wrong source／physical missへのfalse hitはこのROIで0。全画素、薄面、隠れ面を証明する結果ではない。TemporalはCamera0の瞬時色誤差を少し増やしており、全品質の一律改善とはしない。

8frame Halton jitterの7遷移で、同じreceiverと反射先IDがある1,650〜1,698点／遷移をnearest再投影した。RGB×confidenceの変化をsample数で重み付けした値は、旧0.028825、新追跡0.001306、source-aware filter0.001178、Temporal0.000679。Temporalはfilter比約42.35%低下したが、1遷移は悪化する。これはこのSceneの限定jitter指標で、任意のカメラ移動・反射点Motion・動画知覚品質の認証ではない。

Camera小移動、source Object9の同uint IDでの再登録、Camera cutも確認した。再登録の1,555 hit画素はcurrent signalを使い、filterとの差0。cutでは全Historyが1frameに戻りfilter／resolved全値一致。通常制作のinstance登録は保持し、descriptionの再作成を登録変更と混同しない。

## 主要確認と費用

原本は `artifacts/screen-reflection-quality/gpu-core-v4/report.json`、`summary.json`、`quality.dpv`、比較PNG。Buildは `build-core-v4.log`、0警告／0エラー。26確認passed。owned coldの最終RGBA一致、現在History weight変更のCook／native確保増加0、不正値の旧Revision／画像保持、通常Drawの画像readback／mapped bytes0を確認した。観測3 Rendererの合計Created=Destroyed=768、live0／allocation0。DPV495,196bytes、Catalog v30／21契約／実CLI出力32,761bytes。

通常Drawは2warm＋8測定、全段階wall平均6.3383ms。native peak20,590,880bytes。8 jitter CaptureのPost GPU平均2.77153msはreadbackを含み、Deferred Geometry／Lightingを除外する。全GPU時間、実Present、1080pや60FPSの測定として使わない。

Postの平均は新raw追跡0.33882ms、hit-source1.77613ms、filter0.13965ms、Temporal0.04864ms。source検査は別PassでTraceをもう一度実行し、hit UVのMotionも調べる。この費用が支配的であり、旧構成より高速になったとはしない。比較専用の旧SSRと4合成も同時実行するため、通常recipeだけの費用とは分ける。

mode PNGは実GPU HDR中間出力のCPU Tone preview、`gpu-final-c0/c1.png`は実GPU最終Capture。[比較表示](../artifacts/screen-reflection-quality/gpu-core-v4/comparison.html)から2Cameraの差を確認できる。

## 保持した問題と次

core-v1 Buildの`ForwardPassTiming.Pass`参照誤りを`PassId`へ修正。core-v2のStandard比較Graph容量拒否は上限を変更せず、比較に既存Extendedを明示して解消した。core-v3は主要確認passedだが、毎frame新Builderの登録IDが変わってTemporalが働かず、receiver-only filterは異なる反射先を混ぜてjitter値を増やした。原本を保持し、core-v4でpersistent fixtureとsource-aware公開filterへ修正した。基準を緩めて成功扱いしていない。

次はTraceのhit情報共有とsource登録検査の費用削減を先に検討し、薄面／画面端／Depth不連続の代表品質、roughness依存のGGX screen filter、反射点Motion・lighting変更検査へ進む。現在も縞、current missの穴、Probeのにじみが残る。current missをHistoryで埋めて残像を増やす対策は既定にしない。

一般材質のbase／direct／diffuse／specular分離、Consoleの新合成操作、1080p全GPU性能、全Scene品質、NativeAOT／他Target・LLM制作評価・全旧回帰／CI／正式保存点は別工程。主要確認が通ったため、本工程で無関係なmatrixを広げない。
