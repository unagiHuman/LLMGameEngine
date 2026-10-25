# 初回LLM制作評価 r2：判定確認と詰まりの分析

2026-10-25。[作業指示](../../../plans/llm-minigame-round1-analysis-workorder.md)に基づく管理者解析。**r2もr2-regradeも4/5合格。m2はゲーム側のRenderer引数不整合で不合格を維持する。新しいLLM評価は実行していない。** エンジン本体の実装変更はなく、改善案までとした。

## 固定条件と証拠

- 元のr2 Workspace、保護run、task、replay、期待値、公開adapter、SDK payloadは変更・削除していない。root checkoutの作業ファイルとmainも変更しない。
- r2の指定：reasoning effort high、上限60分/課題、GPU指定。モデル名はresult.agent.modelが空文字であり、特定モデル/versionを推定しない。
- 公開SDK `20261025-055853-3f79ed9`。評価用source-freeコピー `artifacts/es/0bba7172508f`、SDK manifest SHA256 `0bba7172508f4abc4bb8de88850bee2a429a2e755e4ea3800d3efdd608251f87`。再採点も同じ固定コピーを使い、現在のSDKへ更新していない。
- 元manifest v4 SHA256 `2528a80788ba97482f9b32aa736e240c6789543a05f0af39fbee9d5d0204e871`。[旧版保存](../../../spec/eval-manifests/manifest-v4.json)、[現行v5](../../../eval/minigames/manifest.json)。変更理由・旧版hashをmanifestに保存した。
- 新規 `artifacts/llm-minigame-workspaces/r2-regrade/<id>` を固定ハーネスでPrepareし、元Gameのファイルをbyte同一でコピーしてBuild→Check→Finishをすべて `-Gpu` で実行した。agent起動、元Workspace内wrapperの実行、元stateの再開はない。[再採点集計](r2-regrade.json)、[Build後ソース照合](regrade-source-check.json)。生成binary lockを除く各Gameの13/14ファイルが元と一致。
- [保護照合](protection-check.json)：元Gameソース・Workspace直下ファイル・保護runの証拠/凍結入力等480ファイルで変更0/追加0。再生成可能なgame/runner/runner-build製品はhash照合の対象外。r2への出力操作自体は行っていない。
- r1はdriverの `-DenyReadPath` 配列の引数渡しで2番目のpathが `-Model` に入り、全件model_not_found、agent制作0のinfrastructureとして除外。出典：共通artifactsの `eval-round1-NOTE.txt`。r2と再採点を独立した新規制作10本と数えない。

## A. 判定の原因と修正

### A1. GPU指定はr2の正式判定へ届いていた

作業指示の「全caseでGPU未実行」は記録と一致しない。元r2の各保護run `attempt-2/checker.json`、`attempt-3/checker.json` と最終resultを読むと、m1/m3/m4/m5の先頭caseは `passed: nonblack, nonsolid RGB8 capture`。m2も先頭caseのCapturePpmで例外になっている。2番目のcaseには全replayでcapture:trueがない。

v4 `eval/minigames/shared/Program.cs:103–110` は各caseに一律 `unverified: GPU check not requested` を設定し、指定caseのcapture成功時だけ上書きした。そのため「GPUを指定したが、そのcaseは撮影対象外」「GPUを指定してCaptureが失敗」「GPU自体を指定しなかった」が同じ表示になった。**正式GPU引数の欠落ではなく、case別capture表示の不備**だった。

`eng/eval-run-agent.ps1` の旧 `$args` 代入からGPU欠落が起きた証拠はない。実GPU成功記録が反証になる。自動変数名の使用を避け、正式引数を `Get-FormalEvaluationArguments` へ集約したが、これを「GPU未伝達を修正した」とは扱わない。[6件の実子process引数確認](formal-arguments-fixed/summary.json)はBuild/Check/Finish × GPU有無と空白入りpathを確認した。

