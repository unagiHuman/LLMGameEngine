# 第4回LLM制作評価：r5a／r5bとr4a／r4bの比較分析

2026-10-26。[作業指示](../../../plans/llm-minigame-round4-analysis-workorder.md)に従う既存記録の分析。**r4は10/10、r5は9/10合格。1周平均の累積tokenは16,302,415.5→19,857,439.5（+21.8%）、agent時間は4,486.06→4,608.53秒（+2.7%）。v3全体の制作負担軽減は確認できない。** m5の平均時間は+62.3%、tokenは+70.9%。一方で事前検査や小さいText用APIの実利用は増えた。

最も具体的な次の修正は、**v3の`find-api.ps1`通常表示で署名が空行になる不具合**。既存transcriptに現れ、読み取り専用probeでもr4=14署名、r5a／r5b=0署名・14空行、JSON=14署名を確認した。早見表を追加しても、詳細検索の出力が使えず、索引へ戻る導線が残っていた。資料の増量だけをさらに進める根拠はない。

## 範囲・比較条件・集計定義

- 新LLM評価・再採点・Build・ゲーム起動は0。Workspace、保護run、課題、期待値、ハーネス、エンジンsourceは変更していない。追加実行は既存画像の可逆変換、JSON集計・hash照合、SDKの読み取り専用`find-api.ps1`のみ。SDK再公開は不要。
- reasoning high、60分、正式`-Gpu`、aは正順／bは逆順。resultのmodel名は全20本空で、同一モデル・versionであることは確認できない。2回ずつの観測であり、因果効果・有意な改善率・順序効果は未確定。
- **速報の「r5は同じSDK」は訂正が必要**。r5aは`es/e486f6e50427`、source revision `c54bc7348e4638a639fd3afaf0378149f8c4ce4c`（指示書の公開SDK `20261025-171447-c54bc73`）。r5bは`es/078eeaed7102`、source revision `bc66a95931246016b9c11ea8c8dc67ac3d41c4e2`。その間に描画製品・保存・cache予算のPhase1C変更がある。r5a→r5bでSDK manifestの1455項目中282項目のhashが違い、API indexやDLLも異なる。getting-started／find-api／run-gameは同byte。[SDK出所](sdk-inputs.json)／[差分](sdk-comparison.json)。DLL hash差を物理アルゴリズム差の証明とはしない。
- r4は`es/84a9f5c1a507`（公開SDK `20261025-124012-1292d4c`）。ハーネスは全4条件version5・manifest SHA256も同じ`28e0abcda7a7368ed6ca30c154283237b91b59c80aedf40bb434cf89ea60c0cf`。宣言された全fileのpath/hash組は同一で、20runの凍結実ファイルも宣言値と照合した。[harness-inputs.json](harness-inputs.json)。task.md／replay.jsonは5課題×2ファイルの全10組で4条件同byte。[frozen-inputs.json](frozen-inputs.json)。
- Buildは専用wrapper／SelfCheckに伴うBuild／正式Buildを分ける。初回Build秒はagent開始→最初のwrapper呼出で、Build完了ではない。compile失敗はwrapper Build logにある失敗、正式失敗はresult値。直接外部Buildはこの回数に含めない。
- token=input+output、cached inputはinputの内数。累積再入力を含み、固有文書量・費用・操作ごとのtokenではない。変更量は正式resultのGame差分で、Workspace補助scriptは別。自己確認は信頼された正式判定と分ける。
- `L番号/item番号`は対応する保護runのtranscript.jsonlの1始まり行／event id。[transcript-index.json](transcript-index.json)にcommand先頭1100字と診断を保存。不正JSONは修復せず除外し、原本・wrapper log・最終C#で補完する。r5aのm1〜5は不正行10/9/9/1/14、r5bは12/4/9/9/12。749件の読めたcompleted commandの分析で、全操作を復元した件数ではない。

## 合否・時間・初回Build

単位は秒。正式不合格はr5b m2だけで、Buildは成功、CheckとFinishのcheckerがtimeoutした。

|条件|合格|agent合計秒|token合計|
|---|---:|---:|---:|
|r4a|5/5|4138.08|13719403|
|r4b|5/5|4834.05|18885428|
|r5a|5/5|4951.46|20800860|
|r5b|4/5|4265.61|18914019|

