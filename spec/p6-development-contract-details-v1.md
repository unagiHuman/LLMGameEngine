# P6 新ゲーム開発統合 — 実装前契約 v1

2026-10-01。ユーザー追加依頼の `p6-development-integration-acceptance.md` を具体化する新補遺。対応する機械fixtureは `tests/p6-development/fixtures-v1.json`。初回P6受入・fixture・数値/画像golden・旧証拠freezeを変更しない。Source7cb0996の制作基盤とは別の未実装受入であり、成功証拠ではない。

Windows x64 CoreCLR/NativeAOT、Gravity Gateおよび公開SDK生成v2ゲームを対象とする。既存Consoleへの入口は `EnableGameDevelopment=true` のopt-in build。既存defaultの依存closure/CLI/描画・数値基準は保持し、enabled版は実appファイル全集合のordinal SHAを保存する。一般Editor/World、他Platform、physical input/人間操作/fullG7は認証しない。

## Snapshot・制御・共有identity

versioned DevSnapshotは元schema2 GameSaveの全State/tape/liveInput/pending入力と原canonical/SHAを包む。accepted編集Scene元本のbytes/SHA、runtime Data field/value/revision/pending/journal、Code/Sim/RenderEpoch、branch(parent/changeTick/reason/activeCode)、activeGoalSource/SHA/span、diskBuildHash/全actualappfiles、presentationAssetSetHash、DevRunMode、入力/編集command bindingも保存する。旧限定1軸ReloadSnapshotをP6全Snapshotとして扱わない。

初期Code/Sim/RenderEpochは1/1/1、DataRevision0。code受理のみCode/Simを各+1、新branchは一回だけ親と交換直前Tickを記録する。同logic復元ではepoch/branchを増やさない。Asset成功のみRenderEpoch+1。DataはRevision+1とtransaction journal/command streamを記録し、Code/Sim/RenderEpochを変更しない。Replayは入力とData journalを共に再生する。

hot method後もdisk上BuildHashは旧実Buildのまま。activeCodeHash/GoalSourceSHA/delta/CodeEpochを別欄へ記録し、新Buildと偽装しない。実rebuild成功で初めて新BuildHashを公開する。Capture/IPC/Inspectorは同一acceptedFrameにState/原GameSave/Source/Build/activeCode/Asset/Tick/allEpochs/branch/全Color/Depth/ObjectIdを結ぶ。画像と異版のStateを混在させない。

DevRunMode(paused/running/stopped)はgame内Phaseから分離する。Playは必要な初回buildまたは変更後buildを候補検証し、変更なしならverifiedBuildを再利用する。titleでは通常Start一回。PauseはDevRunModeだけを変えauthoritative Tickを進めない。StepはDevModepausedかつGamePhaseplayingで次の実InputFrameを一つだけ消費し、Tick/inputcursorを各+1、DevModepausedを維持する。title/goal/options/game内pausedではstructured拒否で原GameSave/pending/epochs保持。壁時計とGPUfloatをphysicsへ戻さずdtは原1/64。

Pause中に入力を記録する場合は次Tickへのraw/tape/pending変化を保存し、physics/Tick不変と全Snapshot不変を混同しない。fixed fixtureでは既存160frameのrecorded inputを使用し、capture/select/codejumpだけではtape/pending/Stateを変更しない。

ResetはsavedEditedSceneから初期body/Tick0/cursor0/inputSequence0/gatefalse/held0/title/UiSequence0/defaultSettings500/Desktop/Right39へ戻す。inputTape全体を保持しpending入力とpendingDataを明示取消して失った項目を記録する。activecode/assets/allEpochsと既存journalは保持する。Data gate値はsavedEditedSceneの対象gate.Enabledへ戻しRevisionを一回+1、reset記録を追加する。Replayには親のreset直前Tickと子の開始Tick0を持つreset branchを作る。runtimeの値を編集Sourceへ暗黙保存しない。

## Data field4 と境界

対応fieldは整数FieldId4、`gate.Enabled`、canonical bool raw文字列 `0`/`1`。対象Entityは `65000000-0000-4000-8000-000000000002` だけ。floor/他ID/未知FieldId/重複field/raw2/staleRevision/duplicateTxId/control文字reasonを拒否する。実moduleのeffective colliderと描画gate可視性へ接続し、sourceScene/AssetのSHAとruntimeDataSHAを別に結ぶ。

queueはaccepted GameSave/値/epoch/画像を変えない。次TickのpendingData＋入力＋physicsを全candidateで検証して一回交換する。失敗時GameSave/入力pending/Revision/code/epochs/active資源/LastAcceptedFrameを保持する。拒否journalとpendingData取消を診断記録することは許可し、全envelopeが不変とは称さない。Undoも新TxId/reason/expectedRevision/undoOfを持つ新transaction。古いfield値へ戻すがTickを巻き戻さない。nonpenetrationに反する再enableは拒否する。

成功Undo対照はclosed tapeで停止Tick32→disableを33境界で適用、停止Tick40→enableを41境界でUndoする。両boundaryで球はgate西側なので合法、原closedのfirstGate56/xRaw-2147483648へ戻る。別効果対照はclosedTick64でdisable、65境界xRaw-2139095040/vxRaw536870912、以後旧Goal3のfirstClear136/xRaw13019119616。Tick65後の即enableは接触前検証で貫通候補を拒否し、原値を保全する。

## 実GoalRule・再build・復元

