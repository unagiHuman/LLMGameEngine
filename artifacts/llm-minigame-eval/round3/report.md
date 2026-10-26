# 第3回LLM制作評価：r4a／r4bとr2・r3の比較分析

2026-10-26。[作業指示](../../../plans/llm-minigame-round3-analysis-workorder.md)に従う既存記録のオフライン分析。**r2は4/5、r3は5/5、改善v2のr4a・r4bは各5/5合格。r4のagent合計は4,138.08／4,834.05秒、2回平均4,486.06秒。token合計は13,719,403／18,885,428、平均16,302,415.5。** r3比で平均agent時間は約2.0%減、tokenは約30.1%減という観測値だが、改善v2の因果効果・安定した改善率は未確定。新LLM評価・再採点・Build・ゲーム起動・エンジン変更は0。

## 条件・集計の定義

- SDK：r2=`20261025-055853-3f79ed9`（固定コピー`es/0bba7172508f`）、r3=`20261025-095322-9f26632`（`es/f71cdaf21a6d`）、r4a／r4b=`20261025-124012-1292d4c`（`es/84a9f5c1a507`）。r4の改善内容は[改善v2指示書](../../../plans/engine-llm-friction-improvements-v2-workorder.md)。SDK manifest SHA256は[analysis.json](analysis.json)。全条件reasoning high、60分、正式GPU指定。resultのmodelは全20本空文字で、モデル名・versionの同一性は記録から確認できない。
- r2はハーネスmanifest v4、r3・r4a・r4bは**同じv5・同じmanifest SHA256**。r2→r3でGPU自己確認・Capture opt-out表示などが変わった。r3→r4間にこの版差はない。全4条件のtask.md・replay.jsonは10組すべて同byte：[frozen-inputs.json](frozen-inputs.json)。各課題のcheckファイル・期待値のmanifest項目も同一、実凍結ファイルのhashとmanifestを照合した。共通checker `shared/Program.cs`のv4→v5変更は残っており、全ハーネス不変とはしない。
- 出所は20 Workspaceのrun.json／agent-tools.jsonl、対応する保護runのresult.json／transcript.jsonl／凍結manifest、自己確認build.log／checker原本、r4の最終Game C#。Workspace・保護runは入力専用。原本path・SHA256・正式結果をanalysis.jsonに、読取り対象817ファイルの照合用hashを[input-fingerprints.json](input-fingerprints.json)に保存した。Build出力の複製はしていない。
- 第2回と同じ定義：Buildは**専用wrapper／SelfCheckに伴うBuild／正式Build**。直接外部Buildは含めない。初回Build秒はagent開始→最初のwrapper呼出で、完了時刻ではない。selfcheck回数はCPU／GPU要求別で、GPU要求でも物理例外で撮影前に失敗し得る。変更量はresultのGame差分であり、Workspace直下の補助scriptの総量ではない。
- tokenはturn.completedのinput／cached input（inputの内数）／outputを合算。総token=input+outputで、cachedを二重加算しない。累積再入力を含み、固有文章量・読取り文字数・金額ではない。操作別token配分は記録されていない。
- `L番号/item番号`は各条件・課題のtranscriptの1始まり行とイベントid。[transcript-index.json](transcript-index.json)はcommand先頭1100字＋診断抜粋。完了イベントは開始順とは限らず、行番号差を時間へ換算しない。元からある文字化け・不正JSONは修復しない。r2不正行数m1〜5=11/14/11/11/10、r3=12/11/12/8/11、r4a=9/12/11/2/1、r4b=8/16/8/9/14。読めたcompleted commandだけの件数であり、全操作・全失敗数ではない。欠落はbuild.log／checker原本と最終ソースで補完し、推定復元していない。

## 合否・時間・初回Build

単位は秒。合計agent時間はr2=4,280.87、r3=4,575.33、r4a=4,138.08、r4b=4,834.05。総時間はハーネス準備・正式判定を含む。

|課題|条件|合否|agent秒|初回Build秒|総秒|
|---|---|---|---:|---:|---:|
|m1-collect|r2|passed|1048.26|282.32|1093.13|
|m1-collect|r3|passed|1049.93|270.01|1100.62|
|m1-collect|r4a|passed|792.90|330.09|864.65|
|m1-collect|r4b|passed|695.85|246.47|757.20|
|m2-bowling|r2|failed|1457.88|301.44|1511.51|
|m2-bowling|r3|passed|1033.98|267.97|1093.00|
|m2-bowling|r4a|passed|1241.62|397.10|1317.47|
|m2-bowling|r4b|passed|1743.94|383.40|1809.03|
|m3-platformer|r2|passed|419.28|199.27|462.19|
|m3-platformer|r3|passed|898.41|183.52|952.00|
|m3-platformer|r4a|passed|757.98|376.26|840.83|
|m3-platformer|r4b|passed|792.55|452.60|857.42|
|m4-wave-defense|r2|passed|614.19|191.73|657.50|
|m4-wave-defense|r3|passed|883.67|374.22|937.23|
|m4-wave-defense|r4a|passed|678.51|405.70|742.94|
|m4-wave-defense|r4b|passed|757.45|310.17|862.03|
|m5-bbq|r2|passed|741.25|289.03|784.48|
|m5-bbq|r3|passed|709.34|269.65|765.40|
|m5-bbq|r4a|passed|667.07|312.01|738.09|
|m5-bbq|r4b|passed|844.26|266.94|922.71|