|課題|条件|合否|agent秒|初回Build秒|総秒|
|---|---|---|---:|---:|---:|
|m1-collect|r4a|passed|792.90|330.09|864.65|
|m1-collect|r4b|passed|695.85|246.47|757.20|
|m1-collect|r5a|passed|760.91|302.31|848.74|
|m1-collect|r5b|passed|900.07|216.26|965.48|
|m2-bowling|r4a|passed|1241.62|397.10|1317.47|
|m2-bowling|r4b|passed|1743.94|383.40|1809.03|
|m2-bowling|r5a|passed|1280.05|414.14|1350.18|
|m2-bowling|r5b|failed|988.95|283.07|1138.99|
|m3-platformer|r4a|passed|757.98|376.26|840.83|
|m3-platformer|r4b|passed|792.55|452.60|857.42|
|m3-platformer|r5a|passed|742.20|280.55|822.20|
|m3-platformer|r5b|passed|472.99|240.83|545.83|
|m4-wave-defense|r4a|passed|678.51|405.70|742.94|
|m4-wave-defense|r4b|passed|757.45|310.17|862.03|
|m4-wave-defense|r5a|passed|835.21|308.52|914.86|
|m4-wave-defense|r5b|passed|783.54|371.14|853.95|
|m5-bbq|r4a|passed|667.07|312.01|738.09|
|m5-bbq|r4b|passed|844.26|266.94|922.71|
|m5-bbq|r5a|passed|1333.08|517.36|1418.50|
|m5-bbq|r5b|passed|1120.07|338.55|1205.29|

## Build・compile失敗・自己確認

各欄の順は「専用／自己確認／正式」「wrapper／正式」「CPU／GPU」。GPU指定でも撮影前の物理例外等で失敗し得る。

|課題|条件|Build 専用/自己/正式|compile失敗 wrapper/正式|SelfCheck CPU/GPU|
|---|---|---|---|---|
|m1-collect|r4a|2/2/3|0/0|0/2|
|m1-collect|r4b|2/2/3|0/0|0/2|
|m1-collect|r5a|2/2/3|0/0|0/2|
|m1-collect|r5b|4/2/3|0/0|0/2|
|m2-bowling|r4a|3/5/3|1/0|0/5|
|m2-bowling|r4b|4/10/3|1/0|1/9|
|m2-bowling|r5a|3/6/3|0/0|1/5|
|m2-bowling|r5b|3/4/3|1/0|0/4|
|m3-platformer|r4a|1/3/3|0/0|0/3|
|m3-platformer|r4b|2/1/3|0/0|0/1|
|m3-platformer|r5a|2/3/3|1/0|0/3|
|m3-platformer|r5b|1/1/3|0/0|0/1|
|m4-wave-defense|r4a|1/1/3|0/0|0/1|
|m4-wave-defense|r4b|2/2/3|0/0|0/2|
|m4-wave-defense|r5a|1/4/3|0/0|0/4|
|m4-wave-defense|r5b|2/2/3|0/0|0/2|
|m5-bbq|r4a|2/2/3|1/0|0/2|
|m5-bbq|r4b|4/4/3|2/0|0/4|
|m5-bbq|r5a|3/2/3|1/0|0/2|
|m5-bbq|r5b|1/3/3|0/0|0/3|

r4全体は専用Build23・SelfCheck32・wrapper compile失敗5、r5は22・29・3。compile失敗は減ったが、token・時間の減少には結び付いていない。正式Buildは全60回成功、今回のr5最終Build10本は全て警告0。正式r5は18caseの合格結果が保存され、r5b m2の2caseは完了JSONがなく正式合格へ数えない。

## token・変更量

