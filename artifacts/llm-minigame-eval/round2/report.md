# 第2回LLM制作評価 r3：r2との比較分析

2026-10-25。[作業指示](../../../plans/llm-minigame-round2-analysis-workorder.md)に基づく既存記録のオフライン解析。**r2は4/5、r3は5/5合格。合計agent時間は4280.87→4575.33秒、input+output tokenは16,636,472→23,331,532。単発比較であり、改善率や因果効果は断定しない。** 新しいLLM評価、再採点、ゲーム起動、Build、エンジン本体の変更は行っていない。

## 条件・出所・集計方法

- r2: SDK `20261025-055853-3f79ed9`、固定コピー `artifacts/es/0bba7172508f`。r3: 改善1〜7を含むSDK `20261025-095322-9f26632`、固定コピー `artifacts/es/f71cdaf21a6d`。SDK manifest SHA256は[集計JSON](analysis.json)に保存した。
- 両方reasoning high、60分上限、正式GPU指定。result.agent.modelは両方空文字であり、モデル名・versionの同一性までは確認できない。
- 条件が「SDK以外すべて同じ」という速報は厳密には留保する。r2はハーネスv4、r3はv5。r2自己確認はCPUのみ、r3は明示GPU自己確認を利用できる。v5のcase別Capture表示・回数記録等の差は[初回報告](../round1/report.md)参照。**凍結task.md・replay.jsonの10組はすべてbyte同一**：[hash照合](frozen-inputs.json)。課題・期待値・判定条件をこの分析で変更していない。
- 入力は各Workspaceのrun.json/agent-tools.jsonl、保護runのresult.json/transcript.jsonl、既存自己確認build.log/checker.json、最終Gameソース。出所runの完全path、transcript SHA256、正式結果は[analysis.json](analysis.json)。`eng/analyze-minigame-round2.ps1`で再集計できる。r2の時間・token・wrapper回数は初回集計と一致する。
- 以下の`L番号/item番号`は各課題・各roundの保護transcriptの1始まり行番号とイベントid。[短縮索引](transcript-index.json)にはcommand先頭1100字と診断抜粋を残す。省略部分は原本参照。イベントの完了順は開始順と一致せず、行番号差を経過時間に換算しない。
- 原本には既存の文字化け・不正JSON行がある。r2の不正行数はm1〜m5で11/14/11/11/10、r3は12/11/12/8/11。行番号をJSONに保存。読めたcompleted commandだけを数え、全操作数・全失敗数とは呼ばない。英語診断、自己確認原本、最終ソースで補完し、欠落箇所を推定復元していない。
- Buildは「Build専用wrapper / SelfCheckに伴うBuild / 正式Build」。直接Buildは含めない。初回Build時間はagent開始から最初のwrapper呼出時刻までで、完了までの時間ではない。wrapper回数はWorkspace自己申告ログとbuild.logから集計した値。変更量はハーネスresultのGame差分であり、Workspace直下に作られた検査・起動scriptの総量ではない。
- tokenはturn.completed.usageのinput/cached input/output。cachedはinputの内数、reasoning outputもoutputの内数。料金、固有文章量、ツール出力の文字数を表す値ではない。

## 判定・時間・Build・自己確認

|課題|合否 r2→r3|agent秒 r2→r3（差）|初回Build呼出秒 r2→r3|総秒 r2→r3|
|---|---|---:|---:|---:|
|m1-collect|合格→合格|1048.26→1049.93（+1.67）|282.32→270.01|1093.13→1100.62|
|m2-bowling|不合格→合格|1457.88→1033.98（−423.90）|301.44→267.97|1511.51→1093.00|
|m3-platformer|合格→合格|419.28→898.41（+479.13）|199.27→183.52|462.19→952.00|
|m4-wave-defense|合格→合格|614.19→883.67（+269.48）|191.73→374.22|657.50→937.23|
|m5-bbq|合格→合格|741.25→709.34（−31.91）|289.03→269.65|784.48→765.40|