## Build・自己確認・コンパイル失敗

|課題|条件|Build 専用/自己/正式|compile失敗 wrapper/正式|selfcheck CPU/GPU|
|---|---|---|---|---|
|m1-collect|r2|5/2/3|1/0|2/0|
|m1-collect|r3|2/5/3|1/0|0/5|
|m1-collect|r4a|2/2/3|0/0|0/2|
|m1-collect|r4b|2/2/3|0/0|0/2|
|m2-bowling|r2|11/1/3|0/0|1/0|
|m2-bowling|r3|5/6/3|0/0|3/3|
|m2-bowling|r4a|3/5/3|1/0|0/5|
|m2-bowling|r4b|4/10/3|1/0|1/9|
|m3-platformer|r2|1/1/3|0/0|1/0|
|m3-platformer|r3|3/6/3|1/0|0/6|
|m3-platformer|r4a|1/3/3|0/0|0/3|
|m3-platformer|r4b|2/1/3|0/0|0/1|
|m4-wave-defense|r2|4/2/3|1/0|2/0|
|m4-wave-defense|r3|1/3/3|0/0|0/3|
|m4-wave-defense|r4a|1/1/3|0/0|0/1|
|m4-wave-defense|r4b|2/2/3|0/0|0/2|
|m5-bbq|r2|4/2/3|0/0|2/0|
|m5-bbq|r3|1/2/3|0/0|0/2|
|m5-bbq|r4a|2/2/3|1/0|0/2|
|m5-bbq|r4b|4/4/3|2/0|0/4|

## token・変更量

|課題|条件|input|cached（内数）|output|input+output|変更file・+行/−行|
|---|---|---:|---:|---:|---:|---|
|m1-collect|r2|4,401,001|4,326,144|35,987|4,436,988|4・+342/−26|
|m1-collect|r3|5,352,133|5,265,024|31,776|5,383,909|4・+346/−29|
|m1-collect|r4a|1,816,043|1,753,088|15,907|1,831,950|4・+255/−40|
|m1-collect|r4b|2,532,531|2,461,952|18,887|2,551,418|4・+293/−35|
|m2-bowling|r2|5,740,431|5,654,656|35,023|5,775,454|5・+420/−25|
|m2-bowling|r3|5,625,621|5,521,408|26,400|5,652,021|4・+374/−29|
|m2-bowling|r4a|4,389,674|4,253,696|27,749|4,417,423|5・+414/−33|
|m2-bowling|r4b|7,469,893|7,343,488|34,147|7,504,040|6・+489/−39|
|m3-platformer|r2|1,557,651|1,501,952|15,170|1,572,821|4・+253/−27|
|m3-platformer|r3|5,780,472|5,681,408|32,518|5,812,990|4・+334/−26|
|m3-platformer|r4a|2,988,347|2,905,216|24,537|3,012,884|3・+264/−17|
|m3-platformer|r4b|2,649,545|2,573,440|22,606|2,672,151|4・+330/−39|
|m4-wave-defense|r2|2,396,984|2,319,488|18,592|2,415,576|4・+315/−27|
|m4-wave-defense|r3|3,255,774|3,166,976|30,926|3,286,700|4・+502/−26|
|m4-wave-defense|r4a|2,339,998|2,260,224|20,618|2,360,616|3・+338/−20|
|m4-wave-defense|r4b|2,423,735|2,353,920|22,231|2,445,966|4・+320/−34|
|m5-bbq|r2|2,418,058|2,355,456|17,575|2,435,633|4・+342/−26|
|m5-bbq|r3|3,173,504|3,093,376|22,408|3,195,912|4・+426/−27|
|m5-bbq|r4a|2,077,907|2,008,448|18,623|2,096,530|4・+382/−41|
|m5-bbq|r4b|3,686,378|3,605,888|25,475|3,711,853|6・+524/−39|

## 非zero終了command

