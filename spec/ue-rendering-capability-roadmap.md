# UE相当機能へ向かう能力ロードマップ

2026-10-05の「Shadow Projectionの値更新とカメラ移動への対応」で[R08の現在値更新](../plans/shadow-projection-values-progress.md)を追加した。公開C#の再Fit／同じMap構成の値setterからMaterial／Deferred／一般Color・Compute・Fogと所有保存へ接続する。Cook／native再確保なし、失敗時旧warm保持、受理済み値と完了DrawをInspectで区別。両Runtime各219検査・正常回収と限定20 raw一致を確認した。次はProbe provenance単独保存・再Bake。一般Shadow品質／1080p更新性能／長期60は別で、以下のProjection候補交換のみ・値更新未実装は各時点の履歴として読む。

2026-10-05の「つぎよろ」で[Shadow付き静的Probe Capture](../plans/shadow-probe-capture-progress.md)を追加した。R08のtyped producerを公開opt-inで6面HDRへ含め、R10／R13の静的Diffuse／GGXとForward／Deferredの公開照明へ接続する。独立Selection Camera、出所／stale、旧既定・保存予算を維持。両Runtime各173検査と正常回収、限定26ファイルのRuntime間全bytes一致を確認した。有限Mapのcoverage・一般GI品質・動的更新は別であり、次はProjection値更新／Camera移動→Probe provenance単独保存・再Bake。以下のShadow付きCapture未実装は各時点の履歴として読む。

2026-10-05の優先科目対応で[少チャネルBuffer・Guide直読・一般Shadow](../plans/render-packed-guide-shadow-progress.md)を追加した。D3／D6の公開数値形式・同frame Guide直読と、R08／R18の一般Color／Compute Shadow sampling・影付きsingle scatteringを公開C#から構成する。旧RGBA32／Material／品質・保存上限を維持し、独自recipe約63.28MiB、Deferred約33.75MiBの実割当削減を別々に確認。両Runtimeの主要経路・保存／失敗保持・正常回収と、Runtime間の限定全bytes一致を確認した。長期安定60と一般品質は未認証。次はShadow付きProbe Capture→Projection値更新→Probe provenance保存・再Bake、Console metadata／逐次Fenceと新Resource統合。以下の少channel／Guide copy／影付きFog未実装は各時点の履歴として読む。

2026-10-05の残務対応で[一時Bufferの実メモリ共有と計測軽量化](../plans/render-transient-and-profile-progress.md)を追加した。D3／D6の実行基盤として、作者が明示する非重複FrameTransientだけをnative slotへ接続し、全finite検査・保持診断・所有保存を維持する。公開AO／SSRの同品質構成で実1080p割当を約31.64MiB削減。opt-in全profileと試験pipe待ちも軽量化した。短時間平均約65 Present／秒と長期安定60を区別する。影付きFog／Shadow Probe Capture、少channel演算／Guide copy削減、動的GIは後続に残る。以下のnative alias未実装は直前工程の履歴として読む。

2026-10-05の次工程で[座標一致・同品質Sampling・公開Imageと環境統合](../plans/render-resources-and-environment-progress.md)へ着手した。D1／D3／D6／D10の基盤として固定順View計算、few-channel float Image、保持／一時寿命、明示Extended Profile、Plan11／Catalog v13／lossless Color DPV6を追加。R08／R18／R13／R10と既存AO／SSR／4 Historyを公開C#で組み合わせる。実装・限定確認と長期安定60／一般品質を区別し、transient native alias、影付きFog／Shadow Probe Capture、動的GIは後続に保つ。

2026-10-05の継続指示で[Cascade → Volume Fog → Scene反射Probe／GI](../plans/graphics-cascade-fog-probe-progress.md)を追加した。R08の1〜4 Map、R18の有限single scattering、R13のScene由来GGX反射とAABB近似、R10のDeferred静的Diffuseを公開C#から構成する。実装・主要経路確認と、各領域全体の品質／動的機能完成を分ける。旧「次Cascade／Volume／specular Probe未実装」は各時点の履歴として読む。

2026-10-05の「Deferred全体のGPU時間計測とメモリ削減」で[R06の全段階計測・容量改善](../plans/deferred-performance-and-memory-progress.md)を追加した。公開Shader／Pass／全Tensor／4 Historyを維持して通常native資源割当108.056MiB削減、Geometry／Lighting／Guide＋PostのGPU時間と区間合計／全spanを記録する。[契約](deferred-performance-and-memory-v1.md)の同製品比較と1080p Console表示・通常画像転送0・正常回収を確認。一般動画品質・長期安定60・Clustered／Hybrid・他Target・LLM制作pilot／DF5の受入は別工程であり、R06全方式の完成としない。