|課題|Build 専用/自己/正式 r2→r3|compile失敗 wrapper/正式 r2→r3|selfcheck CPU/GPU r2→r3|r3自己確認の途中失敗|
|---|---|---|---|---|
|m1|5/2/3→2/5/3|1/0→1/0|2/0→0/5|PIPELINE_EXTENT、PIPELINE_CAPTURE_REQUIRED|
|m2|11/1/3→5/6/3|0/0→0/0|1/0→3/3|CPUでSHAPE_DIMENSIONS 2回|
|m3|1/1/3→3/6/3|0/0→1/0|1/0→0/6|compile 1回、PIPELINE_EXTENT、ACTION_BINDINGS_LIMIT|
|m4|4/2/3→1/3/3|1/0→0/0|2/0→0/3|TEXT_OPTIONS Width=1050、上限1024|
|m5|4/2/3→1/2/3|0/0→0/0|2/0→0/2|TEXT_OPTIONS Width=1060、上限1024|

r3正式Buildは全15回成功、最終Buildは各警告0。Check/Finishも全課題exit0、全10case成功、先頭caseの実GPU Capture成功、2番目はreplayの撮影指定なし。m2はpinsDown=9/throws=2で合格（r2は状態側10本成功後、RendererのPIPELINE_ARGUMENTSでCapture失敗）。m1はcollected10/残24.9375秒、m3はZ12/retries0および落下retries3、m4はwave3/kills12/health3、m5はcooked3/burned0およびburned3。保存復元を含む既存caseの成功であり、通常操作全域の保証にはしない。

## token・変更量

|課題|round|input|cached input（内数）|output|input+output|変更file・+行/−行|
|---|---|---:|---:|---:|---:|---|
|m1|r2|4,401,001|4,326,144|35,987|4,436,988|4・+342/−26|
|m1|r3|5,352,133|5,265,024|31,776|5,383,909|4・+346/−29|
|m2|r2|5,740,431|5,654,656|35,023|5,775,454|5・+420/−25|
|m2|r3|5,625,621|5,521,408|26,400|5,652,021|4・+374/−29|
|m3|r2|1,557,651|1,501,952|15,170|1,572,821|4・+253/−27|
|m3|r3|5,780,472|5,681,408|32,518|5,812,990|4・+334/−26|
|m4|r2|2,396,984|2,319,488|18,592|2,415,576|4・+315/−27|
|m4|r3|3,255,774|3,166,976|30,926|3,286,700|4・+502/−26|
|m5|r2|2,418,058|2,355,456|17,575|2,435,633|4・+342/−26|
|m5|r3|3,173,504|3,093,376|22,408|3,195,912|4・+426/−27|

## 非zero終了の内訳

相互排他的な分類。探索不一致と補助診断失敗はゲーム本体の失敗と分ける。`rg`不一致以外の「ファイルがない」「CIM権限拒否」まで無害と断定しない。command途中の非終端エラーはexit0でもあり得る（例：r3 m2 L130のCIM拒否、m4 L61のpreview試行）。この表は非zero終了だけを数える。

|round/課題|探索・path・grep|Build/compile|ゲーム実行・selfcheck|smoke/通常起動|preview変換|補助診断・独自検査|合計 / 読めたcommand|
|---|---:|---:|---:|---:|---:|---:|---:|
|r2 m1|4|1|2|4|0|0|11 / 46|
|r2 m2|2|0|7|1|0|1|11 / 54|
|r2 m3|3|0|0|0|0|1|4 / 23|
|r2 m4|1|1|1|0|0|2|5 / 31|
|r2 m5|1|0|3|0|0|1|5 / 30|
|r3 m1|1|1|2|1|1|0|6 / 52|
|r3 m2|2|0|7|2|1|0|12 / 58|
|r3 m3|0|1|2|4|0|2|9 / 42|
|r3 m4|0|0|1|0|0|0|1 / 27|
|r3 m5|1|0|1|1|2|1|6 / 28|

分類の全行（`L`は省略）：