第2回と同じ相互排他分類。E=探索/path/検索、B=Build/compile、R=ゲーム実行/selfcheck、W=smoke/通常起動、P=preview変換、D=補助診断/独自検査。読取りcommandで過去の例外が表示されてもRへ重複加算しない。exit0内の非終端エラーは対象外。全行の分類は[nonzero-commands.json](nonzero-commands.json)。

|課題|条件|E|B|R|W|P|D|非zero / 読めたcommand|
|---|---|---:|---:|---:|---:|---:|---:|---|
|m1-collect|r2|4|1|2|4|0|0|11 / 46|
|m1-collect|r3|1|1|2|1|1|0|6 / 52|
|m1-collect|r4a|2|0|0|0|1|0|3 / 28|
|m1-collect|r4b|2|0|0|1|1|0|4 / 28|
|m2-bowling|r2|2|0|7|1|0|1|11 / 54|
|m2-bowling|r3|2|0|7|2|1|0|12 / 58|
|m2-bowling|r4a|2|1|2|1|1|1|8 / 45|
|m2-bowling|r4b|3|1|14|0|1|2|21 / 74|
|m3-platformer|r2|3|0|0|0|0|1|4 / 23|
|m3-platformer|r3|0|1|2|4|0|2|9 / 42|
|m3-platformer|r4a|0|0|1|0|0|0|1 / 28|
|m3-platformer|r4b|2|0|0|0|1|0|3 / 31|
|m4-wave-defense|r2|1|1|1|0|0|2|5 / 31|
|m4-wave-defense|r3|0|0|1|0|0|0|1 / 27|
|m4-wave-defense|r4a|2|0|0|0|1|0|3 / 30|
|m4-wave-defense|r4b|3|0|0|0|0|2|5 / 29|
|m5-bbq|r2|1|0|3|0|0|1|5 / 30|
|m5-bbq|r3|1|0|1|1|2|1|6 / 28|
|m5-bbq|r4a|1|1|0|0|0|0|2 / 27|
|m5-bbq|r4b|1|1|1|0|0|0|3 / 40|

## r4の2回平均と範囲

各欄は平均 [最小, 最大]。幅は最大−最小。個別値は上表に併記した。合否は全課題2/2合格、正式Buildは全課題3 [3,3]、正式compile失敗は0 [0,0]。

|指標|m1|m2|m3|m4|m5|
|---|---|---|---|---|---|
|agentSeconds|744.38 [695.85, 792.90]|1492.78 [1241.62, 1743.94]|775.26 [757.98, 792.55]|717.98 [678.51, 757.45]|755.66 [667.07, 844.26]|
|firstWrapperBuildAfterSeconds|288.28 [246.47, 330.09]|390.25 [383.40, 397.10]|414.43 [376.26, 452.60]|357.94 [310.17, 405.70]|289.48 [266.94, 312.01]|
|totalSeconds|810.93 [757.20, 864.65]|1563.25 [1317.47, 1809.03]|849.13 [840.83, 857.42]|802.48 [742.94, 862.03]|830.40 [738.09, 922.71]|
|buildOnlyCalls|2.00 [2.00, 2.00]|3.50 [3.00, 4.00]|1.50 [1.00, 2.00]|1.50 [1.00, 2.00]|3.00 [2.00, 4.00]|
|selfcheckCpu|0.00 [0.00, 0.00]|0.50 [0.00, 1.00]|0.00 [0.00, 0.00]|0.00 [0.00, 0.00]|0.00 [0.00, 0.00]|
|selfcheckGpu|2.00 [2.00, 2.00]|7.00 [5.00, 9.00]|2.00 [1.00, 3.00]|1.50 [1.00, 2.00]|3.00 [2.00, 4.00]|
|wrapperCompileFailures|0.00 [0.00, 0.00]|1.00 [1.00, 1.00]|0.00 [0.00, 0.00]|0.00 [0.00, 0.00]|1.50 [1.00, 2.00]|
|tokens|2191684.00 [1831950.00, 2551418.00]|5960731.50 [4417423.00, 7504040.00]|2842517.50 [2672151.00, 3012884.00]|2403291.00 [2360616.00, 2445966.00]|2904191.50 [2096530.00, 3711853.00]|
|changedFiles|4.00 [4.00, 4.00]|5.50 [5.00, 6.00]|3.50 [3.00, 4.00]|3.50 [3.00, 4.00]|5.00 [4.00, 6.00]|
|linesAdded|274.00 [255.00, 293.00]|451.50 [414.00, 489.00]|297.00 [264.00, 330.00]|329.00 [320.00, 338.00]|453.00 [382.00, 524.00]|
|linesRemoved|37.50 [35.00, 40.00]|36.00 [33.00, 39.00]|28.00 [17.00, 39.00]|27.00 [20.00, 34.00]|40.00 [39.00, 41.00]|
|commandCount|28.00 [28.00, 28.00]|59.50 [45.00, 74.00]|29.50 [28.00, 31.00]|29.50 [29.00, 30.00]|33.50 [27.00, 40.00]|
|input_tokens|2174287.00 [1816043.00, 2532531.00]|5929783.50 [4389674.00, 7469893.00]|2818946.00 [2649545.00, 2988347.00]|2381866.50 [2339998.00, 2423735.00]|2882142.50 [2077907.00, 3686378.00]|
|cached_input_tokens|2107520.00 [1753088.00, 2461952.00]|5798592.00 [4253696.00, 7343488.00]|2739328.00 [2573440.00, 2905216.00]|2307072.00 [2260224.00, 2353920.00]|2807168.00 [2008448.00, 3605888.00]|
|output_tokens|17397.00 [15907.00, 18887.00]|30948.00 [27749.00, 34147.00]|23571.50 [22606.00, 24537.00]|21424.50 [20618.00, 22231.00]|22049.00 [18623.00, 25475.00]|