2026-10-05の「Console／Reload統合 よろしく」で[公開DeferredのConsole／SDK接続](../plans/development-deferred-pipeline-progress.md)を追加。R06／D10の限定前進として、owned DPV5／Plan10、実G-bufferの完全診断・製品出所、保持History／Motion非advance、cold復元、Asset Reload／同一codeのRunner再起動とGPU共有再接続、consumer Resizeを確認した。[統合契約・C#例](development-deferred-pipeline-v1.md)を参照。Sample両Runtime／SDK v2 CoreCLR各51検査、各実Present14回・通常画像転送0と正常回収。固定producer1080pの接続確認であり、任意render extent／変更code Reload、全Deferred性能・一般品質・長期60FPS・DF5の制作評価は別確認。下記のConsole未接続・「次Console」は各時点の履歴として読む。

2026-10-05の継続「よろしく」で[同G-buffer guide→AO／SSR／Temporal](../plans/deferred-guides-progress.md)を限定接続した。R06とD6の前進として、Depth／World Normal／作者Roughness／exact Identity／rigid Motion・View、任意packingのowned Guideから既存公開Hi-Z／AO／SSR／空間filter／4 Historyを構成する。標準C#のJob／Graph・現在値DPV5／別PID cold復元・失敗候補保持へ接続し、Windows両Runtime各128検査、実1920×1080 Present各12回・通常CPU画像転送0と正常観測資源回収を確認。[契約と制作例](deferred-pipeline-v1.md)を参照する。数値・保存・提示の主要経路確認であり、4serial submission全体のGPU時間、一般動画品質／安定60FPS／DF5のLLM制作成功率の受入ではない。次はConsole／SDK・Reload／Runner再接続。以下の「明示guide後続」は初回実装時点の履歴として読む。

2026-10-05の継続で[DF3／DF4初回の公開Deferred Pipeline](../plans/deferred-pipeline-progress.md)へ接続。R06の限定構成は公開Job／Graph、作者HDR→独自Color／既存Post／UI／1920×1080実Present、現在Bindingと製品のowned DPV5・別PID再描画まで進んだ。[契約とC#例](deferred-pipeline-v1.md)を参照。Windows CoreCLR／NativeAOT各68検査、実1080p Present各12回・通常画像転送0、owned CLI各2ケースと正常観測資源の回収を確認した。詳細は専用進捗に記録し、R06全方式やDF5の品質／LLM制作・性能受入とは区別する。3serial submissionのGPU timestamp／barrier記録はPostだけ。次は明示guide→AO／SSR／Motion等とConsole。SDK／Resize／Reload、他Target／安定60等は未確認。以下のPost／Job未接続記述は各時点の履歴として読む。

2026-10-05の継続で[公開DF2独立HDR照明](../plans/deferred-lighting-progress.md)を追加。作者のtyped ComputeがG-bufferからDirect／Cube IBL／1Directional Shadow／独自式を合成する。Windows両Runtimeの主要経路・製品の別PID再描画・正常回収を確認した。R06はG-buffer＋照明の限定基盤まで進み、Post／Present／制作Job／全構成保存・Consoleが次工程。下記のDF2未実装は各時点の履歴として読む。

2026-10-05の実装依頼により、[Deferred DF0／限定DF1](../plans/deferred-gbuffer-progress.md)の共通Surface／可変packing／実Vulkan G-buffer producer／CLI・所有製品を追加。Windows両Runtimeの主要経路を確認した。[契約](deferred-gbuffer-v1.md)に示す最初の範囲であり、独立画面照明・Post／Present・制作Job／ConsoleまでのDeferred全体やR01等の全機能完成ではない。DF1読者側＋DF2を次の共通基盤とする。

作成・公式資料確認: 2026-10-03（日本時間）。設計提案 v1.18 / 制作設計・優先順の更新: 2026-10-05。比較UE版と外部資料の確認日は今回変更しない。

2026-10-05に[Deferred制作lane DF0〜DF5](../plans/llm-rendering-authoring-roadmap.md#10-deferredを公開cから制作する追加lane)を追加。現行公開APIを読み取り、Surface／照明の分離、公開Raster／MRT／Image、独立HDR出力、画面側Light／Cube／Shadow Binding、所有保存・診断の不足を実装順へ分解した。R01／R02／R03／R05／R06等の追加計画であり、Deferredの実装・実GPU確認ではない。

今回の追加は[公開Directional Shadow](../plans/directional-shadow-progress.md)。1灯の名前付きDepth producer・型付きVisibility・Light別Direct・Nearest／3×3 PCFを実Graphと所有保存へ接続した。次は[独立projection／Depth ResourceからのCascade](shadow-resource-extension-plan.md)。AO／SSR統合、静的Probe GIと同様に公開Shader／Pass／Resourceで組み立てる。Lightmap・動的GI、画面外反射・Volume、大規模化・RT、一般品質／長期性能・他Targetは後続。

長期目標は、UEの全機能に相当する制作・実行能力を、LLMが扱いやすいC#エンジンと開発環境で実現すること。描画の小さな効果一覧へ目標を縮めず、素材作成、ワールド制作、ゲーム実行、診断、共同制作、配布まで追跡する。描画開発の構成は[LLM向け描画開発環境の設計](llm-rendering-development-architecture.md)を参照する。

これは将来の設計目標と不足項目を保存する文書であり、全機能の実装済み宣言、文書だけを根拠にした全工程の着手指示、104週以内の達成保証ではない。[原104週計画](../plans/CSharp_LLM_First_Engine_Weekly_Plan_104w.md)は改変せず、この上位目標との差を追加Backlogとして扱う。初回作成は文書だけだった。その後の明示依頼による実装は各進捗と下の現在地へ反映する。

## 比較基準と「同等」の意味

比較基準はUE 5.8。確認時点のEpic公式[What's New](https://dev.epicgames.com/documentation/en-us/unreal-engine/whats-new)が「Unreal Engine 5.8 Documentation」と5.8 Release Notesを掲載している。以下の公式URLは更新されるため、将来の正式な能力カタログには参照版・確認日・機能のStable/Beta/Experimental区分も保存する。

本書は主要領域を横断する初期マップであり、UEの全API・全公式Plugin・全設定を網羅し終えた一覧ではない。「UE全機能相当」の完了判断には、後述する版を固定した詳細カタログと抜けの監査が必要になる。UE側の新規機能を追う場合は比較版を更新し、追加項目・廃止項目を記録する。比較版を無断で動かして完成条件を変えない。

|観点|目指す内容|区別して管理する内容|
|---|---|---|
|機能同等|同じ制作課題を解決し、要求された画像・動作・品質・性能を対象機で達成できる|同名のPassや空のAPIがあるだけでは達成しない|
|制作同等|作成→編集→プレビュー→診断→保存→配布を利用者が完遂できる|C#ソース中心の操作とUEのGUIは同じ見た目である必要はないが、解決できる課題を落とさない|
|LLM向け能力|型・単位・資源・依存・出所を機械可読にし、CLI/MCPから限定変更と検証ができる|GUIを隠しているだけではLLM向け設計の完成としない|
|実装方式|C#がCPU側を所有し、型付きShader表現・RenderGraph・GPU Shaderで構成する|Lumen/Nanite等と同じ内部実装であることは機能同等の条件とは分ける|
|UE互換|API、Asset、Project、Plugin、通信形式ごとに独立した互換要求と試験を定める|機能同等からUObject/Blueprint/.uasset/.uproject互換を推論しない。互換目標の採用範囲は未決|
|利用権・外部サービス|配布可能な実装・Asset・モデル・SDKとその由来を管理する|UE/Fab/第三者Pluginの存在から、このエンジンでの再配布権や接続済みを推論しない|

標準機能、公式Plugin、外部SDK/サービス、第三者拡張はカタログ上で区分する。後回し・権利確認待ち・機種未確認は未達として保持し、目標から消さない。対象機でUE自身が使い分ける描画方式も比較条件へ含める。[Mobile Rendering Features](https://dev.epicgames.com/documentation/unreal-engine/mobile-rendering-features-in-unreal-engine)

## 現在地

2026-10-04の継続で[公開Hi-Z・SSR精密化・空間denoise](screen-space-quality-v1.md)を追加。S3 / S5、R12 / R14とD1 / D2 / D3 / D6 / D10の限定前進として、固定1〜512 extentのFloat4 / None Bufferを公開Computeでmin / max / anySurface / allSurfaceへ縮約し、NPOTを元texelのlevel対応で扱う。IR schema12の条件付きSamplingは実fetchを分岐内に置き、falseで明示fallbackを返す。固定UVのDepth単調性queryは正slopeとno-poleを判定し、実Nearest texel中心で復元したminimumのViewDepthとrayを比較する。証明不能なら通常Depth取得へ戻る。SSRは最初の同texel bracketをmarch後に一回binary refinementし、独立した旧coarse hitをfallbackに保持する。3×3空間filterはDepth / World Normal / exact ObjectIdを照合し、SSRのRGB / Confidenceを正規化、中心current missを0に保つ。旧IR / ABI / sourceと既存予算を維持する。実GPUの最終結果・確認範囲は[専用進捗](../plans/screen-space-quality-progress.md)に従い、成功数や全域の完成認証は本書で先取りしない。これは点ごとのHi-Z cullであり、階層ray traversalや性能改善の認証ではない。以下のHi-Z / refinement / denoise未実装・「次」は各時点の履歴として読む。

2026-10-04の継続「よろしく」で[公開Temporal AO・SSR](temporal-screen-space-effects-v1.md)を追加。R12 / R14とD1 / D2 / D3 / D6 / D10の限定前進として、Motionとexact Surface Identity、同一Nearest donorのDepth / World Normal Guideを使い、AO visibilityとSSR Radiance / Confidenceを公開Color / 数値Compute / Historyへ別々に蓄積する。SSR current missは即0とし、作者が型付き合成・Store・Resetを宣言する。新操作のみIR schema11、Motion-only schema10 / ABIとPlan8、最大4 Historyを維持する。Windows両Runtime各76検査と旧Motion / TAA各50検査、AO / SSR独立Resolve差0、旧warm失敗保持、現在値の所有DPV3 397,363 bytes・別PID cold復元と各15 Rendererの正常資源回収を確認。[結果と残務](../plans/temporal-screen-space-effects-progress.md)を参照。制御信号のフレーム間差二乗比約0.04は限定fixtureの結果で、一般動画品質・性能の受入と分ける。可視Surface再投影の限定で、反射元Motion / 画面外反射、Hi-Z / refinement / 空間denoise、Console / SDK / 他Targetは後続。以下の時間方向未実装・「次Temporal AO / SSR」は各時点の履歴として読む。

2026-10-04の継続「次よろしく」で[公開Motion・数値History・TAA](temporal-rendering-v1.md)を追加。D6 / R17とD1 / D2 / D3 / D7 / D10の限定前進として、現在可視点→前完了frameのUV・device Depth・validity、pixel jitter、前Camera・rigid object世代、数値Depth HistoryとNearest TAA resolveを標準C#のColor / 数値Compute / Storeへ接続した。作者が合成順と履歴 / Resetを宣言し、IR schema10 / Plan schema8、Inspect、候補交換、所有保存・cold再開へつなぐ。Windows両Runtime各50検査と関連制作各128検査、Motion / TAA独立参照、旧warm保持、別PID cold復元と正常資源回収の[結果・残務](../plans/temporal-rendering-progress.md)を参照。単一View・不透明rigidの限定で、skin / deformer / 透明、TAAU / TSR、Temporal AO / SSR、Console / SDK / 1080p / 他Target、動画品質・性能は後続。以下のMotion / TAA未実装・「次」は各時点の履歴として読む。

2026-10-04の「次よろしく」で[公開View座標・AO・SSR](screen-space-effects-v1.md)を追加。R12 / R14とD1 / D2 / D4 / D6 / D7 / D10の限定前進として、任意UVからのWorld位置復元 / 元VP投影 / Texel中心 / Orthographic入射方向、current-frame AOとSSRのhit / confidenceを標準C#でColor / 数値Computeへ組み立てられるようにした。固定Passではなく公開式で合成し、IR schema9 / Plan schema7 / 現在値の所有DPV3・別PID復元・失敗時の旧版保持へ接続した。Windows両Runtime各58検査、関連制作各128検査と正常資源回収の[結果・残務](../plans/screen-space-effects-progress.md)を参照する。Hi-Z / denoise / 時間方向 / planar / 画面外反射、今回のConsole / SDK / 1080p統合確認と性能は後続。次はMotion / jitter / 前frame Camera・Object / 再投影の公開契約を選ぶ。以下の未実装・「次」は各時点の履歴として読む。

2026-10-04の「その順で実装よろしく」で[公開Normal map・複数Light・静的環境IBL](material-lighting-environment-v1.md)を追加。R03 / R04 / R05 / R07 / R13とD1 / D2 / D4 / D8 / D10の限定前進として、derivative TBN、最大16 Directional・Point・Spot、HDR Cube / mip / 静的Diffuse・GGX IBLを標準C#制作Job・実GPUへ接続した。LightingRadianceで作者の照明式を合成し、現在Bindingの所有DPV3・別PID復元を確認。Windows両Runtime各88検査、関連制作各128検査と正常資源回収の[結果・残務](../plans/material-lighting-environment-progress.md)を参照する。新Light Shadow / 動的Probe・GI / 一般Cube Stage / MikkTSpace、今回のConsole / SDK / 1080p統合確認と性能は後続。次の候補は公開AO / SSRから必要依存を選ぶ。

2026-10-04の「次よろしく」で[公開Normal / Roughness Sampling](render-surface-data-v1.md)を追加。D6 / R06とD1 / D2 / D4 / D7 / D10の限定前進として、照明の最終World Normalと作者Roughnessを同UV Depthと共にゲーム側C#のColor / View / Computeへ公開した。必要時の第三MRT、schema6、所有保存 / 別PID復元、既存制作Jobへ接続し、Windows両Runtime各65検査と関連制作各128検査を確認。[結果と残務](../plans/render-surface-data-progress.md)を参照する。Motion / 再投影 / 一般Image、AO / SSR / GI、他Target RuntimeやS3全体の完成は後続。

2026-10-04のユーザー方針に沿った設計確認は[標準C#による描画制作ロードマップ](../plans/llm-rendering-authoring-roadmap.md)へ保存した。その後の明示依頼で[制作APIの限定実装](../plans/rendering-authoring-workflow-progress.md)を追加。型付きScene編集・Shader値/接続と、同期Cook/Binding/候補反映/現在値保存、限定探索/共通修正診断を実GPUへ接続した。次は制作pilot/変更API残務とNormal/Roughness等の画面データ、その後に必要なResourceと一般Light/照明へ接続する。以下の表は限定実装を現在地として記載し、制作の成功率・修正回数・操作数・完成時間は新プランの評価で測る。他Target実行や全制作Jobの完成ではない。

2026-10-04の後続で[一般Compute・Copy](general-render-passes-v1.md)と[Target宣言移植性](render-target-portability-v2.md)を追加。R02/R06・D2/D3/D7/D8/D11の限定前進として、独立extentの数値Bufferと実GPU Copyをゲーム側で組み、Console/SDK保存・1080p表示へ接続した。Linux/Android/Quest3はoffline Compile、Apple/SDK/XRは明示的な不足診断であり、Windows以外のRuntime完成ではない。[確認結果と残務](../plans/general-render-passes-progress.md)を参照する。任意Geometry/Image/layout/dispatch/並列実行、高度な照明、他Target Runtimeは後続。

2026-10-04の新規引継ぎ案に従い、[公開Forward・Target構成](render-target-composition-v1.md)を追加した。要求・実Device能力・Profileから既存Forward/独自Color Shader/Postを生成し、Windows標準/軽量を同じScene/Materialへ適用する。R02/R06とD2/D3/D7/D8/D11の限定前進で、[主要経路と残務](../plans/render-target-composition-progress.md)を参照する。任意Geometry/dispatch、一般Resourceの生成/alias/並列化、新方式・他Targetは後続。この共通契約の上で画面データ/Light/高度な照明へ進める。

2026-10-04の継続で[公開Material Program / Binding v3](material-program-bindings-v3.md)を追加。ゲーム側から材質ごとにProgram・numeric Uniform・名前付きTextureを接続し、実Forward / Shadowと所有DPV3・Console / SDK・Inspectへ到達する。R03/R04とD1/D2/D4/D10の限定前進。Windows両Runtime Direct各45検査、Console3経路の保存 / 別Runner復元と各1080p実Present8回・通常画像転送0を[主要経路確認](../plans/material-program-bindings-progress.md)した。一般Closure / Tangent / Buffer / 透明 / 高度な照明は後続であり、方式自由の完成とはしない。

2026-10-04の継続で[公開Opaque Material Surface](material-surface-v2.md)を追加。ゲーム側の同一型付きGraphからBaseColor/Metallic/Roughness/Emission/World Normalを構築し、schema4と新ABIを実Forward/HDRのGGXへ接続する。R03/R05/A03とD1/D4/D10の限定前進。最終Directは両Runtime各62検査成功。初回統合のalpha透視補間をSurface専用flat入力へ修正し、Core/Native/SDKのConsole保存・別Runner復元、各1080p実Present8回・通常画像転送0を確認した。[Surface進捗](../plans/material-surface-progress.md)を参照する。この後、上記Material Program / Bindingを追加済み。5属性と複数Programを一般ClosureやDeferredの完成とはしない。

2026-10-04の継続で[公開View入力](render-view-inputs-v1.md)を追加。LLMが描画全体を公開APIで組み立てる方針に従い、同pixelのWorld位置・光軸深度・Eye距離・面validityを型付きShaderへ渡す。独自の距離Fogはゲーム側の式としてCookし、既存Color DAGへ組み立てる。D5/D6とR18の限定前進であり、一般View、Normal/Motion、GI/SSR/体積Fogの完成ではない。実施範囲は[View基盤の進捗](../plans/render-view-progress.md)を参照する。

[History付きConsole](development-history-v1.md)も保存・別Runnerのcold再蓄積へ接続済み。GPU cache pixelsは保存しない。[1080p共有Present](../plans/development-gpu-game-view-progress.md)と[device-local配置](../plans/pipeline-memory-progress.md)を通常経路へ追加した。以下の初期設計時の「History/Present未実装」は各時点の履歴として読む。

実装状態は[現在の週](../plans/current-week.md)、[P6進捗](../plans/p6-progress.md)、[描画pipeline進捗](../plans/render-pipeline-progress.md)、[型付きShader](../plans/shader-authoring-progress.md)、[Material/Textureと工程1〜8の継続](../plans/rendering-expansion-progress.md)に従う。本書の「限定」は、その資料にあるWindowsの限定契約・主要経路確認を指す。機能全体やUE相当品質の完了を意味しない。「未」は、その能力を本エンジンで実装・検証した証拠がないこと。「設計」は将来提案を指す。

|既存範囲|確認できる現在の能力|そのまま拡大解釈しない範囲|
|---|---|---|
|Forward基盤|opaque metallic-roughness、直接光GGX、定数Ambient、限定Shadow、frustum culling/sorting/instancing、CPU skin参照、Color/Depth/ObjectId診断。公開SurfaceのNormal map、最大16灯、静的IBL / Scene-local Diffuse Probeを追加|透明・動的GI・大量light・大規模worldの完成ではない。新LightのShadow / Cascadeは次の公開Resource工程|
|Material/Texture追加|Vertex/Fragment C# DSL・IR・固定Cook、owned RGBA8 2D/mip/filter/address、Opaque Surface・derivative Normal map・合成可能なLightingRadiance、HDR Cube全mip・静的IBL。現在BindingのDPV3保存/別PID復元・候補交換・実製品SHA/IR Inspect|最大8 named Program・材質ごと16 numeric / Texture2DとCube合計4 slot。旧SurfaceのConsole統合は確認済み、新Light/Cube構成の統合は別工程。一般Closure、作者Tangent/MikkTSpace、任意Buffer/Image、3D/圧縮/streamingは後続|
|Graph/資源|resource access/lifetime、単一writer、実barrier/fence、Pass/timestamp/資源診断|単一queue・同期完了。subresource、alias、async compute、一般history管理は未整備|
|公開描画構築|ID/typed Scene編集、色DAG、typed numeric Parameter、Texture/中間色/Depth Sampling、GPU History、所有保存・別Runner cold再開、Opaque Surface、最大8 Material Programと16 Uniform / 4 Texture Binding。公開Forward、独立extentのFloat4 / None Buffer・Compute/Copy、同期C#制作Job/開発Cook。数値History / rigid Motionに公開Hi-Z、条件付きfetch / IR12を追加。今回の最終確認は専用進捗|一般Image / mip / subresource、Buffer layout / atomic / 任意dispatch、一般Closure、複数Geometry / View、一般変形の再投影、watcher/Console制作Job UIと他Target Runtimeは後続|
|公開View入力|単一ViewのWorld位置・光軸深度・Eye距離・validity、任意UVの位置復元・元VP投影・Texel中心・入射方向、Normal / Roughness Sampling。実GPU・CLI/Inspect、ゲーム側のFog / AO / SSR式。rigid Motion / pixel jitter / 前Camera・pose、exact Surface Identity / Temporal GuideにDepth単調性の安全query、同texel SSR精密化と空間filterを追加|現在Depth・単一View・不透明rigid。skin / deformer / 透明・複数View、反射元Motion、空間・時間統合、体積散乱と時間方向品質の受入は後続|
|新pipeline|16..512の独立内部/出力extent、RGBA32 float HDR、5×5 Bloom、露出/彩度/contrast、Reinhard→sRGB、基本方向FXAA、bilinear、最後のUI矩形。公開数値Depth HistoryとNearest TAA resolveを追加|最終出力はSDR RGBA8。HDR表示機器出力、一般解像度、TAAの動画品質 / mask / exposure、TAAU / TSR、色管理全体は後続|
|Neural|実学習済みFSRCNN-small x2、固定package/演算、C#参照とVulkan推論、任意選択|入力16..256・出力正確に2倍。一般モデル・時間方向再構成・画質優位を示さない。今回の比較はbilinearが上|
|開発操作|CLI project create/open、別Runner Console、限定Data/Asset/Shader/Code更新、失敗保持、入力記録/Save/状態復元、検索/Context/MCP、Texture v2。[後続のPipeline保存](../plans/development-pipeline-progress.md)でowned Material/Post/settings、linear Texture、Preview/完全診断/別PID復元とCLI openを追加|診断Consoleは同一extent16〜256。ColorPlan/History宣言はDPV2へ保存し、GPU Game Viewは1920×1080へ独立表示。Neural/任意extent、一般Editor/任意State/全platformは後続。[限定仕様](development-pipeline-v1.md)|
|可視比較|Windows CoreCLRで3D比較デモ、Bloom/Color/FXAA/All/任意Neuralの切替|提示デモの上限30回/秒。60FPS・swapchain Present・NativeAOT可視demoの認証ではない|

新pipelineの両Runtime各132検査と実GPU主要経路は上記進捗の限定範囲。P6保存点、追加の主要経路確認、全Target正式受入を区別する。Windows成功をMetal/Mobile/XRへ転用しない。一般PhysicsのW29〜64、原計画G2/G5/G6/G7/G8の未達は[現在の週](../plans/current-week.md)に残る。

## 共通依存

下表は将来の依存を表す。番号は週や実装済みModule名ではない。機能ごとに必要な部分だけを採用し、例えばlightmap GIへ先にGBufferやray tracingを必須化しない。

|ID|基盤|将来必要になる内容|
|---|---|---|
|D0|能力カタログ|比較版、subfeature、Target、入力/出力、品質・性能・制作課題、証拠、未達理由を固定する|
|D1|型付きShader表現|演算/制御/sampling/stage/型/座標系/色空間の検査、再利用関数、特殊Slang経路、source map、reflectionとbinding生成|
|D2|GPU資源|2D/3D/cube/array、mip/layer/view、sampling/storage、圧縮/深度/float形式、upload、budgetと能力照会。現在はRGBA8 2Dの複数mip・1 layerと、独立extent / usage / 単一writerのFloat4数値Buffer・実Compute/Copyまで追加|
|D3|RenderGraph|resource version、subresource access、external/history、resize/reset、複数view、最後のwriter、同期・retirement。最適化としてalias/並列記録/複数queueも追加する|
|D4|Asset/cook|一般mesh/material/texture/animation/volume、importer版、依存hash、再import、圧縮・mip生成、共有cache、配布とmigration|
|D5|RenderWorld/View|camera/単位/座標/normal、可視性、動的geometry、複数view、origin-relative変換、simulationとの明示的な境界|
|D6|画面データと履歴|Depth、Normal/Roughness、rigid Motion、jitter、前frame camera/object、exact Identity / Guide、数値Historyを限定追加。公開Hi-Z・安全な点cull・同texel refinement・空間filterの現在地は専用進捗。4 History / 16 Passと併用予算内の空間・時間統合、mask / exposure / 一般変形・複数Viewは後続|
|D7|提示と実行性能|swapchain/Present、frame pacing、複数frame in flight、非同期転送、device-local配置、CPU/GC・GPU・VRAM計測|
|D8|照明データ|一般light/単位、環境cube、probe、lightmap/bake、照明更新/無効化、空・volumeとの結合|
|D9|空間表現|BVH/acceleration structure、distance field、cluster/LOD、occlusion情報、streaming、world partition。方式ごとに選ぶ|
|D10|制作データ/取引|型付きScene/Asset/設定、stable ID / handle、自然な値・構造変更、Revision、Undo/Redo、依存Cook/Binding生成→候補検証→公開、保存/復元・共同変更。既存候補Session/owned保存を制作Jobへ統合する|
|D11|Target能力|Vulkan/Metal等のBackend、format/feature/SDKの対応表、device profile、品質選択・fallback、実機/署名/配布|
|D12|評価と由来|独立参照・固定scene・holdout・動画、数値/画質/ちらつき/速度・memory予算、同じ制作課題の成功率/修正回数/操作数/完成時間、license、失敗記録、承認baseline|

Shader表現は「一画素/一頂点/一tensor要素の計算」を、RenderGraphは「資源とPassの実行関係」を扱う。GI・反射・fog等の高水準機能は、この両方に加えて必要な照明/空間データを提供する。DSLだけを増やして機能完了とはしない。UEのGraphにも依存検査・lifetime・同期・診断の役割がある。[Render Dependency Graph](https://dev.epicgames.com/documentation/en-us/unreal-engine/render-dependency-graph-in-unreal-engine)

## 描画能力の対応表

各「主要受入条件」は将来の試験設計の入口。scene、Target、値の許容幅、p95 GPU/CPU時間、VRAM、表示予算は実装・測定前に具体化する。UEの名称は比較項目の識別であり、本エンジンのAPI互換や同方式採用の宣言ではない。

### 基盤・素材・照明

|ID|UE側の比較項目 / 長期目標|現在|依存|主要受入条件|
|---|---|---|---|---|
|R01|RHI相当のgraphics/compute/copyと資源機能|限定Vulkan|D2/D7/D11|形式・view・usage・能力不足を診断し、対象Backendで同じ契約を実行。device loss/復旧も別試験|
|R02|[RDG](https://dev.epicgames.com/documentation/en-us/unreal-engine/render-dependency-graph-in-unreal-engine)相当のPass構築・実行最適化|公開色DAG/Forward producer、限定数値Buffer/Compute/Copy、実barrier、所有保存。一般Image/subresource/alias/並列化は後続|D3/D7|未宣言access/寿命違反を拒否し、実barrierと計画を対応づける。alias/並列化後も画像と回収が同値|
|R03|[Material/Functions/Instances](https://dev.epicgames.com/documentation/unreal-engine/unreal-engine-materials)相当の素材プログラミング|Compute/Postと限定opaque MaterialのVertex/Fragment DSL・5出力Surface IR・関数合成/Cook。最大8 named Program / 材質ごと16 numeric Uniform・4 Textureを追加。一般ClosureとMaterialへの数値Buffer Bindingは後続|D1/D4/D10|関数合成、型エラー、パラメータ変更、stage制約、生成Shader位置をCLIと可視環境で追える|
|R04|一般texture、mip、filter、圧縮、virtual texture|RGBA8 2D 1..1024、sRGB/Data・CPU mip・nearest/linear clamp/repeat。HDR RGBA32F Cube 1..64・全mip所有/linear samplingをFragment Surfaceへ追加。圧縮/VT/一般Cube Stageは後続|D2/D4/D11|色/data区分、mip/圧縮精度とmemoryを比較。streaming欠落時の表示・再公開が安定する。[VT](https://dev.epicgames.com/documentation/en-us/unreal-engine/virtual-texturing-in-unreal-engine)|
|R05|[PBR](https://dev.epicgames.com/documentation/en-us/unreal-engine/physically-based-materials-in-unreal-engine)・normal/emissive/anisotropy/coat/SSS、[Substrate相当のlayer合成](https://dev.epicgames.com/documentation/en-us/unreal-engine/overview-of-substrate-materials-in-unreal-engine)|opaque基本PBRのauthored BaseColor/Metallic/Roughness/Emission/World Normalにderivative TBN / Data Normal mapと作者LightingRadianceを追加。一般Closure/layer合成は後続|D1/D2/D4/D8|各材質を独立参照patchと複数照明で比較し、energy/単位・合成順・色空間と限界を公開|
|R06|Forward/Deferred/clustered等の品質別描画方式|公開Forwardと要求/Device/Profileからの生成、Windows標準/軽量。Deferredは公開G-buffer＋typed Compute照明→Job／Graph・Post／UI／1080p実Present・owned Plan10／DPV5へ限定接続。同G-bufferのDepth／Normal／Roughness／exact Identity／rigid Motion・Viewから公開AO／SSR／空間・Temporal／4 Historyの主要経路と所有復元を確認（[guide進捗](../plans/deferred-guides-progress.md)）。[Console／SDK統合](../plans/development-deferred-pipeline-progress.md)は完全診断・Asset Reload／同一codeのRunner再接続・固定producer1080p／consumer Resizeを確認。変更code Reload、DF5品質・性能・LLM制作評価、Clustered／Hybrid等は後続。[DF0〜DF5制作計画](../plans/llm-rendering-authoring-roadmap.md#10-deferredを公開cから制作する追加lane)を参照|D1/D2/D3/D4/D5/D6/D7/D8/D10|同じ対応Scene／MaterialでGeometry→作者指定G-buffer→独自照明→画面効果→Postを公開C#から制作し、意味／品質差・保存／診断を確認。透明／MSAA／Hybridは別契約。[Forward](https://dev.epicgames.com/documentation/en-us/unreal-engine/forward-shading-renderer-in-unreal-engine)|
|R07|Directional/Point/Spot/Rect/Sky、物理単位、IES/light function|所有最大16 Directional/Point/Spot、線形RGBと強度・距離・角度、GGX/減衰/cone、値変更でnative保持を追加。Rect/IES/light function/新Light Shadowは後続|D1/D5/D8|距離/角度/面積/色温度の対照、複数light、editor→実行一致、予算超過診断|
|R08|従来Shadow、cascade、local light、接触影、bias/filter|公開1灯Directionalの1〜4独立Depth／Camera split・Fit・texel snap・境界blend、Forward／Deferredと一般Color／Computeのtyped visibility、Nearest・3×3 PCF／owned保存。[Cascade契約](cascaded-directional-shadow-v1.md)／[同じMap構成の現在値更新](shadow-projection-values-v1.md)。Camera移動→明示再Fit／setterは再Cook・native再確保なし。構造変更は候補交換。local light／接触影／一般品質は後続|D2/D3/D5/D8|近遠・移動・薄いgeometry・camera切替で漏れ/ちらつき/予算を評価し、品質profileを保存|
|R09|[Virtual Shadow Maps](https://dev.epicgames.com/documentation/en-us/unreal-engine/virtual-shadow-maps-in-unreal-engine)相当の大規模高精細影、ray shadow|未|D2/D3/D8/D9|page/cache更新、動的caster、soft shadow、memory上限と従来経路fallbackを比較|
|R10|[焼き込みGI](https://dev.epicgames.com/documentation/en-us/unreal-engine/global-illumination-in-unreal-engine)、lightmap/irradiance probe|[Scene-local静的Diffuse Probe](../plans/static-diffuse-probe-progress.md)の6方向実HDR・cosine積分・1〜2 donor合成をForward／Deferredで利用可能にした。[宣言Shadow付きCapture](../plans/shadow-probe-capture-progress.md)を明示opt-inで追加。stale検査とCube／IR所有保存。一般visibility／多bounce／Lightmap／一般Scene品質は後続|D2/D4/D8|間接diffuse/color bleed/遮蔽を参照と比較。bake→編集無効化→再bake、動的object補間を確認|
|R11|[Lumen相当の動的GI](https://dev.epicgames.com/documentation/en-us/unreal-engine/lumen-global-illumination-and-reflections-in-unreal-engine)|未|D3/D5/D8/D9、方式に応じD6|light/emissive/geometry変更後の反応、屋内外、漏れ、時間方向安定性、更新遅延とbudgetを測る|
|R12|SSAO/GTAO/distance-field AO等の遮蔽|公開hemisphere AO、Surface一致3×3 filter、Motion / Depth / Normal / exact IdentityとAO別Historyを[空間＋Temporal helper](../plans/spatiotemporal-screen-space-progress.md)へ統合。作者が中間producer / 合成 / Parameterを編集。実1080p / Console / SDKへ接続。GTAO / 空間AO、一般動画品質は後続|画面方式D6。統合は既存History / Pass予算、必要時の一般Image / mip・独立extent。空間方式D9|接触・薄い面・遠景・動的objectの過遮蔽/haloを評価。GIとは別の寄与として調整可能|
|R13|[環境反射/IBL/capture probe](https://dev.epicgames.com/documentation/unreal-engine/reflections-captures-in-unreal-engine)|HDR Cube全mip・GGX prefilter・解析split-sumに[Scene specular Probe](static-specular-probe-v1.md)を追加。[宣言Shadow付きCapture](shadow-probe-capture-v1.md)、Forward／Deferredの1〜2 donor・距離fade／overlap／outside・AABB近似parallaxとCube／IR所有保存。一般visibility／parallax品質／BRDF LUT／動的更新は後続|D2/D4/D8|roughness別prefilter、probe遷移/parallax、静的capture更新、金属/非金属の照明対照|
|R14|[SSR/planar反射](https://dev.epicgames.com/documentation/unreal-engine/reflections-environment-in-unreal-engine)|公開SSR16 / 4、Hi-Z点cull・同texel精密化 / coarse保持、Surface一致3×3 filter、別History / current miss即0を[空間＋Temporal helper](../plans/spatiotemporal-screen-space-progress.md)へ統合。実1080p時間とConsole / SDK所有保存を確認。画面外・隠れた面は取得しない。階層ray traversal、反射元Motion、planar、一般動画品質は後続|SSR:D3/D6とHistory / Pass予算。階層探索は一般Image / mip / 独立extentとD7計測。planar:D3/D5の別View / targetとScene更新|画面外/隠れたobjectの限界とfallbackを明示。鏡、水面、view切替、速度を比較|
|R15|[hardware/software ray tracing](https://dev.epicgames.com/documentation/en-us/unreal-engine/hardware-ray-tracing-in-unreal-engine)、反射/GI/影|未|D2/D3/D5/D9/D11|実交差・AS更新・動的mesh・denoise・能力不足時の代替を検証。dispatchの存在だけで品質同等としない|

### 画像効果・空間効果

|ID|UE側の比較項目 / 長期目標|現在|依存|主要受入条件|
|---|---|---|---|---|
|R16|[Post Process](https://dev.epicgames.com/documentation/en-us/unreal-engine/post-process-effects-in-unreal-engine)：露出、color/LUT、Bloom、DOF、motion blur、lens、volume blend|基本Bloom/露出/彩度/contrastのみ|D1/D2/D3、時間/深度効果D6|数値参照、volume優先/補間、HDR寄与、alpha/透明/UIとの順序、各効果を単独/複合で比較|
|R17|AA、[TSR/TAAU相当の時間方向拡大](https://dev.epicgames.com/documentation/en-us/unreal-engine/temporal-super-resolution-in-unreal-engine)、dynamic resolution|基本FXAA / bilinear。公開rigid Motion / pixel jitter / 数値Depth HistoryとNearest TAA resolveのv1を限定追加。一般変形 / 透明、mask / exposure / variance、TAAU / TSRと品質・性能は後続|D3/D6/D7/D12|動画のalias/ghost/disocclusion、camera cut/resize/history reset、jitter/Motionの整合、品質と速度を同時評価|
|R18|height/distance fog、[volumetric fog](https://dev.epicgames.com/documentation/en-us/unreal-engine/volumetric-fog-in-unreal-engine)|[公開Volume Fog](volume-fog-v1.md)の作者ray／密度・散乱式、8／16 step single scattering、同Depth clip・Height／Box式、公開透過／RGB BufferとColor合成・所有保存。初回は影なし。froxel／時間蓄積／多重散乱／Light shaft・一般品質は後続|簡易:D1/D3/D5、volume:D2/D8、時間方式D6|密度・透過・散乱・light shaft、geometryとの深度整合。raymarch/volume/履歴の解像度と誤差を公開|
|R19|[Sky Atmosphere](https://dev.epicgames.com/documentation/en-us/unreal-engine/sky-atmosphere-component-in-unreal-engine)、[volumetric cloud](https://dev.epicgames.com/documentation/en-us/unreal-engine/volumetric-cloud-component-in-unreal-engine)|未|D1/D2/D3/D5/D8|太陽高度・空/地表/遠景の整合、雲影、view高度、時間方向安定性、品質段階を比較|
|R20|[heterogeneous/sparse volume](https://dev.epicgames.com/documentation/en-us/unreal-engine/heterogeneous-volumes-in-unreal-engine)、VDB等の取り込み|未|D2/D3/D4/D8|疎データのimport/stream、密度/発光・透過の参照、時間frame切替、VRAM上限と欠落時挙動|
|R21|masked/translucency、refraction、order/透過照明|opaqueのみ|D1/D2/D3/D5/D8|交差する透明・複数layer・屈折・影/volumeとの合成、制限の通知と対象品質を固定|
|R22|decal、mesh decal、custom depth/stencil、非写実効果|ObjectId選択のみ。一般効果未|D1/D2/D3/D5|projection/法線/深度/受け手mask、重なりと描画順、editor配置→保存→実行一致|

反射はR13→R14→R15を必ず一括実装するものではなく、必要な用途から増やす。R10のlightmap/probe、R13のcube環境反射、R18の単frame簡易fogは、履歴やray tracing完成を待たず独立して成立させられる。高度な方式の能力は別行に未達として残す。

### Geometry・View・提示・評価

|ID|UE側の比較項目 / 長期目標|現在|依存|主要受入条件|
|---|---|---|---|---|
|R23|GPU Scene、indirect draw、occlusion/Hi-Z、LOD/HLOD、crowd描画|CPU frustum/sort/instanceの限定基盤|D2/D3/D5/D9|visible集合・LOD遷移・大量instance・変形の対照、実draw/CPU/GC/GPUとmemoryを測る|
|R24|[Nanite相当のvirtual geometry](https://dev.epicgames.com/documentation/en-us/unreal-engine/nanite-virtualized-geometry-in-unreal-engine)|未|D2/D3/D4/D5/D9|cluster/streaming/LOD、極小triangle/遮蔽、材質/変形/影との対応、品質・disk/VRAM/timeを比較|
|R25|[Landscape](https://dev.epicgames.com/documentation/en-us/unreal-engine/landscape-outdoor-terrain-in-unreal-engine)、地形layer/LOD/displacement/spline|未|D1/D4/D5/D9/D10|作成/paint/import、境界・LOD・collision連携、広域streaming、保存/再編集を通す|
|R26|foliage/grass、procedural配置、風/変形、密度/LOD|未|D1/D4/D5/D9/D10|大量植生の配置/再生成、seed/出所、遮蔽・影・時間安定性、品質profile別の実測|
|R27|[Water](https://dev.epicgames.com/documentation/en-us/unreal-engine/water-system-in-unreal-engine)：川/湖/海、波、反射/屈折|未|D1/D3/D4/D5/D8/D10|形状編集→描画、岸/深度/泡・反射、流れとGame側浮力入力を明示分離して検証|
|R28|skeletal skin/morph/deformer、animation描画LOD|CPU skin/blend参照のみの限定範囲|D1/D4/D5/D9|bind/pose/morphの独立対照、GPU結果、shadow/Motion整合、履歴・LOD・大量characterを確認|
|R29|[Groom/hair](https://dev.epicgames.com/documentation/en-us/unreal-engine/hair-rendering-and-simulation-in-unreal-engine)、cloth/soft-bodyの見た目|未|D1/D2/D3/D4/D5、関連Physics|strand/cards/LOD、影/透明・動きの見た目、データ作成→binding→実行とTarget差を評価|
|R30|[Niagara相当VFX](https://dev.epicgames.com/documentation/en-us/unreal-engine/overview-of-niagara-effects-for-unreal-engine)：CPU/GPU粒子、ribbon/mesh/fluid|未|D1/D2/D3/D4/D5/D10|作成/parameter/event/preview、実computeと描画、衝突/並べ替え/大量粒子、runtime変更の出所を追う|
|R31|[大規模座標](https://dev.epicgames.com/documentation/en-us/unreal-engine/large-world-coordinates-in-unreal-engine-5)、partition/streaming時の描画精度|小scene限定|D3/D4/D5/D9、World管理|遠方precision、origin移動、cell入替、light/影/VFX/Motionの連続性と物理State境界を検証|
|R32|複数camera/view、scene capture、render target、orthographic、stereo|固定小camera、単view capture|D2/D3/D5/D7|viewごとの資源/履歴/選択を隔離し、textureとして再利用。cycleやfeedbackは明示versionで管理|
|R33|2D/Sprite/文字/vector/UI、world-space UI、compositing|UI矩形と限定Win32 controls|D1/D2/D3/D4/D5、UI基盤|font/layout/color/alpha/DPI、入力hit、camera/UI座標、透明との合成と保存/実行一致|
|R34|[Path Tracer](https://dev.epicgames.com/documentation/en-us/unreal-engine/path-tracer-in-unreal-engine)、[Movie Render Pipeline](https://dev.epicgames.com/documentation/en-us/unreal-engine/movie-render-pipeline-in-unreal-engine)相当の映像出力|PNG/captureのみ|D2/D3/D4/D5/D8/D9/D12|sample収束、材質/照明対応、時刻/subframe、tiling/AOV/高精度出力、音声/sequence同期を評価|
|R35|Mobile/XR/品質profileと機能別fallback|Windowsの公開標準/軽量Profile。Linux/Android/Quest3の宣言offline Compileのみ、Questはmono。実機Runtime/XRは後続|D0/D7/D11/D12|実機stereo/heat/latency/battery/memory、機種別機能差、選択根拠とfallbackを保存。[Mobile](https://dev.epicgames.com/documentation/unreal-engine/mobile-rendering-features-in-unreal-engine)|
|R36|Present、frame pacing、HDR display、色管理/広色域|Windows Consoleの共有GPU画像・独立1920×1080実Present・通常画像CPU転送0を追加。新構成ごとの長期安定60、HDR画面出力、他Targetは後続|D2/D3/D7/D11|表示機器/OS別の色とlatency、frame interval/Presentを測る。内部HDRとHDR画面出力を分ける|
|R37|Profiler/可視化/品質比較、frame capture/選択/source追跡|限定Pass時間・plane・provenance・比較demo、Pass→Shader/IR局所Inspect|D0/D3/D5/D7/D10/D12|黒画面/遅いPass/不正値からwriter・Shader・Assetを特定。CPU/GPU/VRAMとholdout動画を同じ条件で比較|
|R38|一般Neural効果/denoise/upscale、外部upscaler拡張|固定FSRCNN x2のみ|D1/D2/D3/D4/D6/D11/D12|実学習済み由来/権利、shape/演算/上限、参照精度、画質・ちらつき・速度、非NN代替を同時検証|

FSRCNNを追加したことをTSR、時間方向upscaler、汎用ONNX、Neural全体の達成に数えない。UEの[Temporal Upscalers](https://dev.epicgames.com/documentation/en-us/unreal-engine/temporal-upscalers-in-unreal-engine)と比較するときは、現frameだけか履歴を使うか、Motion/Depth、入力解像度、透明/UI位置、reset条件を揃える。

## 制作・LLM操作の対応表

描画能力ごとに、画像生成だけでなく「作る・直す・確かめる」経路を揃える。人間用UIとCLI/MCPは同じ型付きデータ/取引/検証を使い、片方だけが扱える隠れた設定を増やさない。ここでのLLM対応は本エンジンの追加設計目標であり、UEの標準LLM API互換を意味しない。

|ID|制作能力 / 比較するUE workflow|現在|依存|主要受入条件|
|---|---|---|---|---|
|A01|Project作成/open/template/version選択|限定SDK v2 CLIあり|D4/D10/D11|利用者が新規作成→起動→保存→再open。依存/版と失敗理由をCLIから追う|
|A02|Scene階層、選択、transform、camera、prefab/override|限定typed Scene/Inspector/Prefab|D5/D10|GUI/CLIで同じ変更が保存され、Undoと別Runner復元が同値。単位/参照/Revision誤りを拒否|
|A03|MaterialをC#表現/構造化Graph/previewから作る|Compute/Post、opaque MaterialのVertex/Fragment C# DSL・5出力Surface・IR編集・局所Node/Source Map・実Cook/GPU・Console保存と別Runner復元|D1/D4/D10|型付き関数合成とnode表示が同じ意味を持つ。preview/parameter/instanceと生成Shader位置が対応。[Material概念](https://dev.epicgames.com/documentation/unreal-engine/essential-unreal-engine-material-concepts)|
|A04|RenderGraph/effectの構築、順序、分岐、debug view|公開色DAG/Forward/数値Compute/Copy、Sampling/History、同期C#制作Job・typed値/接続、Graph検査・実GPU/所有保存/局所Inspect。一般Raster/Image/dispatchと広い制作自動化は後続|D1/D2/D3/D10|LLMが宣言からPassを追加し、必要資源/依存/読書きを検証。無効変更から最後の正常表示へ戻せる|
|A05|Shader/設定/Asset即時更新、compile診断|旧固定契約Reload、新PipelineのCook診断・候補Session交換。[同一extentのConsole統合](../plans/development-pipeline-progress.md)でMaterial/Post/settings保存・別PID復元・失敗保持を追加|D1/D3/D4/D10|候補compile→layout/Graph検査→公開。失敗時旧frame/State保持、resize/history破棄条件を通知|
|A06|DCC import/export/reimport、glTF/FBX/USD等の連携|限定glTF/primitive cook|D4/D10|選定formatのmesh/material/animation等を往復。未知拡張、単位、色空間、出所・権利を追跡|
|A07|Content検索、参照、依存、rename、batch cook/cache|限定hash/cache/Repository検索|D4/D10|変更の影響範囲を列挙し、欠落/循環/staleを診断。大規模cache再利用・破損からの再構築を確認|
|A08|Modeling、UV、mesh paint、geometry変換|未|D4/D5/D10|非破壊編集/履歴、topology・UV・normal/LOD、保存/再importと実描画で同じ結果|
|A09|Landscape/foliage/spline/PCGによるWorld作成|未|D4/D5/D9/D10|生成規則/seed/入力から再現し、局所再生成と手動override、streaming・collision連携を追う|
|A10|Light/environment/probe/fogの作成・bake・品質調整|単一camera lightと固定設定|D3/D4/D8/D10|配置・bake・無効化・再bake・品質presetが保存され、画像/時間差と実機previewを比較|
|A11|Rig/animation/deformer/hair/cloth作成とpreview|skin参照のみ。制作環境未|D4/D5/D10、Animation/Physics|import→rig/retarget→clip/blend/イベント→実行、editor表示とGame側入力境界を確認|
|A12|VFX作成、module/function/event、cache、debug|未|D1/D3/D4/D10|同じ効果をCLIから作成・修正し、粒子/tensor/volumeを要約→必要sliceで診断|
|A13|Sequencer相当のcamera/light/animation/audio編集|未|D4/D5/D10、Timeline|timelineのscrub/再生/保存・復元、Gameイベント、固定時刻の再現、映像書出しを通す|
|A14|Play/別Runner、選択/Inspector/Console/Profiler|限定ゲームと開発Console|D3/D5/D7/D10|Game応答とConsoleを分離し、pause/step/capture/restart後も同じStateと描画の出所を保つ|
|A15|LLM向けquery/inspect/patch/build/run/test/capture|限定CLI/Context/MCP、Shader build/inspect・render capabilities/inspect。新Shader MCP未|D0/D1/D3/D4/D10|stable ID/Revision/出所/型/予算を返し、局所差分で変更→検証→失敗保持。隠れたGUI操作なしで課題完遂|
|A16|共同制作、差分、Undo/Redo、Source Control、共有session|限定Data Undo。一般共同編集未|D4/D10|競合・lock・transaction・再接続、human/LLM変更の履歴とmergeを検証。Game通信とは分ける|
|A17|Package/cook/deploy、platform preview/実機、権利一覧|Windows限定配布候補/SDK|D4/D7/D10/D11|clean build→署名/配布→実起動→更新/移行。Editor previewと実機結果を別に保存|
|A18|文書/example/診断説明、利用者による制作課題評価|限定Sample/仕様/進捗、制作比較の評価計画を追加。今回の実LLM比較は未測定|D0/D10/D12|初見利用者とLLMが参照だけで課題を完遂。同じ課題の成功率/修正回数/操作数/完成時間、token/介入/原因特定時間を実測して改善|

GUIのnode editorを作ること自体をA03/A04の完成条件としない。型付きC#表現をShader計算の主な記述の入口とし、構造とsource mapを表示できる構成を先に検討する。最終的にはGUIでしかできない素材・Scene操作を残さず、必要な可視確認もCLIのcaptureへ結びつける。

## エンジン全体の隣接能力

「UE全機能」の上位目標は描画だけで閉じない。下表も長期Backlogに保持する。C# ECS/固定Tickを採用する場合も、UEの[Gameplay Framework](https://dev.epicgames.com/documentation/en-us/unreal-engine/gameplay-framework-in-unreal-engine)と[MassEntity](https://dev.epicgames.com/documentation/en-us/unreal-engine/overview-of-mass-entity-in-unreal-engine)を一つの仕組みとして扱わず、利用者が解決する課題に翻訳する。

|ID|領域・追跡する能力|現在|主な依存 / 将来の受入|
|---|---|---|---|
|E01|Object/Component/ECS、Game lifecycle、Scene/prefab、serialization/reflection|限定Core/ECS/Sceneあり|schema/ID/寿命。任意gameで生成/破棄/継承・構成/保存/移行が通る|
|E02|Gameplay scripting、visual scripting、data-driven logic、ability/tag/event体系|C#と限定生成/Reloadあり|typed code/IR、Game API。LLM/GUI両経路から同じgameを作成・debug・更新できる|
|E03|[Physics](https://dev.epicgames.com/documentation/en-us/unreal-engine/physics-in-unreal-engine)：rigid body、contact、joint、CCD、query、ragdoll|[複数Sphere/静的AABBの固定接触・摩擦・Warm Start・完全Snapshot/Query](../plans/physics-foundation-progress.md)を追加。回転/Joint/CCD/一般Solverは未|決定論数値/shape/cook。stack/joint/高速度の独立参照、replay、他CPU、性能を事前条件で評価|
|E04|[Destruction/cloth/soft等](https://dev.epicgames.com/documentation/unreal-engine/physics-in-unreal-engine)、fracture、geometry collection、fluid、[vehicle](https://dev.epicgames.com/documentation/unreal-engine/chaos-vehicles)|未|Physics/Asset/Animation/描画。作成→実行→cache/replay、game連携と制限を検証|
|E05|[Animation](https://dev.epicgames.com/documentation/en-us/unreal-engine/skeletal-mesh-animation-system-in-unreal-engine)：state machine/blend、IK/Control Rig、retarget、motion matching、deformer|CPU skin/blendの限定基盤|skeleton/clip/pose/event、editor。変形とgame入力/Root Motionの契約、保存・runtime・速度を確認|
|E06|[AI/StateTree](https://dev.epicgames.com/documentation/unreal-engine/overview-of-state-tree-in-unreal-engine)、[navigation](https://dev.epicgames.com/documentation/unreal-engine/basic-navigation-in-unreal-engine)、behavior tree、perception、crowd|未|World/Physics/Gameplay。nav生成・動的障害・判断/eventの再現、可視debugと予算を固定|
|E07|[Networking](https://dev.epicgames.com/documentation/en-us/unreal-engine/networking-and-multiplayer-in-unreal-engine)：replication、prediction、rollback、dedicated server/replay|開発用IPCのみ。Game network未|Game State/通信。遅延/損失/接続復旧、権限・同期・帯域とheadless serverを検証|
|E08|[Online Services](https://dev.epicgames.com/documentation/en-us/unreal-engine/online-services-in-unreal-engine)：session/auth/matchmaking/voice/platform services|未|network/SDK/権利。provider別adapterとmock/実接続、失敗・運用/配布条件を確認|
|E09|[Audio](https://dev.epicgames.com/documentation/unreal-engine/working-with-audio-in-unreal-engine)：mix/DSP/procedural、spatial、attenuation、streaming、同期|限定PCM waveOut/volume|Audio Graph/Asset/clock。独立収録・可聴・latency、空間化/混音とTarget別実機を評価|
|E10|[UI](https://dev.epicgames.com/documentation/en-us/unreal-engine/umg-ui-designer-quick-start-guide-in-unreal-engine)/layout/text/font/style/accessibility、2D/game UI、[localization](https://dev.epicgames.com/documentation/en-us/unreal-engine/localization-overview-for-unreal-engine)|限定controls/矩形/typed Input|UI/Asset/Input。DPI・言語・focus/gamepad/touch、screen reader等を対象別に検証|
|E11|[Enhanced Input](https://dev.epicgames.com/documentation/en-us/unreal-engine/enhanced-input-in-unreal-engine)相当のaction/mapping、controller/touch/haptics、各platform device|keyboard/合成touch等の限定adapter|device/SDK。実controller/touch、remap、hotplug、focus/lifecycleと記録/replayを確認|
|E12|[World Partition](https://dev.epicgames.com/documentation/en-us/unreal-engine/world-partition-in-unreal-engine)、level streaming、HLOD、data layer、大規模座標|限定小Scene/遷移|World/Asset/Physics/描画。cell状態/保存/再ロード、共同編集、origin境界で一貫性を保つ|
|E13|[Editor](https://dev.epicgames.com/documentation/unreal-engine/tools-and-editors-in-unreal-engine)拡張、Asset Editor、Modeling/[PCG](https://dev.epicgames.com/documentation/unreal-engine/procedural-content-generation-overview)、automation、[共同編集](https://dev.epicgames.com/documentation/unreal-engine/getting-started-with-multi-user-editing-in-unreal-engine)|限定Console/CLIのみ|D10/tool API。Pluginが新schema/editor/importerを追加し、Undo・保存・LLM操作が通る|
|E14|[Cinematics/Sequencer](https://dev.epicgames.com/documentation/en-us/unreal-engine/cinematics-and-movie-making-in-unreal-engine)、camera/lens、映画出力、[media](https://dev.epicgames.com/documentation/unreal-engine/media-framework-overview-for-unreal-engine)/Composure|captureのみ|timeline/Audio/render。scrub/subframe、AOV/高精度出力・同期、メディア入出力と合成を評価|
|E15|Virtual Production：Live Link、tracking、VCam、nDisplay/[ICVFX](https://dev.epicgames.com/documentation/en-us/unreal-engine/in-camera-vfx-template-in-unreal-engine)、timecode/genlock|未|device/network/media/多view。実機入出力・校正・同期・multi-node/障害時動作を確認|
|E16|Platform/Host/[XR](https://dev.epicgames.com/documentation/unreal-engine/developing-for-xr-experiences-in-unreal-engine)：Windows/Linux/macOS/mobile/console、OpenXR、hand/body/input、lifecycle|Windows限定。所有実機の他Target起動未|D11/Runtime/SDK/署名。機種別起動/配布/heat/latency、stereo・再開・device lossを検証|
|E17|[Build/cook/package](https://dev.epicgames.com/documentation/unreal-engine/packaging-your-project)/patch/DLC、CI、[automation test](https://dev.epicgames.com/documentation/en-us/unreal-engine/automation-test-framework-in-unreal-engine)、profiling/crash/trace|限定locked build/CI/診断/Windows配布|source/Asset/SDK/証拠。利用者projectの再現、更新/互換、実機テストと障害解析を通す|
|E18|[Plugin](https://dev.epicgames.com/documentation/en-us/unreal-engine/working-with-plugins-in-unreal-engine)/package/extension、repository/source integration、Asset marketplace等の連携|公開Module/固定SDK templateの限定境界|API/版/権利。依存・ABI・配布・更新の破損を診断し、外部機能も独立した証拠で登録|
|E19|Enterprise/industry連携：[Datasmith](https://dev.epicgames.com/documentation/en-us/unreal-engine/datasmith-plugins-for-unreal-engine)相当のCAD/設計データ/Scene変換、metadata、design review|未。glTF等の限定cookと別範囲|format/ライセンス/Asset。複雑なScene・単位・metadataを保持し、reimport後の手動変更・可視化を確認|
|E20|[Pixel Streaming](https://dev.epicgames.com/documentation/en-us/unreal-engine/pixel-streaming-in-unreal-engine)相当の遠隔画像/音声/操作、[Remote Control](https://dev.epicgames.com/documentation/en-us/unreal-engine/remote-control-for-unreal-engine)|ローカル開発IPCのみ。遠隔配信未|media/network/認証/操作契約。実clientでlatency/帯域/再接続/権限、GameとEditor双方の用途を確認|
|E21|[MetaHuman](https://dev.epicgames.com/documentation/en-us/metahuman/metahuman-documentation)相当のcharacter作成、face/body capture、rig/animation、crowd|未|Asset/Animation/Groom/外部capture。作成→capture/retarget→runtime/映像出力、品質・LOD・配布可能なデータを確認|

Console/機種・商用オンライン/virtual production等で未公開SDKや契約が必要なら、必要条件・待ち理由を記録する。v1の既存Target表だけを理由に、将来のconsole等を全機能目標から除外しない。[現在のTarget計画と証拠](platform-matrix.md)とは分けて管理する。

高度な見た目のfloat/GPU/ML結果をauthoritative Simulationへ直接戻さない。Physics、Root Motion、water/cloth等と結合するときは、Simulation所有の入力・量子化・記録・replay境界を定める。描画とGame機能の同等性を、一方の限定成功だけで代用しない。

共同Editorの[Multi-User Replication](https://dev.epicgames.com/documentation/unreal-engine/multi-user-replication-in-unreal-engine)はE13/A16の比較項目で、E07のGame通信とは別。Epic側のBeta/Experimentalも記録し、独自実装の実用品質は自身の受入で判断する。Asset/importは[Interchange](https://dev.epicgames.com/documentation/unreal-engine/importing-assets-using-interchange-in-unreal-engine)と[Asset Management](https://dev.epicgames.com/documentation/en-us/unreal-engine/asset-management-in-unreal-engine)の制作課題も子項目へ展開する。

## 到達段階と依存順

以下は能力の到達段階であり、暦日・週番号・工数の約束ではない。描画以外のE項目も並行して見積もる。段階を通過しても、後続の未達項目は残す。

|段階|目的・主な対象|進むための確認|
|---|---|---|
|M0|UE比較カタログを版付きで展開。型付きC# Shader/Graph/creationの限定基点は実装済み|D0/D1/D3/D10のcurrent/gapを更新。S0の探索情報整合、制作課題/予算/baselineを固定。全件カタログは未完|
|M1|C#からMaterial/effectを作成・変更・確認・保存する実用入口|新プランS1/S2。必要なA01〜07/A14〜15/A18で依存Cook/Binding/候補反映を統合。自然な値/構造変更、修正用診断、失敗保持/復元と制作評価。全Editor完成を小さな制作一巡の前提にしない|
|M2|一般ゲームの材質/照明/空間表現|R05/R07〜08/R10/R13/R16/R18/R21〜22。焼き込み/probe・環境反射・fog等を必要な方式から追加|
|M3|動画と大量Sceneに耐える品質/性能|D6/D7、R17/R23/R28/R30/R32/R36。履歴・Motion・大量描画・Present・実時間budgetを測る|
|M4|大規模Worldと高度な動的照明|R09/R11/R15/R24〜27/R31、E12。streaming/空間表現/動的更新と従来fallbackを揃える|
|M5|高度なcharacter/VFXと映画/VP制作|R19〜20/R29/R34、A11〜13、E05/E09/E14〜15。作成→runtime→映像/実機出力を通す|
|M6|全体能力の版別・Target別受入|E全領域、D11、品質/制作/配布。詳細カタログの未達・未検証を監査して全機能相当を判断|

初期の色調整DSL→IR→Cook→GPU縦切りは[実装済み](../plans/shader-authoring-progress.md)。直近は[再優先プラン](../plans/llm-rendering-authoring-roadmap.md)のS0/S1/S2により、その部品間の手動配線を減らす。S3の画面データ/必要Resource、S4の材質/Lightへ進み、M2以降の各機能にも公開C#での制作・変更・診断を揃える。IBL/Probe GI、SSR、Temporal、体積Fogは方式ごとの依存を選ぶ。他Target Runtimeは既存offline Compileを基礎に別工程で確認する。初回の文書更新は設計のみだった。追加した制作APIの限定実装と残務は上の現在地から参照する。

公開Hi-Z / refinement / 空間filterの次の候補は、4 History / 16 Passと併用予算内の空間・時間統合、または必要な一般Image / mip / subresource・独立extentの公開である。階層ray traversalは点cullとは別に実fetch・bandwidth・時間を測る。Scene由来の反射は別View / target・Probe更新またはGeometry / AS / Ray Capabilityを、Volumeは密度 / 散乱 / 透過・格子資源 / Light / Depth合成と必要時のHistoryを依存に持つ。目的ごとに必要部分を選び、次回の全域一括実施やUE相当品質の達成を保証しない。

M4/M5で選ぶ高度な方式は、それぞれ事前に設計比較する。既存の512上限、固定model演算、同期queue等の限定契約を無断で一般化しない。将来の新契約を版付けし、既存経路との互換・fallbackを確認する。

## 将来の能力カタログと完了判断

本書のR/A/E行は親項目。例えばR05ならnormal/emissive/coat/SSS/anisotropy/layer合成を、A06ならformat別のmesh/material/skin/animation/reimportを子項目に展開する。正式に着手する単位では次を固定する。

|記録欄|必要な内容|
|---|---|
|比較対象|UE版、公式URL/確認日、機能/設定/Plugin区分と成熟度、対象制作課題|
|契約|公開API/schema版、入力/出力・layout・型・単位/色空間/座標・限界、RenderGraph資源/依存|
|Target|OS/CPU/GPU/driver/Backend/SDK、必要能力、runtime、selected/fallback/unavailable理由|
|制作経路|human UIとCLI/MCPの作成・変更・Undo・保存・復元・更新・配布。source/Asset/Shaderまでの追跡|
|品質|固定参照scene、独立oracle/承認baseline、holdout/動画、許容誤差、artifact/ちらつきの判定|
|性能|内部/出力解像度、品質、warmup/sample/p95、CPU/GC・GPU/Present、VRAM/peak・compile/cook/update時間。実装前予算|
|状態と証拠|設計/実装/主要経路/正式受入、Source/Build/State/Asset/model/設定、report、既知制限/未測定/失敗結果|
|互換・権利|UE互換を要求する範囲、Asset/モデル/SDK/license/再配布、外部依存、migrationと更新方針|

各子項目について、要求された制作課題を最初から最後まで通し、品質・性能・診断・配布を対象機で満たして初めて同等と判断する。完全画素一致や同じ内部algorithmは無条件に要求せず、課題ごとの比較条件を先に定める。UEで成立しないTarget/組合せもそのまま同等要求へ混ぜず、UE側制限と本エンジン側制限を両方残す。

「全機能相当」の判断時には、版付き詳細カタログの全領域について、未展開・未実装・未検証・権利/SDK待ちを明示し、公式資料/Plugin一覧との取りこぼしを監査する。未達がある間は、達成した領域と対象を限定して報告する。新機能を後回しにする決定は、理由・依存・再検討条件を持たせ、全機能目標からの削除として扱わない。

日常開発では、ユーザー合意済みの[検証方針](../AGENTS.md#検証の範囲と完了判断)に従い、変更に対応する主要経路を確認する。ここにある将来の全体受入を、毎回の全旧回帰・多重アーカイブ・全Target試験の要求へ読み替えない。既存の性能予算や承認baselineを緩めず、具体的な未達をBacklogへ保存して次の能力を開発する。