- r2 m1：探索14/16/20/48、Build33、実行45（PATH .NET）/75（Text overflow）、Window検査64/78/91/99。
- r2 m2：探索15/46、実行48（PATH .NET）/83/93/101（角速度）/110/118（stabilization）/126（body-state profile）、補助CIM136、play検査138（非zeroだが出力が空で原因未特定）。
- r2 m3：探索12/14/27、終了process確認57。r2 m4：探索14、Build29、実行55、process確認57、独自状態検査71（next wave after 32 ticks）。r2 m5：探索14、実行52/53/64（Scene/Text）、reflection診断58（存在しないValidateメソッド）。
- r3 m1：Build31、preview49、探索65（最後のrg不一致）、selfcheck69/86、smoke116（120秒timeout）。selfcheck失敗は別途build.log/checker.jsonとも照合した。
- r3 m2：探索14（`.cs.template`を`.cs`と誤認）/37（不在`.build`）、実行38/50/53/57（SHAPE_DIMENSIONS）/103/109/118（角速度）、preview79、smoke80（出力空で原因未特定）/133（GAME_SMOKE_KEYS）。
- r3 m3：compile50、失敗後の不在checker読取り54、selfcheck61/85、CIM診断87、smoke60/88（各120秒timeout）/118（ErrorSurfaceLostKhr）/119（receipt親path不在）。
- r3 m4：selfcheck44のみ。r3 m5：探索12（template名）、selfcheck34、preview49/51（Python経路・GDI参照）、launch71（出力空で原因未特定）、CIM診断81（アクセス拒否）。

非zeroが減ったことだけで能力改善とはしない。例えばr3 m2の角速度診断は既知範囲外のaimを自主検査して発見したもの。例外をcatchした探索probeやexit0内の失敗は上表へ重複加算しない。

## 改善1〜7の使用と効果

### 1. source-free API索引・導線

全5本がgetting-startedとapi-indexを読んだ。代表はm1 L11/item_4・L16–24、m2 L14/item_6・L16/item_7・L20–24、m3 L11/item_4・L18–20、m4 L11/item_4・L16–24、m5 L12/item_5・L14–23。UI/Renderer/Sceneの公開署名から実装へ進んでおり、source-free SDKでも入口として機能した。

ただし**速報の「DLL reflection 0」は誤り**。m1 L77/item_39、L79/item_40、L81/item_41は`Engine.Rendering.dll`をLoadFromし、RenderPipelineSettingsのGetConstructorsから既定値を取り出して寸法をprobeした。API索引はoptionalと表示するだけで既定値256×256等を示さず、再探索が残った。m2 L61/item_31もEngine.Physics等をLoadFromしてshape寸法を実験する。これはAPI一覧の列挙とは別のruntime probe。m2/m5のMiniGame.dll reflectionによる状態検査も「SDK API探索」と混同しない。

索引は非常に大きく、m2 L14は全体Get-Content、m3 L11はapi-index.jsonの広いrgで大量出力。m3/m4では型ごとのregex抽出、行番号sliceを繰り返している。検索入口の利用は確認できたが、短時間・低token化の達成とはいえない。

### 2. 共通起動run-game.ps1

全5本で実行を確認：m1 L50/item_24、m2 L80/item_40、m3 L60/item_21、m4 L58/item_29、m5 L58/item_30。r2 m1/m2で生じたPATH .NET8起動失敗の同型はr3で確認されない。m1 L132/item_68、m3 L110/item_58、m4 L58およびL82、m5 L58は正常終了。m2はwrapper実行が非zeroだが、その後直接hostによる150frame receiptとexit0がL130/item_68・L132/item_69に残る。

一方、m1/m3では120秒timeout、m2では`key-74`等をsmokeキー列へ渡してGAME_SMOKE_KEYS、m3の直接実行ではreceipt親directory不在が出た。smoke導入が追加の検査機会と試行錯誤を生んだ。各失敗をlauncher本体のbugと確定はせず、host接続・製品世代・UI thread/Surface・receipt等を切り分ける診断が次候補。

### 3. UI・入力診断、Measure/Fit