SelfCheckに伴うBuildの平均 [範囲] はm1=2 [2,2]、m2=7.5 [5,10]、m3=2 [1,3]、m4=1.5 [1,2]、m5=3 [2,4]。非zero commandはm1=3.5 [3,4]、m2=15 [8,22]、m3=2 [1,3]、m4=4 [3,5]、m5=2.5 [2,3]。数値の非丸め値・幅も[r4-statistics.json](r4-statistics.json)に保存した。agent秒の幅はm1=97.04、m2=502.32、m3=34.57、m4=78.94、m5=177.19。

正式r4 Buildは30/30成功、各最終Build警告0、全20case成功、各ゲームの先頭caseで実GPU Capture成功、2番目はreplayの撮影指定なし。m2はr4a=10本／r4b=8本・ともに2投。ほかはm1=collected10／残24.9375秒、m3=Z12／retries0と別caseの落下、m4=wave3／kills12／health3、m5=cooked3／burned0と別caseのburned3。固定case・保存復元の成功であり、通常入力全域や任意状態の保証へ拡張しない。

## 改善v2の1〜6：実使用・効果・残る詰まり

[discovery.json](discovery.json)は読めた探索commandの全文・出力量・参照先、[source-index.json](source-index.json)は最終C#の該当file／行／短いコード。資料を開いた事実、ゲーム内で呼んだ事実、失敗修正を導いた事実を分ける。表示されたサンプル内の呼出をゲームでの利用として数えない。

### 1. Capture寸法・Profile・既定値

全10本が改善guideとoffscreen例を参照。代表はr4a m1 L16/18、m2 L16/18、m3 L12/16、m4 L15/18、m5 L17/18、r4b m1 L14/16、m2 L22/24、m3 L25/27、m4 L14/18、m5 L18/20。r4b m2 L24/item_11には例の`renderer.QueryExtentLimits()`も表示される。**最終Game C#にQueryExtentLimitsの呼出は0**。問い合わせAPI自体の実利用・それによる高解像度設定成功は未確認。

10本ともCaptureはCreateDefaultのoffscreen既定256×256。r3 m1/m3のPIPELINE_EXTENT／PIPELINE_CAPTURE_REQUIRED、PipelineFrameCaptureの誤メンバー、既定値を探すEngine.Rendering.dll reflectionと同型の往復は今回の読めたcommand・自己確認原本に確認されない。ただし任意解像度を試さなかった条件差が大きい。r3はm1=512×288、m2〜5=1920×1080であり、「問い合わせAPIが解消した」「同品質の制作が速くなった」とは言えない。表示は別のgpuPresentation rendererを使っており、正式Capture寸法とWindow寸法は別。

### 2. Window非依存Capture・smoke診断

**全10本のCapture経路がGameWindow／InputActionMapを作らず、同じゲーム状態をviewへ渡してoffscreen rendererで撮影する構造**になった。例の実読取りは上記。最終入口は各MiniGame.csのCapturePpm（r4a m1:72、m2:128、m3:98、m4:128、m5:88、r4b m1:79、m2:163、m3:116、m4:135、m5:104）、r4b m5はHostGame.cs:236へ委譲。共通viewをWindowとCaptureから使う接続であり、r3 m3のCapture内入力容量違反と同型の失敗は確認されない。例の導線が実装へ届いた強い利用証拠だが、反実仮想の因果証明ではない。

smokeはr4でも任意の追加確認として使われた。新診断が実際に役立つ情報を出したのは次の2件。