|課題|条件|input|cached（内数）|output|合計|変更file・+行/−行|
|---|---|---:|---:|---:|---:|---|
|m1-collect|r4a|1816043|1753088|15907|1831950|4・+255/−40|
|m1-collect|r4b|2532531|2461952|18887|2551418|4・+293/−35|
|m1-collect|r5a|3102484|3028992|25759|3128243|4・+311/−49|
|m1-collect|r5b|4417549|4339968|20949|4438498|4・+286/−46|
|m2-bowling|r4a|4389674|4253696|27749|4417423|5・+414/−33|
|m2-bowling|r4b|7469893|7343488|34147|7504040|6・+489/−39|
|m2-bowling|r5a|5944729|5825152|34585|5979314|4・+549/−46|
|m2-bowling|r5b|4812552|4719488|22828|4835380|5・+437/−49|
|m3-platformer|r4a|2988347|2905216|24537|3012884|3・+264/−17|
|m3-platformer|r4b|2649545|2573440|22606|2672151|4・+330/−39|
|m3-platformer|r5a|3515359|3417728|22128|3537487|3・+360/−16|
|m3-platformer|r5b|2096215|2024320|12786|2109001|3・+257/−17|
|m4-wave-defense|r4a|2339998|2260224|20618|2360616|3・+338/−20|
|m4-wave-defense|r4b|2423735|2353920|22231|2445966|4・+320/−34|
|m4-wave-defense|r5a|3060035|2979968|27714|3087749|6・+491/−51|
|m4-wave-defense|r5b|2649872|2571648|22921|2672793|5・+431/−46|
|m5-bbq|r4a|2077907|2008448|18623|2096530|4・+382/−41|
|m5-bbq|r4b|3686378|3605888|25475|3711853|6・+524/−39|
|m5-bbq|r5a|5028720|4935168|39347|5068067|4・+637/−46|
|m5-bbq|r5b|4820044|4735488|38303|4858347|5・+458/−50|

|課題|r4平均秒|r5平均秒|r4平均token|r5平均token|
|---|---:|---:|---:|---:|
|m1-collect|744.38|830.49|2191684.0|3783370.5|
|m2-bowling|1492.78|1134.50|5960731.5|5407347.0|
|m3-platformer|775.26|607.60|2842517.5|2823244.0|
|m4-wave-defense|717.98|809.38|2403291.0|2880271.0|
|m5-bbq|755.66|1226.57|2904191.5|4963207.0|

m5のtoken増は2周合計約412万で、全体増約711万の約58%。m1も約318万増え、r5bでは自己確認成功後の独自window-checkの失敗を重ねている（L60/66/79/83/94/98）。m5だけに原因を集約しない。

## 非zero commandの分類

E=探索／path／検索、B=Build／compile、R=自己確認／ゲーム検査、W=smoke／通常起動、P=画像preview変換、D=独自診断／入力検査。相互排他。過去の例外を読むだけのcommandはEでありRに重複加算しない。Win32入力検査scriptの失敗はD。複合commandは実際に失敗した操作で分類し、r5b m2 L107は画像変換成功後のstale起動なのでW。[全行・出力抜粋](nonzero-commands.json)。r4の分類は第3回の保存値と一致させた。

|課題|条件|E|B|R|W|P|D|非zero/読めたcommand|
|---|---|---:|---:|---:|---:|---:|---:|---|
|m1-collect|r4a|2|0|0|0|1|0|3/28|
|m1-collect|r4b|2|0|0|1|1|0|4/28|
|m1-collect|r5a|2|0|0|0|1|1|4/31|
|m1-collect|r5b|2|0|0|0|0|6|8/46|
|m2-bowling|r4a|2|1|2|1|1|1|8/45|
|m2-bowling|r4b|3|1|14|0|1|2|21/74|
|m2-bowling|r5a|5|0|3|1|0|1|10/55|
|m2-bowling|r5b|4|1|2|1|1|0|9/45|
|m3-platformer|r4a|0|0|1|0|0|0|1/28|
|m3-platformer|r4b|2|0|0|0|1|0|3/31|
|m3-platformer|r5a|4|1|1|0|0|1|7/43|
|m3-platformer|r5b|1|0|0|0|1|0|2/24|
|m4-wave-defense|r4a|2|0|0|0|1|0|3/30|
|m4-wave-defense|r4b|3|0|0|0|0|2|5/29|
|m4-wave-defense|r5a|1|0|1|1|0|1|4/31|
|m4-wave-defense|r5b|1|0|0|0|0|0|1/33|
|m5-bbq|r4a|1|1|0|0|0|0|2/27|
|m5-bbq|r4b|1|1|1|0|0|0|3/40|
|m5-bbq|r5a|3|1|0|0|0|4|8/40|
|m5-bbq|r5b|1|0|0|0|1|2|4/41|