m4 L44/item_21→L47/item_23の`TEXT_OPTIONS: Width=1050; allowed=1..1024 pixels`、m5 L34/item_16→L38/item_19の`Width=1060`が直接証拠。直後のソース修正と次のGPU自己確認（m4 L52/item_26、m5 L42/item_21）は成功し、値・上限を示す診断が修正へつながった。wrapper時刻の差は各約55/48秒（Build等を含む区間であり、純修正時間ではない）。

Fit/Measureの呼出は最終Gameソースと読めたcommandに確認できない。getting-startedを読んだことを利用済みに数えない。r3で存在しないHeldメンバーのcompile失敗は確認されないが、Pressed/Active解説だけの因果効果は測れない。m3ではACTION_BINDINGS_LIMITがCapture内のGameWindow作成時に新たに現れ、入力の上限・CaptureとWindowの結合は残る。m1も存在しないUiDocument.SetPanelColorでcompile失敗（L31/33）しており、索引だけで誤APIをなくせていない。

### 4. 物理profileの事前検査・診断

m2 L16とL24/item_11でguide/ValidateBodyの署名を読むが、**ValidateBody/ValidateConfigurationの実呼出は確認できない**。SHAPE_DIMENSIONSは単独コードのまま（L38/50/53/57）で、L61の半寸法probeが`.1`不可、`.125`可、`4`可、`5`不可を実測して解決した。事前検査を追加しただけではshape作成前の制約発見へ届いていない。

角速度の詳細化は実際に有効な情報を出した：L103/item_53は`body=5; actualRaw=68818981592; maximumRaw=68719476736; maximum=16 rad/s; ... profile=shape-Capsule`。L109/118でも別bodyの実値を確認。その後mass/torque dampingの調整（L122/item_63）、aim9条件の再確認成功（L124/item_64）、最終GPU自己確認成功（L129/item_66）へ進む。上限は不変。詳細が読めた事実はあるが、物理調整自体を不要にしたわけではない。

### 5. Renderer構築factory

**CreateDefaultは全5本の最終表示コードで利用**：m1 HostGame.cs:36、m2 HostGame.cs:24、m3 HostGame.cs:41、m4 DefenseView.cs:34、m5 HostGame.cs:26。transcriptの索引探索はm2 L20/item_9、m3 L18/20、m4 L22/24、m5 L20/23。m1はCapture側でCreatePipelineも使用する。

r2 m2のPIPELINE_ARGUMENTSはr3で再現せず、正式Captureが成功した。既定構築の安全な入口が使われたことは確認できる。一方m1/m3は高解像度Captureを作ろうとしてPIPELINE_EXTENT等へ進んでおり、構築factoryの成功を任意寸法・Capture構成の分かりやすさの達成に拡張しない。

### 6. Scene instance/transform診断

r2 m5のSCENE_BUILDER_OBJECT_ID/INSTANCE_INVALIDに相当するr3の失敗は確認されない。m5 L18/item_8等でScene API署名を読み、最終Captureも成功した。ただし新しい詳細診断が発火して修正を導いた証拠はなく、効果未測定。PrimitiveScene.Bindによる自動ID採番の実使用も確認できない。m3 HostGame.cs:100はCreateInstanceへ`nextId++`を明示しており、typed APIを使ったことと自動ID案内の利用を区別する。

### 7. 共通状態・保存の例

全5本がguide内のstate-checkpointへの案内を読むが、`examples/state-checkpoint`本体を開いて流用した記録は確認できない。最終Gameはいずれも同一Stepの状態を表示・Inspect・Save/Loadへ使い、前回入力を保存する実装を持つ。m3 L110の独自検査はexact restore/continuation/held Space/saved input edge等10項目を成功と出力。これは構造の実現の証拠であり、新サンプルによる改善の証明ではない。r2にも同構造があり、各ゲームは引き続き表示・保存周辺を個別実装している。

## m3・m4の増加理由

### m3：初回成功後のCapture・Window・入力の再構成