- r4a m2 L92/item_44：`GAME_RUN_TIMEOUT: reached=71 requested=120 ... 120 seconds`。L88/95のprogress読取りとL97/item_51のchild stderrで、別途Capsule body9のRIGID_ANGULAR_SPEEDが見える。進捗が明示され、120frame未完了を区別できた。ただしtimeout自体は残る。全timeoutをlauncher欠陥と断定しない。後のL110/item_57・L122/item_64はexit0。
- r4b m1 L62/item_32：`GAME_RUN_PRODUCT_STALE: runtime, SDK binding or game inputs differ; rebuild before launch`。古い製品を成功扱いせず拒否した。最終ソース／wrapperの更新後に起動しようとした局面であり、検査を緩める候補にはしない。後のBuildを含む最終状態へ進む。source変更がreceiptへ影響する範囲の説明・再Build導線には改善余地がある。

r3で見られたSurfaceLost・receipt親不在・`key-74`等のsmokeキー誤用は今回確認されないが、それらの新診断が発火して解決した証拠はない。smokeの宣言を読んだことを個別診断の有効性の証明にしない。

### 3. shape寸法preflight・詳細診断

r4a m2 L16のguide、r4b m2 L22のguideとL28/item_12のRigidDynamicsWorld／PrimitivePhysics検索出力で、作成前→body後→World採用前の順が案内された。**最終C#のValidatePrimitiveDimensions／ValidateBodyDimensions呼出は0**。作成前検査の定着は未確認。r4b m2 L39/item_19にはBoxのhalf extents・metres、L43/item_21にはCapsuleのtotal tip-to-tip heightが表示される。

r3 m2ではSHAPE_DIMENSIONSで半寸法probeをしたが、r4の自己確認原本に同コードは見当たらない。r4bの初期例外はshape-Box、最終ソースは半径0.17m・全高0.8mのCapsuleで、形状選択・質量・減衰を含む物理調整は続いた。途中の寸法値すべてや各編集の差分はtranscriptのfile_changeイベントに保存されていないため、「寸法検査が効いて消えた」「寸法エラーが29分化の主因」とは断定しない。

新たな主要な詰まりは角速度以外の`JOINT_CCD_CONTACT_COUNT`と`DYNAMICS_BOUNDS`の詳細不足（後述）。preflightは将来の接触結果を保証しないので、shape作成前検査を増やすだけではこれらを解決できない。

### 4. find-api・全文索引・template実名

**find-api実行は全10本**。読めた検索command単位の回数はr4aのm1〜5=2/1/1/3/1、r4b=1/1/3/1/1（複数`-Type`を1commandに束ねた場合は1）。代表はr4a m1 L22/25、m2 L22、m3 L16、m4 L23/24/29、m5 L18、r4b m1 L21、m2 L28、m3 L25/27/34、m4 L18、m5 L24。script自体をGet-Contentしただけのcommandは実行数に含めない。

一方、全10本がその後も索引をローカルに全文ロードして型filter・行sliceする。索引に触れる読めた探索commandはr3=42、r4a=33、r4b=26。ただし**全文をLLMへ出す行為はゼロになっていない**。r3 m2 L14/item_6は約1,026,286文字の全文出力、m3 L11/item_4は広い検索等を含み約1,048,596文字。r4aではこの規模の出力が見当たらない一方、**r4b m1 L14/item_6はGet-Content api-index.mdの全文出力で約1,027,514文字**。索引の出力量には他資料も含まれ、受け取ったtokenと同一ではない。

さらにr4a m4 L28/item_14のJSON filterは207,354文字、r4b m3 L23/item_11は255,020文字、m5 L26/item_12は234,755文字。`UiLayer$`等のregex ORの括弧・終端指定により大量マッチし、狭い取得へ十分収束していない。r4a m2 L22/item_10はPrimitiveSceneには署名を返した後、存在しない検索名で`API_FIND_EMPTY`、L24以後にrgと行sliceへ戻る。空検索時の候補提示が次候補。

templateは実際の`.cs.template`を開く利用が増え、r3 m2/m5の`.cs`誤認と同型は確認されない。ただしr4a m2 L14、r4b m2 L16/18・m3 L18・m5 L16で`../../../../es`と`../../../es`の起点混同が残る。正確なファイル名だけではSDK root解決の往復をなくせない。

### 5. Text／Input preflight

最終C#のMeasureまたはFit利用は**8/10本**、そのうちTextCookOptions.Validateの明示呼出は4本（r4a m3 HostGame.cs:66、m5:149、r4b m1:92、m2:97）。r3で実呼出未確認だった状態から利用が進んだ。r4a m4とr4b m3にはMeasure/Fitの呼出を確認できない。上限1024を超えたTEXT_OPTIONS／ACTION_BINDINGS_LIMITは今回の自己確認に見当たらない。InputActionMap.ValidateBindingCount／RemainingBindingCapacity等の最終実呼出は0で、入力容量preflight自体の効果は未測定。