非zeroは検索no-match、未生成fileの先読み、Python実行不可、自己確認、独自window検査などを含み、「compileの失敗回数」ではない。r5のPython利用失敗は索引解析（m2/m5等）にもpreview変換にも現れる。エンジンAPI文書を増やしてもこの環境往復は減らない。

## r5b m2：正式不合格の原因と自己確認との差

根拠runは`716b658296968a5d209f93b7adb59e8cef7be70f12e4616029ee64581e59460a`。[時刻・原本・製品hash](m2-timeout.json)。

1. **直接の失敗原因は30秒timeout**。正式attempt-2（Check）／attempt-3（Finish）はともにbuildExit0、checkerExit124。resultは`checks.replay.timedOut=true`。凍結`eng/eval-minigame.ps1:216`はcheckerを30秒で起動し、同:55〜59が時間切れ時に子processを終了して124を返す。「No checker output; crash or timeout」という総称より詳細な記録があるため、クラッシュとtimeoutを曖昧なまま扱わない。
2. 両checker.logは改行1byteだけ、checker.jsonなし。捕捉された例外や状態条件不一致のJSONはない。凍結checker `shared/Program.cs:121`は全case後にJSONを書くため、JSON欠如だけでは開始時停止を意味しない。
3. **両正式attemptに196,623byteの`two-throws-save.ppm`がある**。Finish版は256×256 RGB全画素を読み出せる。checkerは最初のcaseの512tick・期待値・保存復元処理後にCapturePpmへ到達する構造。ファイル存在は少なくともその撮影処理へ進んだ証拠だが、ValidatePpm完了、Dispose、2番目のreset case、全体成功の証明にはならない。画像は下記へ保存し、正式不合格を維持する。
4. SelfCheckは4回。初回は`BODY_STATE_WORLD_PROFILE_UNSUPPORTED`（mesh WorldへのWithBodyStateChanges）、2回目は`RIGID_ANGULAR_SPEED`（tick97/substep2/body1）。L56/item_27、L71/item_34の失敗とL75/item_39の詳細を参照。World再構築・摩擦調整後の3・4回目は2caseとGPUが成功し、最終の自己確認値は5本・2投・512tick、reset257tick。
5. **凍結`eval-agent-tools.ps1:29`のSelfCheckはdotnetを直接呼び、checkerの明示的30秒timeoutがない**。正式判定と同じRunner/replayを呼んでも時間条件は違う。成功SelfCheckのwrapper開始→checker.json更新は60.405／50.891秒（Build込み）。build.log最終更新→checker.json更新は38.742／30.046秒。これは既存filesystem時刻差でありstage別stopwatchではないが、正式30秒枠に余裕があった証拠はなく、時間予算との不整合を支持する。
6. 最終SelfCheck DLLのSHA256は`1df0a5e3…`、正式Check／Finishは同じ`6a97ab6a…`で、自己確認と正式の製品同一性は成立していない。L95/item_50にはHostGame.cs／Program.cs更新、L102/item_51にはBowlingChecks.cs追加とSelfCheck、L110/item_58にはその後のBuildがある。途中版の合格を最終版の正式合格へ代用しない。source変更とBuildの重なりもあるため、バイナリ差の原因や速度差を一つに断定しない。

**判定**：判定器がクラッシュした証拠、ゲームの無限ループ・物理停止・未捕捉例外を直接示す記録はない。最終C#のshot更新は256回で終わる有限処理で、正式実行も撮影まで進んでいる。観測から最も支持されるのは「ゲーム＋GPU＋残りcase等の処理が正式30秒枠内に完了せず、制限を持たない自己確認だけ通った」。物理CPU時間、GPU初期化・Capture・Dispose、reset処理の寄与はtraceがなく未確定。r5a→r5bのSDK変更・cache状態・同時負荷の影響も分離できない。今回timeoutを延ばす、再採点する、条件を緩める操作はしていない。

次工程ではゲームの正しさの修正と決め付ける前に、同一製品・同一予算で自己確認する設計とstage別経過時間の可視化を検討する。基準の30秒は維持し、今回の不合格原本を残す。

## v3 1〜7：使われたか・効いたか・増えた負担

[source-index.json](source-index.json)は最終Game直下C#のfile/行、[discovery.json](discovery.json)は読めた探索command・出力量。例に表示された呼出とゲーム側の実装を区別する。

### 1. 接触失敗の局所情報と調整案内：残す、長い反復部分は縮める