reload処理はstateless `public static long Step(long stateRaw,long deltaRaw)` 一つ。stateRawはSphereBody.XRaw、deltaRawは0。既存strict ABIを維持し、戻り値は0/1だけ。旧body `stateRaw >= 12884901888L ? 1L : 0L`、新body `stateRaw >= 17179869184L ? 1L : 0L`。stable dispatcherが実GameSession.IsGoalへ接続し、Y=.25.. .5/Zabs<=.5の既存条件を維持する。Hostの永続Stateへplugin Type/delegate/generic storageを置かない。操作・Step・code切替・GPU callbackは一ownerThreadでserializeする。

固定open tapeは右down1、gate down48、右up113。GamePhaseplayingの停止Tick64はxRaw134217728/yRaw1073741824/vxRaw17179869184、pending65。samePID ApplyUpdateまたは実newBuild/別PID Restore直後は完全GameSave原bytesを保持する。新ruleのTick65 x402653184、112 x13019119616でもplaying、127 x17045651456もplaying、128 x17314086912でgoal。新clear128はcursor128/inputSequence3/held0。旧ruleはclear112/cursor112/inputSequence2/heldScaleで止まり113を消費しない。新logicに旧suffix一致を要求せず、独立期待値とbranchを検査する。

CoreCLRは実PE/PDB/EmitDifference/ApplyUpdate、同PID/MVIDとgeneration+1、全Source/deltaSHAと次Tick新ruleを証明する。compile失敗・shape不対応・実migration/Restore失敗ではoldPID/全GameSave/activecode/LastAcceptedFrameを保持する。不対応shapeは実rebuild経路へ分類し、旧codeを成功扱いしない。ApplyUpdate例外で稼働codeが不確実ならpoison/restart-requiredへ送り、未変更とは断定しない。

CoreCLRとNativeAOTは候補Source/.csproj/MSBuild define原byteを保存して実compile/publishする。NativeAOTはdynamic更新を行わない。candidate別processでrestore-readyの全GameSave/Scene/Data/tape/pending/設定/identityを検査してから一回accepted版を交換、その後oldprocessを終了する。候補自己試験でpending65を消費するならready64へ戻し、Console Stepの二重消費を防ぐ。sameLogicの全suffix State原bytes一致、新Goal4の128期待を両Runtimeで確認する。ready/timeout/badrestore/badcompile失敗中は旧Runnerを終了しない。

## Forward Asset/GPU subset

Textureはopaque RGBA8 nearest1texel、Meshはfloat32 position3/normal3/UV2の32byte vertex＋LEu32 triangle indices、Shaderは固定Forward fragment layoutのSPIR-V/actualreflectionのみ。actualgameのsphere対象mesh/materialとactualForwardPipelineを更新する。旧clip quad rendererの試験を代用しない。

paused openTick64の全GameSaveを保持してMeshA/B、TextureA/B、ShaderA/Bを順に適用する。MeshAはlocal XY半幅1、MeshB半幅.75の六vertex quad(normal+Z/UV0..1)、gameのSphere transform/radius .25を用いる。新Depth/ObjectIdは原固定Game camera＋triangle ray、既存D32tol1e-6/D16quantization・rasteredge除外規則で照合する。TextureA=(32,96,224,255)、B=(224,64,32,255)、同material上の変更はDepth/ObjectId/shadow原bytesを保持し実Colorが変わる。ShaderAは元Forward、Bは最終encodedRGBのR/B交換のみで同layout/ObjectId出力を維持する。BはId!=0のRGBがAのBGRへ旧channeltol8で一致、背景clear/Depth/ObjectId/shadow全byte保持。gamePhaseplayingなのでgame UI quadなし。

候補のupload/descriptor/pipeline/validation全完了後にAssetSetHash/RenderEpoch/activehandleを一回公開する。invalid Mesh/Texture/reflection/SPIR-Vと実Slangcompile失敗で旧fullRGBA/State/AssetSetHash/RenderEpochを保持する。GPUwait/device failureはordinary拒否と分けpoison/restart-required、完了証拠のない資源を解放しない。lastactualsubmission/completedFence/retirement順、型別ledger、Dispose live0を保存し、nativehandleはPID/devicegenerationと組で識別する。

## IPC・回帰・計測

新versioned strictUTF8/LF request/reply、action別payload、unknown/duplicate property、bound bytes、request sequence/runId/OS-observed PID/runtime/hostSHA、Build/activecode/allEpochs/branch/全State/全frameを検査する。wrongbinding/stale/outoforder/partial/oversize/EOF/timeout/concurrentrequest/childkillのbefore/after全Snapshotとrawstdioを保存する。childkill後もConsole PID/HWND/controls/最後の受理済み情報を保持し、明示restartを提供する。

Data p95 200ms、Asset2000ms、supportedCode5000ms、restartRestore15000msは据置き。raw start/end/frequencyとp50/p95/max、unchangedReuse/changedBuild/compileApply/restoreSwitch/GPUfenceを区別する。Native製品build時間をrestartと混同しない。0allocは旧prepared extractionのみ、診断/stdio/readbackは別集計。

generated templatev2がengine内部patchなしで同開発Console/IPC/Data/Asset/実rule/rebuild/Restore経路を利用することを実行する。正式newSourceのfreshclone-Gpu＋同SourcehostedCPUCI＋全Source/Git/raw/inventory、旧W1〜28/P6回帰を必要とする。旧P6spec SHA5347bbd7beeae1419a475dba52634d567daf8814bd855e65e6d92c12de941dd0と全旧fixture/数値/画像基準は固定する。