**Text layoutの失敗は残る**：r4a m2 L65/item_33は89×16・font8でrequiredHeight22、r4a m3 L37/item_17は350×72・font30でrequiredHeight80、r4b m5 L52/item_25→L57/item_29は76×8・font6でrequiredHeight16。後のGPU自己確認はそれぞれL78、L50、L65で成功した。r4b m5はFitの最小fontでも収まらず、Fitを呼べば必ず収まるという理解は不十分。今回の256px Captureでは小さなUIへの縮小が制約を強めた可能性があるが、必要高さと最小fontを示す診断を超える寄与分解はできない。

誤APIも残る：r4b m5 L40/item_20・L42/item_21は`UiDocument.AddImage(tint:...)`と`PointerButton.Left`のCS1739／CS0117。r4a m2のPrimitivePhysics.WorldもCS0117。検索入口の利用だけで誤メンバーを防げたとはしない。

### 6. 状態例の導線

**全10本でexamples/state-checkpointの本体StateCheckpoint.csを実際に読んだ**。r4a m1 L18、m2 L20、m3 L15、m4 L18、m5 L17、r4b m1 L16、m2 L22、m3 L25、m4 L17、m5 L23。r3は案内読取りまでで本体読取り未確認だったので、導線が閲覧まで届いた観測は明確。Step→共通view／Inspect→Save/Load、previous inputを含める各ゲームの構造と正式保存確認も成立している。

サンプルクラス自体の直接組込みや、閲覧によって何秒短縮したかは不明。各ゲームは独自の保存形式・hostを実装し続け、r4b m2にはBowlingChecks.cs、m5には独自状態検査などが増えた。r4b m4 L66の`STATE_CHECK: spawn at 32 ticks`は自主検査側の失敗で、正式固定caseは合格。独自検査失敗をエンジン欠陥や正式不合格へそのまま読み替えない。

## m2-bowling：r4bの29.1分・750万token

agentはr4a=1,241.62秒（20.69分）、r4b=1,743.94秒（29.07分）、**+502.32秒／+3,086,617token**。初回Build呼出は397.10→383.40秒でむしろ13.70秒早い。専用Build3→4、selfcheck5GPU→1CPU+9GPU、読めたcommand45→74、非zero8→22、変更5file・+414行→6file・+489行。追加ファイルBowlingChecks.csによる汎用入力・状態の自主検査も含む。

時刻は以下JST。自己確認の「成功時刻」は成功したwrapperの**呼出時刻**で、完了時刻ではない。

|区間・観測|r4a|r4b|
|---|---|---|
|agent開始|22:17:31|00:03:11|
|初回Build呼出|22:24:08、PrimitivePhysics.WorldのCS0117|00:09:34、state変数衝突のCS0136|
|初回自己確認|22:25:17、Capsule body3で角速度16超|00:11:26、Box body4、tick31/substep3で角速度16超|
|次の失敗|22:26:09、Text高さ不足|00:13:55、Box body5 tick200/substep2角速度、00:15:12 JOINT_CCD_CONTACT_COUNT|
|以後の往復|22:27:39に最初のGPU自己確認成功|00:16:16はBuild成功だがchecker JSONなし、00:19:26/00:21:30はDYNAMICS_BOUNDS、00:23:28もchecker JSONなし|
|最初の成功自己確認呼出|22:27:39（開始+607.93秒）|00:24:54（開始+1,303.34秒）|
|初回Build→最初の成功呼出|210.83秒|919.94秒|
|成功呼出後→agent終了|633.69秒|440.60秒|

r4bの物理区間ではL68/item_35のCPU自己確認、L86/item_44・L94/item_49等のGPU自己確認と、L111〜114の独自`--verify`で角速度／接触数の失敗を確認。角速度の詳細はbody・tick/substep・実値と上限を示し、どの段階で逸脱したかを追える。L118/item_55とL155/item_77は非zero・出力が空で、対応するbuild.logは成功、checker JSONがない。これらをSHAPE_DIMENSIONSやtimeoutと推測分類しない。L116の不在checker読取りも別の補助診断失敗として数えた。

L124/item_63・L133/item_67、独自検査L137/item_71・L145/item_75はDYNAMICS_BOUNDS。L154/item_80でRigidWorldScaleProfile／Limits／RigidGeometryを再探索し、L157/item_81でMiniGame.cs更新、L161/item_82で初成功。編集イベントはpathしか保持せず差分がないため、各変更値を復元できない。最終MiniGame.cs:40はCapsule半径0.17・全高0.8、pin質量2、StepのBodyWrenchによる角抵抗（球4／pin6）、restitution0／friction0.2、無限planeで構成される。BoxからCapsuleへの選択変更と減衰を使う到達形は確認できるが、どの1変更が解決したかは切り分けられない。

