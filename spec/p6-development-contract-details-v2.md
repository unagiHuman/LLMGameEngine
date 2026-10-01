# P6 新ゲーム開発統合 — 採用DTOとの差分補遺 v2

2026-10-01。v1とそのfixtureは原bytesを保持する。本書と `tests/p6-development/fixtures-v2.json` は、coordinatorが実装開始前に採用した `artifacts/windows-foundation/p6-dev-adopted-preimplementation-20261001-163543-907/freeze-v2.json` の転記・差分明示である。本書作成時点では新実装Sourceの追加が開始しているため、本書そのものを実装前保存点とは称さない。元の採用時刻・原DTO・protocol・独立Goal数式・Source384ファイルのSHAは上記freezeへ結合する。

数値/画像の旧基準、Goal3→4とTick64→128の独立期待、dt、既存予算を変えない。v1と採用DTOが異なる以下の欄では、採用DTOの本補遺を適用する。

- Field4 gate.Enabledは `valueType:"bool"`, `boolValue:true|false`, `rawValue:null`。内部canonical boolを0/1に対応させるが、IPCでは文字列0/1をbool値として受理しない。`rawValue:"2"` はunsupported raw値の負対照。対象は実gate UUIDだけ。
- DevRunModeのserialized値は `paused/playing/stopped`。v1のrunningは説明用別名であり、ABI値として受理しない。GameState.Phaseとは別欄。
- LF UTF-8 request/replyは双方4MiBを上限とする。v1のreply8MiBは採用されない。必要なColor/Depth/ObjectId等を含む今回subsetの実payloadが上限に収まることを検査する。
- Persisted DevRuntimeState/DevSnapshotにはPID/Build/request identityを入れない。GameSave、edited/runtimeScene、tape/pending、Data/command journals、rule/visual/epochs/branchの全bytesを同logic新PIDへ一致させる。実disk Build/Source/appFiles/OSobservedPID/hostとframe identityはDevReply/DevCaptureContext/DevFrameKey等のobservationへ結合する。hot ActiveCode SHAとdisk Build SHAの分離は維持する。
- Reset branchは既存ReplayBranchの親・ChangeTickにreset直前Tickを保存する。子開始Tick0は新GameState.Tickから推定し、新StartTick memberを要求しない。

`DevRuntimeState` 末尾には `DevCommandRecord[] CommandJournal` を追加する。recordは `Ordinal/Action/Reason/AppliedTick/BeforeGameStateSHA/AfterGameStateSHA/DetailsJson`。Ordinalはrun内の一意連続受理順、初期journalは空、同logicrestoreでは全原bytesを保持する。PID/Build/self FullState SHAをrecordへ含めず、循環hashを避ける。accepted state mutation一回につき一record、reject/no-op/snapshot/capture/selectでは追加しない。codechangeは一branchと一recordだけ、Resetは親旧Tick・子Game0・DataRevision+1と一recordを保存する。DetailsJsonに失ったpending input/Dataの件数とcanonical content SHAを記録し、既存journal/historyは保持する。

本補遺は受理契約の緩和ではない。実candidate compile/ApplyUpdate/rebuild/restore/IPC/Forward asset交換の成立、失敗時oldPID/accepted state/frame保持、GPU failure poison、generated v2同公開経路、旧回帰の証拠は別の新runで検査する。
