# Windows Reload Alphaの使用範囲

版1。試験前の受入は[w21-w28-windows-acceptance.md](w21-w28-windows-acceptance.md)、実測と保存Sourceは[W21〜W28進捗](../plans/w21-w28-progress.md)。既存course/Diagnosticsのprefix checkpointは従来契約を保持する。

## 公開経路

PowerShell 7で`eng/verify.ps1 -Gpu`を実行する。新runの`reload/`にSource入力・CoreCLR/AOT Build・method delta・Host/Snapshot・100再起動・GPU画像・時間・資源計測を保存する。`-Gpu`省略はGPU未検証として記録する。`eng/verify-reload.ps1`は同じ専用検証を行い、固定compilerで生成した新しいShaderDirectoryを必須とする。

`Engine.Reload.Runner`の公開IPCは`--serve --inputSha256 <64hex> [--snapshot <file>] [--allowCodeChange] [--output <new-directory>]`。CoreCLRはdotnet DLL、NativeAOTはEXEで起動する。stdoutはsequence0のready、その後schemaVersion1・単調sequenceのLF区切りJSON request/reply。actionはsnapshot/queue/step/exit。queueにはtxId/expectedRevision/reason/FieldId変更、stepにはcanonical Q32.32 raw inputを渡す。requestはsource-generated strict JSONで余分なpropertyを拒否し、State・Snapshot・Build/runtime/PID・理由をreplyへ返す。

Stateは安定Entity/Component IDとFieldId/raw配列、versioned descriptor、Tick/input cursor、revision、Code/SimEpochとbranch親をHostが所有する。queueはStateを変更せず、Tick処理直前にcandidate全体を検証して適用する。Undoは`ReloadHost.Undo`の新transaction。失敗は値を保持し、損失なくtransaction journalへ残す。Snapshotはこの限定HostのState/pending/journalを保存する。

## 更新と所有

HostとGameplay Moduleはconstructorの実行Threadを所有Threadとする。変更・停止・参照の操作で他Threadをstructured rejectionへ送り、Stop判定と呼び出しの競合を閉じる。今回のHostにjobs/async/RNG/allocatorはない。処理は`long Step(long stateRaw,long deltaRaw)`のstateless ABI、Hostはplugin Type/instance/delegateやplugin型で閉じた永続Storageを持たない。

CoreCLRは固定Roslynで一つの固定methodのbody更新を判定し、PE/PDB/deltaを保存して実MetadataUpdaterへ適用する。declaration/signature/layoutはassembly交換へ分類し、compile失敗は旧版を保持する。対応外の任意C#変更を成功扱いしない。collectible ALCは呼び出し停止、managed callback/delegate lease解除、weak referenceでの回収確認を行う。20回のGC観測または既定2000msの早い方で保守的に失敗分類し、保存Snapshotを実別Runnerへ渡す。任意finalizerやOS native callbackの実行/回収は認証していない。

FieldId renameは値を維持、追加は明示default、削除/Resetは失われる値をauditへ返す。pending transactionを持つLayout変更は明示拒否する。layout/codeの共同candidate検証と失敗時の旧Module/State保持を試験する。今回のlayoutはint64 Q32.32 raw fieldsに限定する。一般ECSのlayout/pointer/job移行は後続対象。

CoreCLR/AOTの再起動はactual Build filesからcode identityを計算する。exact restoreは同codeのみ、`--allowCodeChange`は互換値/pending/journalをcandidateへ移し、code変更をCode/SimEpochとReplay branchへ記録する。native側は動的Assembly load/updateを実行しない。2版のProgram.cs原本・Project原本・ReloadCodeFactor/define・派生methodとactual build/publishコマンドを保存し、100再起動で交互に使用する。候補のrestoreと最初の入力suffixが成功するまで旧Runnerを保持する。

## GPUと計測の境界

Presentationはclip-space XY/UVの六頂点mesh、1×1 opaque nearest RGBA8 texture、固定ABIのSlang/SPIR-V。新Buffer/Image/View/Sampler/Descriptor/Pipelineを作成し、旧資源の最後の実submissionをFenceで確認して回収する。成功のみRenderEpochが進む。invalid/compile失敗は旧fullRGBAを保持する。GPUwait/device failureはpoison/restart-requiredへ送り、通常のcandidate rejectionとして続行しない。

資源ledgerは管理するmutable/transient Vulkan handlesとdriverが返したallocation requirementsを種類別に数える。device/targets等の固定部分・driver内部の全memoryは対象外。Disposeのledger live/allocation0とheap/RSS観測を区別する。各GPU frameは実readback PNG/RGBAとCPU100cycleのopaque canonical State/SHAを結ぶ。StateをGPUから変更しない。100cycle CPUとGPUは別実行で、操作を一つの対話SessionでinterleaveしたUX試験とは扱わない。

p95目標Data200ms/Asset2000ms/対応Code5000ms/再起動15000msは維持する。Data queue→boundaryは計測範囲にあるが、固定同期試験の外のユーザー入力待ち・file watcherや可視操作は測定していない。Compile/apply、GPU fence/draw/readback、actual process startup/restore/suffix/old exitとBuild/publishを分ける。100k検索/log/G2の旧未達はW20進捗から引き継ぐ。ARM64/Mobile/Mac/他GPU、watcher・可視操作、一般World Snapshotは未認証。