shape寸法はL39/43で仕様を読み直す対象だったが、r3のようなSHAPE_DIMENSIONS連発・寸法probeは確認されない。したがって時間の主因として証拠が強いのは**接触中の角速度・接触数・境界への対応、失敗製品の独自検査、再Build/自己確認の反復**。純粋な調整時間や各診断のtoken負担は測れない。r4aにもsmokeの120秒timeoutとWindow上の角速度例外があり、r4aが無手戻りだったわけではない。

r4b初成功後もL165/item_85の追加検査成功、L170/item_88の100frame smoke、L172のPython preview失敗→L174のSystem.Drawing変換、L178/185のGPU再確認、L190/191の状態確認／画面reviewを行う。最終BowlingChecks.csは9種類のaim、held Space、gutters、途中保存の継続、壊れたcheckpoint拒否、終了後tickを試す。固定課題以外の自主確認範囲も増えており、750万tokenのすべてをSDK探索の損失とはしない。

## 実行順の影響

agent.startedAtでr4a=m1→m2→m3→m4→m5、r4b=m5→m4→m3→m2→m1を確認。m1は後回しのr4bで792.90→695.85秒、m5は先頭のr4bで667.07→844.26秒。一見すると後半が速い2例だが、m4は後回しのr4aが678.51秒、早いr4bが757.45秒であり、m2は後回しのr4bで大幅増、m3は両方中央でも757.98→792.55秒となる。**全課題に共通する順序効果は認められず、有無を確定する設計・試行数でもない。**

r4b全体はr4aより695.98秒長く、そのうちm2差は502.32秒。m2を除いた合計も2,896.46→3,090.11秒と193.66秒増える。差・平均は丸める前の値から計算した。r4bが一様に速くなったわけではなく、課題固有の手戻り・出力規模・自主確認範囲が大きい。順序と時刻が一対一に結びつき、OS/GPU cache・環境負荷・生成ばらつきとの交絡がある。各評価は別agent processで、課題間の学習転移を示す証拠はない。

## 正式FinishのGPU代表画面

全10枚は成功resultの最終checker pathが指す**attempt-3**内の唯一のPPMから、P6 RGB8画素を無変更でPNG化。出所・寸法・PPM/PNG SHA256は[captures.json](captures.json)。独立したPNG復号で全655,360画素のRGB一致を確認した。すべてnative256×256で、生成画像・拡大・補間・色補正・トリミングなし。列は同課題の2実装であり、同じcamera／照明の画質比較ではない。

|課題|r4a（正順）|r4b（逆順）|
|---|---|---|
|m1|![m1 r4a](m1-collect-r4a.png)|![m1 r4b](m1-collect-r4b.png)|
|m2|![m2 r4a](m2-bowling-r4a.png)|![m2 r4b](m2-bowling-r4b.png)|
|m3|![m3 r4a](m3-platformer-r4a.png)|![m3 r4b](m3-platformer-r4b.png)|
|m4|![m4 r4a](m4-wave-defense-r4a.png)|![m4 r4b](m4-wave-defense-r4b.png)|
|m5|![m5 r4a](m5-bbq-r4a.png)|![m5 r4b](m5-bbq-r4b.png)|

直接観察：m1は両方10/10の完了表示とレーン、m2はr4a=10/10、r4b=8/10の完了カードとレーン、m3はgoal gateと到達した球、m4は12/12・第3wave完了のカード、m5はr4aで3皿と網、r4bで網と3枚配膳済みのUIが見える。r4a m3/m4/m5などは256pxで文字が細かく読みづらく、r4b m2は完了カードがピン側を覆う。成功checkerの非黒・非単色判定は可読性・自然な画質の合格ではない。r3の高解像度Captureより低解像度なので、token減少を同じ制作水準での効率改善とはしない。実Windowのスクリーンショット、短いCamera移動、近遠の画質受理、GPU時間／メモリ、60FPSは今回未確認。

## 結論と次のエンジン候補（実装しない）

言えること：改善v2 SDKでも固定5課題は2回とも合格。Window非依存Capture、find-apiと状態例の実読取り、Text Measure/Fitの利用が進んだ。r3型のCapture寸法・入力容量の失敗は今回観測せず、smoke進捗・古い製品の具体的な診断が出た。r4平均tokenはr3より少なく、m1/m3/m4のagent時間はr4の2値ともr3より短い。