v5では撮影対象外を `not requested by this replay case`、GPU撮影開始前を `requested: not completed` と表示する。Capture条件、期待状態、黒/単色拒否、30秒timeoutは変更していない。

### A2. m2は(b)ゲームの描画不具合。(c)API診断の改善候補もある

元r2 Gameの `MiniGame.cs:145–149` は環境変数MINIGAME_SHADERSを読み、`new BowlingView(this,shaders)` を作る。`HostGame.cs:64–66` のForwardRenderer構築はRenderPipelineSettingsを渡し、pipelinePathsにnullを渡す。SDKに対応する `src/Engine.Rendering.Vulkan/ForwardRenderer.cs:73–78` はsettings/pipelinePathsの片方だけ指定を `PIPELINE_ARGUMENTS` で拒否する。Save/LoadはRendererを作らず、同caseは既に保存復元・Won=true/10本/2投へ到達してからCaptureで失敗している。

| 条件 | 元selfcheck | 元正式Check/Finish | r2-regradeでの対照 |
|---|---|---|---|
| checker入力 | 同じ凍結replay、CPU false | 同じ凍結replay、GPU true | 同じv5 replay、CPU/GPU両方 |
| MINIGAME_SHADERS | 固定SDK/shadersを設定 | 同じSDK/shadersを設定 | 同じSDK/shaders |
| cwd | Workspaceからwrapperを呼ぶ | このworktreeのroot | 正式判定は同じroot |
| 製品 | .agent内の自己確認Build | 保護run/attempt内の正式Build | コピー側だけに新規Build |
| 結果 | CPU 2/2成功 | Capture時PIPELINE_ARGUMENTS | CPU成功、GPUは同じ例外 |

自己確認はv4 `eng/eval-agent-tools.ps1:29` がGPU引数をfalseに固定していた。元m2の `.agent/a35f72eca44f4cdb8a9733ae12cecb93/checker.json` の成功申告はCPU範囲では正しい。cwd/環境変数や保存復元の差を原因とする証拠はない。例外はshaderファイルを読むより前の引数検査で生じるため、shader path差でも説明できない。

[新しい自己確認の対照](selfcheck-validation.json)：コピーしたm2でCPU exit0 / GPU exit1、m3でGPU exit0。m2のゲームは修正していない。同じBowlingViewは通常Window構築にも使われるので通常起動もこの引数で拒否されるとコードから推論できるが、本作業で元ゲームを起動して再検証はしていない。

改善候補(c)：診断コードに `settings != null / pipelinePaths == null` と必要な対、対応する最小構築例への入口を付ける。既定Rendererと明示Pipelineを型/Factoryで分け、寸法だけ変えたい作者が無効な組合せを作りにくくする。これはエンジン側の提案であり、今回実装していない。

### A3. v5で変更したハーネスと再採点

1. selfcheckに明示 `-Gpu` を追加し、新規Workspace用wrapperとREADMEへCPU既定/GPU追加の説明を入れた。旧r2のwrapper/READMEは不変。
2. 上記case別capture表示を修正し、正式引数の生成と引数確認を共通化した。
3. 旧agent.buildCallsはSelfCheckを含む全wrapper呼出数だった。Build専用回数とwrapperBuildAttemptsを分けた。本報告の元r2回数はagent-toolsと各build.logから再集計し、元resultは書き換えない。
4. 固定ハーネス専用の `eng/regrade-minigame-round1.ps1` を追加。元r2を入力専用にし、既存r2-regradeを拒否する。新規LLMを起動する経路はない。