agent +479.13秒、token +4,240,169。初回Build呼出はむしろ199.27→183.52秒。新資料の読取りだけを遅延の主因とはできない。10:53:05 UTCの最初のGPU自己確認は成功（L31/item_14）。その後、256px Captureの確認（L38/40）、pipeline Capture/高解像度の探索（L40/43）と変更へ進む。

- 10:55:27の自己確認BuildでPipelineFrameCapture.Width/Height/Rgbaの誤用によるCS1061（L50/54）。
- 10:56:22の自己確認でPIPELINE_EXTENT（L61、checker原本）、L67/item_32で制約を探す。
- smoke2回が各120秒timeout（L60/item_21、L88/item_39）。並行commandがあるため240秒をそのままagent時間へ足さない。
- 10:59:27の自己確認でACTION_BINDINGS_LIMIT（L85/87）、11:00:14には成功（L93）。その後も独自状態検査・画像変換・60frame smoke/追加Captureが続く（L99、L110/112、L115）。直接起動のSurfaceLostとreceipt不在も別途残る（L118/119）。最終自己確認は11:02:14、正式判定は成功。

SelfCheck 1→6、wrapper Build総数2→9、読めたcommand23→42、Game追加行253→334。高解像度化と通常起動確認の範囲、失敗の修正往復、増えたcommand/索引出力を含む文脈がtoken増加を説明する候補。usageに操作別token・読取り時間はなく、寄与を数値分解はできない。

### m4：最初の実装量増加と表示確認

agent +269.48秒、token +871,124。初回Build呼出が+182.49秒で、増加の大部分は最初のBuild前の読取り・設計・実装区間にある。L11–24でguide/各型の索引を繰り返し参照し、最終Gameは+315→+502行、output tokenは18,592→30,926。UIカード・表示コードを含む実装量が増えており、すべてを資料読取りの損失とはしない。

11:12:23 UTCのGPU自己確認で文字幅違反、11:13:18に成功。その後120frame smoke（L58）、preview変換（L61/63）、Capture寸法の探索（L65）、11:16:34のGPU再確認（L69）、直接capture/previewと再smoke（L74/76/82）がある。CPU自己確認2回だったr2に対してGPU自己確認3回と表示確認が加わった。compile失敗は1→0、非zero commandは5→1であり、compileの詰まり増加を原因にはできない。

両課題とも各条件1回のみ。生成された実装・見た目・自主確認の範囲が違い、agentの探索ばらつきも含む。r3の全課題token増加を索引のせい、または成功を改善1〜7だけの効果と断定しない。

## 正式FinishのGPU代表画面

[captures.json](captures.json)に保護run/attempt-3のPPM出所・寸法・SHA256とPNG SHA256を保存。`eng/export-minigame-round2-captures.ps1`で**P6のRGB8画素を無変更でPNG化**し、圧縮payloadのroundtripを確認した。各resultの最終checker pathからFinishを特定し、成功1captureを要求する。画像生成・補間・色補正・拡大・トリミングはしていない。

|m1：512×288|m2：1920×1080|
|---|---|
|![m1](m1-collect.png)|![m2](m2-bowling.png)|

|m3：1920×1080|m4：1920×1080|
|---|---|
|![m3](m3-platformer.png)|![m4](m4-wave-defense.png)|

![m5：1920×1080](m5-bbq.png)

直接観察：m1は小さいレーン全景と小文字、m2は9/10本・2投のUIと残る1本、m3はゴールと追従Camera・日本語UI、m4は大きな完了カードがレーンを覆う画面、m5は網・炭・配膳した3枚と各面の時間UIが確認できる。r2の代表画像は256×256であり、r3の文字可読性差をSDKだけの画質改善とは呼ばない。CapturePpm経路の画面であって実Window撮影ではない。Camera移動・近遠の画質受理、通常入力全域、GPU時間/メモリ、60FPSは本分析で確認していない。

## 次のエンジン候補と評価計画案

実装は今回行わない。課題・期待値・上限を維持し、汎用の公開契約・診断を改善する候補を優先順にする。