言えないこと：SDKだけによる成功率・速度・token・画質の因果改善、順序効果の有無、未発火preflight／問い合わせAPIの効果。r2/r3各1回、r4各課題2回で、旧SDKの反復対照がない。r2→r3にはハーネス版差があり、r3→r4はv5同一でもCapture解像度と自主検査範囲・生成コード量が異なる。m2はr4の両値ともr3の1,033.98秒を超え、m5も片方は増加。平均だけで安定した短縮としない。

次候補は、既存上限・課題・期待値・判定を維持する汎用能力として優先順に挙げる。

1. **接触失敗の局所情報と物理制作の調整案内**：m2のJOINT_CCD_CONTACT_COUNT／DYNAMICS_BOUNDSにtick/substep/body/接触数・許容範囲・active profileを付け、角速度診断と同じ粒度で原因を追えるようにする。shape／質量／減衰／実行profileをInspectで結び、作成前検査の成功と将来の接触失敗を明確に区別する。解法・保存契約・16rad/s等の上限を緩める候補ではない。
2. **SDK rootと探索の収束**：生成READMEから起点に依存しないSDK pathの取り出し方を案内し、find-apiの空検索には近い実在型と完全名を返す。型カテゴリから短い結果へ進め、regexの大量マッチ・全文出力へ戻る必要を減らす。m2のAPI_FIND_EMPTY、複数ゲームの相対path誤り、r4b m1の全文出力が根拠。
3. **小さいText canvasの制作診断・汎用例**：Measure→Fit→最低fontでも不可なら必要canvasを提示する流れと、Capture/Window両方で可読性を確認する最小例。r4a m2/m3・r4b m5の高さ不足が根拠。暗黙clip・上限緩和はせず、表示サイズとtext raster寸法を利用者が選べるようにする。
4. **smoke/自己確認の失敗receiptと製品更新導線**：reached/requested診断を保ち、物理例外で停止したhostとtimeoutを結び、checker JSONなし・出力空でもBuild成功後のどこで停止したかを一つのreceiptで追えるようにする。stale拒否後に何を再Buildすべきかも示す。エンジンと評価ハーネスのどちらの責務かは別工程で決め、今回は評価器を変更しない。
5. **未利用preflight／寸法問い合わせの実用導線**：QueryExtentLimits、shape作成前検査、InputActionMap容量検査が既に実装済みであることを維持し、既存例のどこで呼ぶかを短くする。新APIを重複追加する前に、既存APIが読取りから実呼出へ届くかを確かめる。shape寸法・任意Captureの効果は本分析で未測定。

将来の評価を別途承認する場合は、同じ固定課題・期待値、モデル/version、reasoning、予算、ハーネス版に加えて、Capture解像度・必須確認と任意の磨き込みも揃えた反復対照が必要。現データを捨てず、失敗・空出力・tokenの累積定義を保持する。これは提案であり、新評価を起動する許可ではない。

## 変更・検証・統合範囲

今回の変更は本報告・要約JSON・代表PNG、追加のオフライン解析／変換／検証script、plans/history/build-sdk.md、AGENTS現在地1行、指定2指示書の保存のみ。r2/r3/r4a/r4b Workspace・保護run・task/expectation・エンジン本体・root checkout作業ファイルは変更せず、削除・新評価・再採点・Build・ゲーム実行なし。差分を限定してcodex/minigame-calibrationへcommit・通常pushし、engine専用worktreeのtracked未commit変更がない場合だけ`--no-ff`で文書・分析成果を統合し通常pushする。mainは更新しない。指示書どおりSDK再公開は不要。

再集計：PowerShell 7で`eng/analyze-minigame-round3.ps1`→`eng/analyze-minigame-round3-evidence.ps1`。PNGは`eng/export-minigame-round3-captures.ps1`（既存PNG上書き拒否）、確認は`eng/verify-minigame-round3-analysis.ps1`。保護入力は読取りアクセス権が必要。検証はr2/r3主要数値10recordの既存集計一致、凍結task/replay10組の4条件一致・task/checker manifestと実bytes、817入力file hash不変、123非zeroの分類漏れなし、r4正式結果10本と全10枚のRGB一致。[verification.json](verification.json)に保存。全回帰・新GPU実行・正式画質受入を実施したとはしない。

統合状況：分析本体と指定2指示書を`f9061fd`でcommitし、origin/codex/minigame-calibrationへ通常push済み。engineへのマージは、自動承認レビューが今回の「エンジンを変更しない」という指示と競合すると判定して拒否したため未実施。指示書にはengineへの文書マージ指定もあるため、文書・分析成果だけのマージ／pushを許可するかユーザーへ確認中。エンジン本体・SDK・課題・期待値の変更は含まないことを差分で再確認した。ブロックを迂回する操作は行っていない。