| 課題 | r2（v4） | r2-regrade（v5） | v5 case合格数 | 代表GPU | 主な観測状態 |
|---|---|---|---:|---|---|
| m1-collect | 合格 | 合格 | 2/2 | 成功 | collected10、残24.9375秒／timeout |
| m2-bowling | 不合格 | 不合格 | 1/2 | PIPELINE_ARGUMENTS | Won、pins10、throws2、Capture失敗／reset成功 |
| m3-platformer | 合格 | 合格 | 2/2 | 成功 | Z12、retry0／落下retry3 |
| m4-wave-defense | 合格 | 合格 | 2/2 | 成功 | wave3、kills12、health3／overrun |
| m5-bbq | 合格 | 合格 | 2/2 | 成功 | cooked3、burned0／burned3 |

正式Buildは各3回、Check/Finish各1回、Build失敗0/警告0。m2はCheck/Finishともexit1、それ以外は全正式actionがexit0。r2-regradeのtokenは新規LLM不実行につき測定対象外であり、元の制作tokenを加算していない。

### GPU代表画像

[capture出所・寸法・hash](captures.json)。再採点Finishの実P6を画素無変更でPNGへ変換し、圧縮payloadのroundtripも確認した。**全4画像はRendererが返したnative 256×256**であり、元Windowの1280×800等の等倍証拠ではない。各ゲームのMainを通さず、同ゲーム状態のCapturePpmを呼んだ結果。

| m1-collect | m3-platformer |
|---|---|
| ![m1](m1-collect.png) | ![m3](m3-platformer.png) |

| m4-wave-defense | m5-bbq |
|---|---|
| ![m4](m4-wave-defense.png) | ![m5](m5-bbq.png) |

m2のPNGは存在しない。Renderer構築時点で失敗し画素がなく、代替画像や修正版ゲームの画面を混ぜない。画像を出すには別途ゲームの修正が必要で、今回の非目標である。

画像の直接観察：m1/m4はレーン全景が小さく、m3は終点を中心に床が画面外へ続く。いずれもUI文字がこの解像度では小さく読みにくい。m5は焼き台・肉・選択UIを確認できるが文字は粗い。非黒/非単色の機械判定成功を、操作性、近遠の画質、自然環境、性能の正式受理へ拡張しない。Camera移動、近景/遠景比較、GPU時間/資源回収の計測はこの解析では実施していない。

## B. 制作の計測と課題別の詰まり

### 回数と時間の定義

[元r2の分析JSON](r2-analysis.json)は保護result、transcript、自己申告agent-tools、実build.logから抽出した。時間はagent process実時間とPrepare後〜正式Finishの総時間を分ける。Build欄は「Build専用wrapper / SelfCheck内のBuild / 管理者正式Build」。wrapper外の直接Buildまで網羅した値ではない。失敗はコンパイル失敗を示し、実行時失敗は各課題欄へ分けた。

| 課題 | agent秒（分） | 総秒 | Build 専用/自己/正式 | compile失敗 自己側/正式 | selfcheck | 変更file +行/-行 | input / cached input / output | input+output |
|---|---:|---:|---|---|---:|---|---|---:|
| m1 | 1048.26（17.47） | 1093.13 | 5/2/3 | 1/0 | 2 | 4 +342/-26 | 4,401,001 / 4,326,144 / 35,987 | 4,436,988 |
| m2 | 1457.88（24.30） | 1511.51 | 11/1/3 | 0/0 | 1 | 5 +420/-25 | 5,740,431 / 5,654,656 / 35,023 | 5,775,454 |
| m3 | 419.28（6.99） | 462.19 | 1/1/3 | 0/0 | 1 | 4 +253/-27 | 1,557,651 / 1,501,952 / 15,170 | 1,572,821 |
| m4 | 614.19（10.24） | 657.50 | 4/2/3 | 1/0 | 2 | 4 +315/-27 | 2,396,984 / 2,319,488 / 18,592 | 2,415,576 |
| m5 | 741.25（12.35） | 784.48 | 4/2/3 | 0/0 | 2 | 4 +342/-26 | 2,418,058 / 2,355,456 / 17,575 | 2,435,633 |