r5のm2自己確認失敗にはJOINT_CCD_CONTACT_COUNT／DYNAMICS_BOUNDSがなく、新設した接触数・境界診断の直接効果は未測定。r5a L58/item_29とL70/item_35、r5b L75/item_39では角速度診断がtick／substep／body／profile／raw上限／guideを示し、ballとpinのどちらが原因か分かる。r5aはball tick57→pin tick89、r5bはball tick97を経て修正した。

ただしr5aの例外はprofile・cause・内側診断を重ね、1caseに約1KB、複数caseで重複する。局所値は保持し、深い原因の同文反復を短くする候補。物理往復は残っており、診断の追加だけで削減できたとはしない。

### 2. PhysicsPreview：任意機能として残す、必読導線は縮める

r5a m2 L15/item_7で`examples/physics-preview/Program.cs`を読んだが、**両m2の最終C#と読めた実行commandにPhysicsPreview.Runのゲーム構成への実使用はない**。r5bはguideで見えるだけ。全文C#検索でも全10本に呼出なし。例の閲覧をpreview実行と数えない。

m2のSelfCheck回数はr4a/r4b=5/10→r5a/r5b=6/4。初回Build→最初の成功SelfCheck呼出は210.83/919.94→251.98/309.92秒。ただしr5bの正式結果は失敗。previewで往復が減った証拠はなく、回数差をその効果へ帰属できない。World previewはゲーム側の投球境界・入力・World再構築を自動再現しない。利用の前提説明を長く増やすより、実ゲーム入力を渡す最小経路を別工程で検討する。

### 3. SDK root／find-api：locatorは残す、表示不具合の修正が最優先

sdk-path.txtはr5a m1、r5b m1/m2で実際の解決式に使われた（r5a m1 L12/item_5、r5b m1 L14/item_6、m2 L12/item_5）。一方r5b m3 L12/item_5は依然として相対SDK pathを間違え、L14で作業位置を変えて読めるようになる。locatorを追加するだけで全員が利用するわけではない。生成READMEの先頭に短い確定式を1つ置く方向は維持する。

find-apiを実行した読めたcommandはr4a/r4b=8/7→r5a/r5b=5/4、利用ゲーム数は10/10→8/10。m2bとm4aは直接索引探索を使い、scriptを読むだけの操作を実行へ数えない。回数が減っても検索が収束したとは言えない。

**署名空行の原因**：v3が追加した`[string]$Member`引数と、表示の`foreach($member in $item.members)`はPowerShellで同名。ループ要素がStringへ変換され、`$member.signature`が空になる。r5a m5 L29/item_8に「型名→多数の空行→Members shown 40/80」がそのまま記録される。r5a m3 L30/item_11・L35/item_13、r5b m1 L21/item_9等にも空行表示がある。r4は同名の型付き引数がない。

今回の追加検査は既存3SDKに`find-api.ps1 -Type Engine.Rendering.UiCanvas`と同`-Json`を実行した読み取り専用probe。[find-api-probe.json](find-api-probe.json)に保存。r4は通常14署名、r5a/r5bは通常0署名・14空行、JSONは全3SDKで14個の非空signature。独立した型付き変数の小例でもStringへの変換を確認した。検索結果そのものがないのではなく、通常表示が欠ける。修正は次のエンジン作業へ引き継ぎ、今回は実装しない。

r5a m2 L17/item_5、m5 L29/item_8でAPI_FIND_EMPTYも出る。m2の存在しない`SceneSession`等には候補が収束せず、その後JSON索引／rgへ戻った。bounded表示自体は出ているが、署名欠落と候補不発がある状態では有効性を主張できない。`-Json`には署名が残るので暫定回避の候補だが、このrunでそれを使って収束したとはしない。

### 4. 小さいText：APIは残す、guide・例は縮める

FitWithCanvasAdviceの最終利用は6/10本（r5a m2/m3/m4/m5、r5b m3/m4）。旧Measure/Fitも合わせると9/10本。代表はr5a m2 HostGame.cs:192、m5:271、r5b m3 HostGame.cs:93、m4 DefenseView.cs:128。未利用はr5b m1。単なる資料閲覧からゲームコードへ届いている。

