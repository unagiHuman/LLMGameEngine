# W4以降のWindows先行受入

2026-10-01のユーザー指示「W4以降も進めれるところまで」に従って進める。原計画の週/ゲートは書き換えず、Windowsで達成した機能とMobile/ARM64等の未検証を分ける。試験前基準。

## W4: Computeと使用範囲の選定

- Vulkan 1.1 / SPIR-V 1.3、64 threads/group、16 groups。StorageBufferの入力1024個、処理1000個、残り24個をguardとする。
- 入力x[i]=(i-500)/8、y=2*x+1。出力初期値/guardは-12345.5。GPU output1000個は独立double式→float参照との絶対誤差1e-6以下、非有限値なし。guard24個/入力1024個はbit保持。rawfloat32のlittle-endian byteとhashを保存する。
- floatのComputeはPresentation/将来NN経路の成立性で、Simulationに値を戻さない。NN ops/model/精度/性能の認証ではない。
- CoreCLR/AOTを別実行で確認し、GPU不在CIは未検証。数値候補・BackendはWindows限定の初期使用をADRに記録する。G0全体はARM64/Mobile署名Host/OpenXR未実行のため保留。

## W5: ID・JSONC・Typed IR

stable IDsはrenameから独立する。UUID lowercase D、empty拒否。revision/raw64はJSON文字列。JSONCのcomment/trailing comma処理後、Schema/migration版、全objectの重複member/未知field、重複ID、未解決reference、数値/単位/範囲を決まったcode/pathで診断する。全入力を検証してからreadonly Typed IRを作り、authoring ID順のcompile mapを作る。構文の順序/空白/commentが異なっても同じ意味のcanonical IR byte/hashは一致する。十進値はfloat/doubleを経由しない。

## W6: ECSと固定Tick

runtime handleはindex/generationでstable IDと別に管理する。stale handle、double destroy、不正structural変更を拒否。Query/System/Deferred順序を固定し、生成・破棄・再利用・変更を検査する。fresh Worldへ同じ入力列を再実行し、CoreCLR/AOTで各Tickの正規field byteが一致する。allocator再利用状態/pending commandsも必要な範囲で正規Stateへ含め、hash mapやpointer/padding/壁時計をState hashへ入れない。

初期System順はapply-inputs→one-axis-motion→flush-deferred-structure。dtは1/60のnearest-even Q32.32 raw `71582788`。Stepは候補Storageへ全処理し、入力/算術/構造batchの失敗でTick/既存Stateを部分更新しない。handleはWorld内だけで使う。Resetは初期motion/identity/Tick0へ戻し、全slot generationを進めallocatorの高水位を保つ。旧handleを再び有効にしないため、Reset後のallocator byteはfresh Worldと異なる。fresh replayの一致と保存値への復元は区別する。

## W7: CLIとTransaction

inspect/patch/run/test/captureのstdoutはJSON、診断/進捗はstderr。expectedRevision、dryrun、変更限度、scopeを持たせる。単一Scene fileの全候補を検証後、同volumeのtempとatomic replaceで保存する。revision競合、複数patchの途中不正、save失敗時は元file全byte維持。並行writerのexclusive所有範囲と、未対応の複数file transactionを明示する。CLI/UIは共通Handlerを使う。

Patch v1は`schemaVersion:1, expectedRevision:"7", dryRun:true, scope:[Entity UUID], limits:{maximumOperations:16,maximumChangedEntities:8}, operations:[{entityId,field,value}]`。hard capは64 operations / 16 changed entities / 16 KiB。fieldはname/position/velocity/radius/referenceだけ。同entity/fieldの二重指定を拒否する。no-opはrevision/file byteを維持する。保存成功時はコメント/空白をcanonical authoring sourceへ書き換える。decimalはFix64の厳密ToStringを使い、Canonical IRのpositionRaw等をsourceとして保存しない。sidecar lockへ協調するwriterを排他化し、外部の非協調writerとの競合を完全に防ぐものとは扱わない。

W7 captureは`--kind state`を明示し、Worldのcanonical State JSON/hashを保存する。画像captureはW8の実GPU GameViewへつないでから受入する。CLI run/testは0..600 Tickを受け、testはfresh World2個の全Tick canonical byteを比較する。

## W8以降へ進める条件

W8は実UI・実GPU画像・Scene値/Tickとの対応を検証する。固定PNGやUI mockだけでG1を通さない。W9はComponent定義から本当に生成したserializer/descriptor/schema/AOT登録と再生成一致、W10はAuthoring/Runtime値分離・Reset・共通Handler、W11は固定Scenarioのbefore失敗→許可変更後成功→復元失敗を検査する。達成しなかった項目は部分実装として残す。

Windows初期W8はOSのWin32 HWND/controlsとC#共有RuntimeSessionを用いる固定UI。GameViewはSceneの1軸sphereを三角形proxyでVulkan描画し、readback画像を表示する。これは3Dコース/接触物理ではない。cameraはx=position/8、scale=radius/8、vertex(-1,-1),(1,-1),(0,1)、256×256 RGBA8。選択orange=(.95,.35,.15,1)、非選択blue=(.15,.55,.95,1)、clear=(.02,.025,.04,1)、channel誤差±2。

試験Sceneは(-3,velocity3,radius2)と(+3,velocity0,radius1)。PauseでTick維持、Stepでちょうど1Tick、Play後AdvanceでTickが進み、Resetは保存値に戻す。実button/listboxのmessage routeとInspector rawの一致を検査し、CLI processで先頭entityをposition=-1/name変更/revision+1→reload→GPUframeの位置/色を検査する。initial orange centerは(80,128)、patch後(112,128)、旧center(80,128)は背景、静止entity center(176,128)はblue。固定検査時はPause/ResetでTick0を対応付ける。生成前にFrameのState/hash/Revision/Buildを確定し、capture画像を別Tick Stateへつながない。未取得情報はnull＋理由。hidden windowの自動message/paint試験と人間の可視操作・使いやすさ検証は区別する。

W9はComponent属性付きC# definitionのliteral-only subsetを解析するCoreCLR生成tool。未知型/属性/非literal/重複IDを拒否し、definitionを実行しない。serializerはraw整数を文字列で保存し、bounded入力/unknown/duplicate/range/reference型を検査。descriptor、schema annotations、静的AOT registry、source mapも生成する。source mapは定義hash/field ID/行/生成symbolの対応を持ち、2回の独立生成とchecked-in byteが一致すること、変更した生成物のcheck失敗を確認する。手書きの代用artifactを生成と扱わない。

W10 Runtime editはexpectedTickとWorld-local handleを検査し、exact Fix64文字列をposition/velocity/radiusの候補copyへ適用する。Tickを進めず、SavedScene/authoring file/revisionを変更しない。空編集/古いTick/handle/radius<=0を固定codeで拒否し、失敗時のState byteは維持する。固定UIは選択entityのruntime position=-2を適用し、saved=-3/revision7/source全byte維持/GPU center(96,128)を確認、Resetでsaved=-3/center(80,128)へ戻す。Runtime移動後の背景sampleは(79,128)。旧center(80,128)は固定三角形の内側に残るため背景とは期待しない（実GPU試験前の幾何レビューで訂正）。CLIも同じRuntimeSession Handlerで同じStateに到達し、新artifact folderへ保存する。Reloadは候補World/selectionが成立してからSessionを交換し、不正/null/unsupported IRの拒否で旧SavedScene/World/selection/playingを混在させない。

各受入は新runに保存し、対応Commit、source/artifact hashと既知問題を記録する。原baseline/閾値を実装に合わせて緩めない。