合計agent時間4280.87秒（71.35分）。tokenは各transcriptの単一turn.completed.usageからの値。cached inputはinputの内数であり、表の合計へ再加算しない。reasoning outputもoutputの内数として扱い、料金やユニークな文章量とは解釈しない。usageの全fieldをJSONに残した。

元transcriptには既に文字化けとJSONとして読めない行がある（m1:11、m2:14、m3:11、m4:11、m5:10行）。該当行番号と元ファイルSHA256を分析JSONに保存した。読めたcompleted commandは46/54/23/31/30件だが、これを全操作数と呼ばない。欠落イベントを捏造せず、英語診断・コード・別のBuild記録で照合できる箇所を根拠とした。stdout decodeの原因までは未特定。[独立UTF-8小probe](encoding-probe.json)では現環境の既定/明示UTF-8の両方が正常で、単純にProcessStartInfoの設定漏れが原因と断定できない。

以下の `Lnn/item_nn` は元保護transcriptの1始まり行番号/イベントid。runの対応は分析JSONのrun fieldを参照できる。[診断の短い抜粋](transcript-evidence.json)も保存した。原本の巨大transcript・ゲーム解答・Build製品はこのcommitへ複製しない。

### m1-collect：UI型の探索、text overflow、起動/入力の確認

- 証拠：transcript L14–26/item_6–12で存在しないsources、XML/API、scene-camera/scene-game template、DLL reflectionを探索。初回Buildまで282.32秒（探索と実装を含み、全てを損失とは数えない）。L33/item_16のBuild失敗、L35/item_17のCS0246はUiDocument/UiInteraction/UiWidgetHandleの名前空間不足。次のBuildまで32.97秒。
- L45/item_23はPATHのdotnetが.NET8のみでnet10を実行できず、L48以降dotnet-host.ps1を探して解決。L75/item_26はTEXT_LAYOUT_OVERFLOW。L53のTIME LEFT二行ラベルとL58以降の再Buildから、UI文字の寸法調整が必要だった。L64/78/91/99ではEscape/F10送信、Window探索、終了待ちの自己テストが失敗し、L105/item_54で実キーD→全コイン→F10終了が初めて成功した。終了待ち失敗を全てエンジン入力の不具合とは断定しない。
- 差分：MiniGame/HostGame/Program/README。単一CoinGame.StepとcollectedMask、保存状態から描画/UIを作る。状態側は最初のCPU selfcheckから成功しており、後半の主な試行は描画/通常起動の周辺にある。
- 提案：source-free SDKの公開API索引にUI型の完全名と使用例、SDK固定hostを使うrun wrapper、Text測定/必要寸法を返す診断、Window入力/終了の短い標準smoke例を用意する。既定で黙って文字を切り捨てず、作者がfit/wrap/明示clipを選べるようにする。
- 参照との関係：隔離参照m1も位置・円形取得判定・Timerを短いC#で持ち、GameBaseの共通表示/保存を再利用している。Triggerの新実装が必須だったという証拠はない。r2はその表示/起動の共通部分を毎回組み直した点で作業量が増えた。

### m2-bowling：剛体profileの試行と、GPU自己確認の欠落