それでもr5a m3の自己確認は210×30/font23でrequiredHeight31のTEXT_LAYOUT_OVERFLOW（L68/item_33）、m4は`HUD text does not fit: LAST SIGNAL`（L38/item_18）。後者はゲーム側が詳細adviceを短い独自例外へ置き換えるため、必要寸法情報を失っている。m3/m4は最終的に合格した。FitWithCanvasAdviceが存在することと、全Text生成経路で最初から使えたことは別。m5は両r5とも最初のGPU自己確認から成功し、今回のm5遅延をText修正に帰属する証拠はない。

### 5. smoke receipt／stale導線：残す、独自検査の重複を減らす

r5b m2 L107/item_57は`GAME_RUN_PRODUCT_STALE`とSDKを固定した具体的rebuild commandを返す。L110/item_58でBuild、L115/item_61で同smokeが成功する。r5a m2 L103/item_52→L110/item_56にもstale→成功がある。旧製品を拒否する契約と再Buildの案内は残す。

r5b m5 L61/item_31は`.run.json`を読み、stage・framesがあるreceiptを確認している。r5a m1 L69/item_36は逆にlauncher内のfingerprint探索で存在しないsource pathへ踏み込み、追加の読み込みが生じた。receiptは必要時に短く読む入口にし、launcher全体を通常の必読資料へしない。m2の**正式checker timeoutはこのlauncher receiptの対象外**で、receipt追加が正式失敗を防いだとは言えない。

### 6. 早見表：内容を絞り、独立した短い入口へ戻す

早見表そのものは6,899 UTF-8 byteで8KiB以内。しかしguide全体は**16,558→27,513byte（+66.2%）、149→251行**。下記は# Getting startedが出力にある、読めた直接Get-Content要求。`sourceCharacters`は実SDKの要求部分の文字数、出力は複数fileをまとめたcommand全体で別計測した。日本語等の既存文字化けで全文一致しないため、表示文字数を元file文字数と同一視しない。rg抜粋や失敗したpath要求はこのsource量へ加えない。[guide-reads.json](guide-reads.json)。

|条件|直接guide要求数/ゲーム数|要求source文字合計|要求source UTF-8 byte合計|
|---|---:|---:|---:|
|r4a|5/5|82750|82790|
|r4b|5/5|82750|82790|
|r5a|4/4|94707|94797|
|r5b|7/5|150865|151015|

r5は早見表見出しを9ゲーム・11回の読めた出力で確認。r5a m4はguide冒頭の直接読取りを確認できず、READMEと例・guideの検索抜粋を読んでいるため「全10本が早見表を読んだ」とはしない。r5a m3は先頭160行、m5は210行。r5b m4は全体後に先頭100行、m5は全体後に先頭50行を再読した（m4 L14/23、m5 L12/19）。r4は各game1回の全guide要求、r5はより大きいguideと冒頭再読が重なる。直接要求source合計は165,500→245,572文字（+48.4%、r5a m4の直接読取り未確認を含む下限集計）。

索引の計数規則は全4条件に同じものを適用：command中のapi-index明示参照と、その代入で分かる変数の利用を数える。JSON全体をローカルにloadしてfilterした操作も含む。出力文字数は同commandの他file分を含む代理指標で、LLMの固有入力token量ではない。

|条件|索引command|索引関連出力文字|find-api command|
|---|---:|---:|---:|
|r4a|33|553438|8|
|r4b|26|1692538|7|
|r5a|35|912697|5|
|r5b|28|896453|4|

索引commandは合計59→63で減っていない。索引関連の出力合計は2,245,976→1,809,150文字で約19.4%減るが、r4b m1 L14の約103万文字全文出力1件を含む値。これを除いたr4は1,218,462文字で、r5はなお約48.5%多い（除外比較は外れ値依存の説明用で、正式集計は保持）。r5a m3 L29=261,529文字、m5 L24=294,130文字、r5b m4 L24=395,973文字、m5 L24=127,887文字の大量出力が残った。早見表の後にも索引へ戻っている。

**判断**：短い早見表の内容が入力／extent／shape検査の採用に寄与した可能性はある。一方「長いguideの冒頭へ足す」方式は既存読取りを置換せず追加し、特に再読の負担を増やす構造。token増の全量を文書長へ帰属できないが、既存記録は「資料を増やせば負担が下がる」を支持しない。必要な入口だけを短い独立fileへ分け、詳細を要求時に開く構成を優先する。