1. **Capture/表示寸法とProfileの発見性**（m1/m3、m4も再探索）：実Device/Profileの有効寸法・上限・Render/Output関係を公開検査と索引へ出す。PIPELINE_EXTENTには要求値/有効範囲を、PIPELINE_CAPTURE_REQUIREDには必要なCapture構成を示す。factory・Capture返り値の最小例とoptionalの実既定値を索引へ付ける。解像度制約を緩めず、256px既定値のreflection探索を不要にする。
2. **WindowとCaptureの分離、およびsmoke失敗の切分け**（m1/m2/m3/m5）：CaptureだけでGameWindow/InputActionMapを作る必要がない汎用例、frame到達数・receipt・host進捗・子process失敗を追える診断を用意する。timeout、SurfaceLost、古い製品の起動、未作成receipt pathを区別する。smokeキー名とInputActionBindingの`key-*`表現の対応/非対応を明示する。
3. **shape作成前の物理寸法検査・詳細診断**（m2）：SHAPE_DIMENSIONSにshape名・半寸法実値・許容範囲と単位を含め、PrimitivePhysics作成前にも検査できる入口を示す。ValidateBodyを読むだけで未使用だった理由を、作成前/後の適用順とともに改善する。角速度の詳細は保持し、一般接触の安定化は別の代表場面で調査する。
4. **索引を狭く読む機械可読検索とtemplate実名**（全5本）：型完全名/カテゴリ/Profileから必要な署名・既定値・例だけを返す入口、`.cs.template`の正確なpath一覧を用意する。巨大JSON/Markdownの全出力と行番号sliceを減らす。索引の利用数だけを成功指標にしない。
5. **Text/Inputの制作時preflight**（m1/m3/m4/m5）：1024上限、Fit/Measureの適用順、UiDocumentの実メンバー、InputActionMapの容量を短い例へつなぐ。幅1050/1060を作る前に診断できるようにする。自動clipや上限緩和はしない。
6. **状態例の導線と汎用host再利用**（全5本）：サンプル本体の未利用を踏まえ、Step→表示→Inspect→Saveの最小接続を入口から直接辿れるようにする。Scene自動ID・Fit・ValidateBodyは今回効果未測定として残す。

評価案（将来の別作業。今回はrun0）：同じ固定task/replay/期待値とモデル/version・reasoning・予算を固定し、旧SDK/新SDKを複数回ずつ、実行順を交互化して比較する。成功率・中央値/分布・初回Build/初回CPU/GPU成功・最終Finishまでを分ける。SDK、ハーネス、公開自己確認導線の差を別因子として記録する。通常smoke/高解像度化/追加検査の任意範囲も記録し、必要な機能の成功と自主的な磨き込みを分けて読む。transcriptのUTF-8/JSON保存の健全性と時刻・command durationを評価の外側で整備し、欠落や累積cached tokenに依存した誤解を減らす。新評価の実行・課題変更の許可をこの提案から推定しない。

## 今回の変更・検証・統合範囲

変更はこの分析報告、要約JSON・代表PNG、オフライン解析/変換script、履歴・AGENTS現在地1行、および指定された2本の作業指示書の保存のみ。r2/r3 Workspace・保護runは入力専用。task/expectation/engine source、root checkout作業ファイル、mainには書き込まない。削除なし。新LLM評価・再採点・Build・ゲーム実行なし。

検証はr2既存集計との主要数値一致、10組の凍結入力一致、r3全正式case/Build結果と自己確認原本の照合、5枚のPPM→PNG全RGB画素の独立復号照合、差分範囲確認。[検証receipt](verification.json)と`eng/verify-minigame-round2-analysis.ps1`に結果・再確認入口を残した。通常開発の文書・解析工程であり、全回帰・新GPU実行は対象外。

成果物は`codex/minigame-calibration`へcommit・通常pushし、tracked未commit変更がない場合だけengine専用worktreeから`--no-ff`で統合・通常pushする。**SDK再公開は行わない**。今回の最新指示がroot checkoutへの変更を禁止し、共通SDK公開先がその配下にあるため。またエンジン本体は無変更で、比較対象の公開SDKを更新する必要もない。既存SDK・current.jsonは維持する。