- 証拠：L15–33/item_7–16でsources/spec不在、template、物理pose/Renderer APIを探索しDLL reflectionを繰り返す。初回Buildまで301.44秒。L48/item_24のPATH dotnet起動失敗後に固定hostへ移行。
- L83/item_44でRIGID_ANGULAR_SPEED（tick134/body2）、L93/item_49で同（tick33/body4）、L101/item_53で同（tick197/body10）。L110/item_58はSTABILIZATION_V19_MANIFOLD、L118/item_62はSTABILIZATION_V19_RESTITUTION、L126/item_66はBODY_STATE_WORLD_PROFILE_UNSUPPORTED。L144/item_76で18個の独自CPU確認成功、L147/item_78で固定selfcheck成功。compileは全11回成功しており、時間の主因は型エラーではなく実行時物理契約だった。
- 時間の根拠：最初の角速度失敗は4回目Build（06:59:59 UTC）後、5回目（07:01:19）前。最後の成功版11回目Buildは07:11:01。従って問題群の修正区間は約9.7〜11.0分。物理以外の実装/確認も含む区間であり、純粋な損失時間や将来短縮できる秒数ではない。
- 最終差分：MiniGame/HostGame/Program/READMEとBowlingChecks追加。1kg球、2kg Capsule pin、摩擦0.12、反発0、角運動量へ `-8*L` の粘性drag、投球後に球だけ初期化したWorld再構築を使う。安定化profileとの非互換なbody変更を避け、pin poseと得点maskを保持する。正式replayの物理/保存条件は成功するが、A2のRenderer不整合が残った。
- 提案：rigid profile別の角速度/shape/mass上限、stabilizationとmutable-body APIの組合せ表、起動前検査、診断への実値/上限/対応profileを出す。通常のpin接触で作者がtorque dampingやprofile変更を試す負担はエンジン改善候補。角速度上限を緩める提案ではない。
- 参照との関係：[校正報告](../calibration-v1/report.md)にも同じ角速度上限/30秒枠の詰まりがある。隔離参照m2は4kg Box pin、低摩擦0.01、床plane、sleep16tick、倒したpinを計数後に掃除するWorld再構築を使う。r2はCapsuleとdrag、pin保持を選んだ。両者の成立条件の狭さは共有改善候補だが、参照の回避策をr2へコピーして成功へ変えていない。

### m3-platformer：状態実装は短く、SDKパス/起動の探索が残る

- 証拠：L12/item_5はSDK相対path誤り、L14/item_6はsources/spec、L16/item_7はtemplateの拡張子を探し直す。L18–29でScene/Camera/Input/Captureを発見。初回Buildまで199.27秒、Build1回+CPU selfcheck1回で状態は成功。
- L47/item_24の通常起動は `Exit=-2147450730`、L49/item_25でdotnet-hostを調べ、L55/item_26で固定hostの起動processはexit0。L54ではWindow列挙を独自実装しており、起動入口が既定で提供されない負担が見える。起動成功を全操作完走とは数えない。
- 差分：PlatformGame.Step内で足場の周期offset、支持中の追従差分、跳躍/重力、落下retryを実装し、同状態をGameViewと保存へ接続。replayはcross-platformsとfall-retryを確認した。エンジンCharacter機能の利用/性能評価ではない。
- 提案：SDK pinから解決できるlaunch/API入口と、移動床+Characterの最小公開C#例を用意する。Cameraとsimulationを分けたまま保存に必要なsupport/phase/previous-primaryを説明する。新APIが必須と結論せず、既存APIの発見性を先に改善する。
- 参照との関係：隔離参照も周期offset差分の加算と落下判定を短いゲーム側C#で持つ。r2の同様の実装を「エンジンCharacterが壊れたための回避」とは扱わない。参照GameBaseの共通表示/保存が再利用できた点との違いが大きい。

### m4-wave-defense：Inputの命名、UI寸法、独自確認の誤り