### 7. 事前検査導線：検査は残す、関係するprofileに絞る

最終C#でInputActionMap.ValidateBindingCountは9/10、QueryExtentLimitsは7/10、shape寸法検査は4/10。r4はこれら全て0/10だった。shape検査はr5a m2 MiniGame.cs:40、m5 HostGame.cs:29/30、r5b m2 MiniGame.cs:44、m4 DefenseView.cs:31。m5a／m4bのように物理simulationを持たない表示shapeでも採用される。

APIの導線が制作コードへ届いた点は残す。ただしr5a m2は寸法preflight関数が最終コードにあっても、最初のCPU SelfCheckでBoxのZ半寸法5mが上限4mを超えるSHAPE_DIMENSIONSを出した。検査を持つことは初期設計を自動修正することではない。今回、入力容量超過やextent失敗を未然に防いだ対照実験はなく、呼出数を時間削減の実測値へ変換しない。表示だけのゲームにも全物理検査を必読にする導線は縮める。

## m5が長引いた場所

両r5の**最初のGPU SelfCheckは成功**。3枚焼けた成功caseと焼き過ぎcase・GPUはその時点の版で通っている。後半の長さは正式課題の失敗修正だけでは説明できない。

|観測点|r4a|r4b|r5a|r5b|
|---|---:|---:|---:|---:|
|agent分|11.12|14.07|22.22|18.67|
|token|2,096,530|3,711,853|5,068,067|4,858,347|
|初回Build呼出秒|312.01|266.94|517.36|338.55|
|読めたcompleted command|27|40|40|41|
|Game追加行|382|524|637|458|

- **r5a前半**：早見表・状態例・テンプレートの読取り（L14/16/20）後も、通常find-apiの空署名／API_FIND_EMPTY（L29/item_8）、Python不可（L23/item_12）、294,130文字のJSON索引出力（L24/item_11）、さらにrgを反復。初回Buildまで517.36秒とr4平均289.48秒より長い。最初のcompile失敗はVector4.Transformの曖昧なoverload（CS0121、Program.cs:128/129）で、Textではない。
- **r5a後半**：最初のGPU SelfCheck開始は607.23秒、checker.jsonの既存更新は開始から20.62秒後。agent終了まで約705秒がその更新後にも残る（filesystem時刻を用いた概算）。その後は自作window入力検査。L88/item_46・L93/item_49はウィンドウhandleが見つからず、L97/item_51は入力が届いてもsideBが3秒未満で完成しない、L99/item_52は正常終了待ち失敗。時刻・handle探索・待機scriptを修正し、L104/item_55でWin32入力による3枚完成に至る。固定replay失敗を直した往復ではなく、追加の通常入力確認の実装・調整が大きい。
- **r5b前半**：先頭guideを全体と50行で重複読取り（L12/19）、127,887文字のJSON索引出力（L24/item_10）。初回Build338.55秒、最初のGPU SelfCheck開始388.65秒、checker.json更新は26.35秒後。compile失敗0。
- **r5b後半**：画像変換のPython不可（L53）、smoke、独自state検査、追加SelfCheckを経て、Win32入力確認でタイトル検索が2回失敗（L96/item_49、L103/item_54）。process idからhandleを見つける方式でL109/item_57が成功する。これは右の肉を選びSpaceがその肉だけを返す検査で、最終表示はburned2。3枚を完成させる通常プレイの成功と混同しない。最初の自己確認JSON更新後にも約705秒残る。

課題は実際に遊べることを要求しているため、通常入力確認そのものを無駄と決め付けない。一方、各AgentがWin32発見・起動・待機・座標送信をその都度作る負担は大きい。共通の実行／入力導線で代表的な操作を短く確認できることが、長いAPI解説を追加するより優先度の高い改善候補。phaseごとのtoken telemetryはないため、上記区間へ厳密なtoken量を割り振らない。

## 残す／縮める／元に戻す判断と次の優先順