- 証拠：L14–22/item_6–10でdocs/sources/spec、XML、templateを探索。初回Buildまで191.73秒。L29/item_14のCS1061はInputActionState.Heldで、L37/item_18がActiveへ置換し再Build成功（Build間42.45秒）。L35でテンプレートの入力状態の命名を探している。
- L55/item_26の通常起動はTEXT_LAYOUT_OVERFLOW、L54/item_28でfontを26→18等へ縮小し再Build、L66/item_34のsmokeが成功。CPU selfcheckはその前から成功していた。L71/item_37の独自verify-stateは `next wave after 32 ticks` 失敗、L75/item_39は確認式を残存敵+撃破数へ修正した。これはagent独自の追加確認であり、凍結replay/期待値の変更ではない。
- 差分：WaveDefense.Stepで固定単位の弾/敵移動、接触、spawn delay、cooldownと保存を実装。最終正式のthree-waves/overrunは成功。
- 提案：InputActionStateのActive/Pressed/ReleasedとGameHostStep.HeldActionsの対応を1つの例で説明する。UIは実Rendererの最初のframeも含めて自己確認できるようにする。敵消滅/得点/次Wave遷移をまとめてInspectできる既存Spawn/Wave例への索引があると独自確認の誤解を減らせる。
- 参照との関係：隔離参照もゲーム側のenemy/bulletリストと32tick delayを使い、NPC/navigationの大規模機能を使わない。この成功から既存Navigation APIの有用性や欠落は判定できない。既存例の発見性を優先する。

### m5-bbq：Scene識別子/transformとUIパラメータ

- 証拠：L14/item_6はtemplateの拡張子不一致、L16–23でScene/Capture/入力例を探す。初回Buildまで289.03秒。CPU selfcheckはL34/item_16で成功したが、通常起動はL52/item_21のSCENE_BUILDER_OBJECT_ID、L53/item_25のINSTANCE_INVALID、L64/item_28のTEXT_OPTIONSと続いた。L56–60ではTextCookOptionsをtemplate/反射で調べ、L68/item_35、L77/item_40のsmokeは成功。
- コード照合：RenderSceneBuilder.AddInstanceはobjectId=0/重複を拒否し、Transformは非有限/逆行列不能を拒否する。TextCookOptions.Validateは寸法/FontSize/Padding等を一括してTEXT_OPTIONSにする。これらのコードは値を示さないので、同じ文字列だけでは具体的な違反fieldを特定できない。初期版の全変数値をログから復元できないため、特定のゼロscale/特定Padding値が原因と断定しない。
- 1回目Build（07:39:23 UTC）〜4回目（07:43:57）に4.56分の描画修正区間がある。起動/反射/実装を含み、純粋なエンジン不具合時間ではない。
- 差分：BarbecueGameは面別tick/選択/primary edge/flip時刻を保存。BarbecueViewは肉の色、返し動作、焼き台、UI/クリック選択を同じ状態から作る。最終CPU/正式GPUは成功する。自然環境や写実的な鹿肉の完成ではない。
- 提案：自動objectIdを持つ既存typed CreateInstance例を最小例へ案内し、診断にinstance名・objectId・違反transform理由・Textのfield値/上限を付ける。Tweenの端点を非特異transformで表す例、文字サイズと焼き状態を同時に確認できるpreviewが有効。
- 参照との関係：隔離参照は面別timerと単純な色補間/持上げを使い、最初のCamera左右/クリック投影は校正時に修正している。r2は独自の表示/選択を加えた。参照のクリック修正を踏襲しないこと自体を失敗理由にせず、共有のprojection/picking説明を改善候補とする。

## 優先する改善候補

影響した課題数、確認できる修正区間の順で並べる。同じ課題内の時間を重複加算せず、成功率/短縮時間の効果は新しい比較評価をするまで未測定とする。

| 順 | 対象・影響 | 改善候補 | 根拠と時間の限界 |
|---:|---|---|---|
| 1 | SDK発見性、5/5 | source-free配布にも型/namespace/署名/診断/例の公開索引を生成。READMEからScene、Camera、Input、UI、Save/Captureへ短い導線 | 各課題の冒頭SDK探索。初回Buildまで計21.06分だが実装を含むため削減可能時間とは呼ばない。sourcesに参照解答や内部sourceを戻す案ではない |
| 2 | Build後の起動、5/5で探索/独自wrapper | 固定SDKのhost/shaders/productを解決する共通run入口、正常終了/入力の短いsmoke例 | m1/m2/m3で誤ったPATH hostの失敗を明示確認。m4/m5もhost resolver/独自launchを実装。m1のWindow確認は複数試行、他課題は独自probe。全5本が同じhost errorを出したという意味ではない |
| 3 | UI/入力の診断、UI3/5（m1/m4/m5）、入力命名2/5 | Textの測定/fit選択とfield値付き診断、Input状態の命名例、namespace案内 | TEXT_LAYOUT_OVERFLOW/TEXT_OPTIONS、CS0246/CS1061。compile修正間隔33秒/42秒。m5描画修正4.56分にはSceneエラーも含む |
| 4 | 物理profileと接触、1/5+隔離参照でも再現 | 事前profile検査/組合せ表、実値/上限を含む診断、代表pin接触のrobustness改善候補 | m2の実行時例外群、約9.7〜11.0分の修正区間。参照でも回避が必要。既存角速度・timeout・期待値を維持する |
| 5 | Renderer構築とCapture、直接1/5、CPU/GPU差の説明は5/5 | settings/pipelineを対で構築するAPI、PIPELINE_ARGUMENTSの具体化、同状態のWindow/Capture例 | m2の唯一の正式失敗原因。自己確認にGPU指定がなかったため未検出。ハーネス側の明示Gpu/表示は本作業で対応済み、エンジンAPIは候補 |
| 6 | Scene instance/transform/picking、直接m5 | 既存typed handle例の案内、field/instance名付き診断、非特異Tween/クリック投影例 | m5のOBJECT_ID/INSTANCE_INVALID、校正時のクリック左右修正。既存typed APIがないという主張ではない |
| 7 | 共通状態/Gameplay例、5本に共通実装、重大失敗なし | 同一Step→表示/Inspect/Save/Load、previous-primary/phase/supportの保存例。既存Spawn/Character/Waveへの索引 | 参照GameBaseと各r2の独自実装の差。保存/状態自体は全5本で固定replay成功。新たなエンジン保存機構の必要性までは示していない |

別の計測改善候補：元transcriptの文字化け/不正JSONの発生源を特定し、decode失敗をusage/操作数の欠測として記録する。今回のUTF-8小probeでは再現しないため、推測でエンジンやdriverを修正していない。Build回数の二重計数はv5で分離した。

## 検証範囲と再生成

- 固定入力hash：task5本/replay5本/期待値/公開adapter/scaffold/Runner.csprojはv4と同一。C# checkerの変更はcapture表示3行だけで、入力・比較・成功条件は不変。
- 引数probe6件と[実generatorから作ったwrapperの転送4件](wrapper-arguments/summary.json)が成功。最初のprobeは相対出力pathを子processのcwdから解決できず失敗したため、probe fixtureを絶対path化して再実行した。最初の失敗は `formal-arguments/`、修正後は `formal-arguments-fixed/` にローカル保持した。判定対象/期待値の緩和ではない。
- 5コピーの固定ハーネス再採点と、m2 CPU/GPU・m3 GPUのselfcheckを確認。新LLMのsandbox/agent起動、全負例suite、他Runtime、通常Window操作のやり直し、性能matrixは実施していない。変更に関係する引数/表示/自己確認を対象に絞った。
- 読取り解析：`pwsh -NoProfile -File eng/analyze-minigame-round1.ps1`。元保護runへの読取り権限が必要。解析JSONとローカルindexだけを出力する。
- 再採点：`pwsh -NoProfile -File eng/regrade-minigame-round1.ps1`。完了済みr2-regradeを再利用/上書きしないため、現在は存在guardで拒否する。既存を削除して再実行しない。
- 画像：`eng/export-minigame-round1-captures.ps1` は既存PNGを上書きしない。P6の出所/hashはcaptures.json。元保護run、失敗原本、旧版はそのまま保持する。
- engineへの統合対象はハーネス/解析支援/この報告と最小の集計・画像・進捗文書だけ。ゲームの解答source、隔離参照branch、元transcript、製品/cacheは含めない。ブランチは削除しない。