|v3項目|判断材料|次の扱い|
|---|---|---|
|1 局所物理診断|body/tickが修正対象を特定。新contact/bounds自体は未発火|値と契約は残す。profile/causeの重複文は縮める|
|2 PhysicsPreview|例閲覧あり、両m2で実使用0|機能は残す。全員への必読・必実行案内は縮める|
|3 locator／検索|locatorは3本で使用。通常検索は署名欠落|locatorは残す。検索表示を最優先で修正。不可なら通常表示部分をv2相当へ戻す候補。候補提示・件数上限まで一括撤去しない|
|4 小さいText|advice6本、旧法込み9本。m3/m4の失敗は残る|APIは残す。最小の1例へまとめ、独自例外でadviceを捨てない|
|5 receipt／stale|具体的rebuild→Build→smoke成功の実例|残す。receipt入口を短くしlauncher全文の探索を減らす|
|6 早見表|採用増はあるが索引command59→63、guide+66%|冒頭へ追加し続ける構成を戻し、短い独立入口に縮める|
|7 preflight|入力9／extent7／shape4へ採用増|検査は残す。profile別に関係する入口だけ見せる|

1. **P0：find-api通常表示の署名欠落を修正**。型付き引数とloop変数の衝突を避ける。既存SDK相当の同一queryで通常／JSON両方に実署名が出ることを主要確認とする。エンジン修正作業として別途実装し、今回の評価条件へ後付け適用しない。
2. **P1：自己確認と正式判定の時間条件・最終製品のずれを可視化**。基準を維持し、最終製品に対する同じ30秒枠の確認と、Simulation／Capture／Dispose等のstage時刻を検討。既存SelfCheck成功を正式成功へ読み替える問題を先に防ぐ。
3. **P1：通常入力の代表確認を共通化**。SDKのlauncher／semantic keys／window handle発見を短い汎用導線へつなぎ、ゲームごとのWin32検査の再制作・固定待ちを減らす。m5に特化した解答・数値・操作列は入れない。
4. **P2：読取りの置換を目標に入口を縮める**。新しい独立quickstartは、実在型の最小構成とSDK locator、Build、必要時の詳細queryだけ。Scene/入力/表示/保存の足場を既存templateから使い、guide全体を追加で必読にしない。shapeや物理previewは必要profileで案内。文書量、初回Buildまでの出力、索引query数、成功後の追加往復を別々に見る。
5. **P2：Text失敗の情報保持と短い物理調整経路**。adviceをそのまま返し、previewを使う場合は実際の入力／更新経路とつながる範囲を明示する。新API・長い例の増設だけを先行しない。

いずれも次工程の候補であり今回の実装・新LLM評価の指示ではない。次の測定を行う場合は同一公開SDKをpinし、途中の再公開を混ぜない。今回の少数試行でv3全項目を一律撤去したり、負担軽減を達成済みとしたりする根拠はない。

## GPU代表画像と確認

すべて既存の**正式Finish attempt-3**のP6 RGB8からPNGへ可逆変換。新しいゲーム起動なし。全10枚256×256、各65,536画素の全RGB値を元PPMと照合して一致。色・crop・拡縮・補正なし。[出所とhash](captures.json)。r5b m2もFinishの画像が残るため保存したが、正式不合格の画像である。

|課題|r5a|r5b|
|---|---|---|
|m1|[画像](m1-collect-r5a.png)|[画像](m1-collect-r5b.png)|
|m2|[画像](m2-bowling-r5a.png)|[画像・正式timeout](m2-bowling-r5b.png)|
|m3|[画像](m3-platformer-r5a.png)|[画像](m3-platformer-r5b.png)|
|m4|[画像](m4-wave-defense-r5a.png)|[画像](m4-wave-defense-r5b.png)|
|m5|[画像](m5-bbq-r5a.png)|[画像](m5-bbq-r5b.png)|

これは固定replay終端の代表画像で、全距離・移動・通常入力全域の画質受入ではない。r4も256pxなのでr3→r4の寸法差は今回の主要比較にはない。m5は異なる構図・UI・実装量で、同品質の制作量に正規化した比較ではない。

分析の確認は[verify.ps1](verify.ps1)。旧r4の全主要指標一致、token合計、非zero分類の網羅、凍結入力10組・全manifest実ファイル、入力hash、10画像の全RGB一致を検査する。[verification.json](verification.json)に結果。再生成入口は[analyze.ps1](analyze.ps1)→[supplement.ps1](supplement.ps1)→[export-captures.ps1](export-captures.ps1)。これらは分析先だけに書き、入力Workspace／保護runには書かない。
