# 汎用入力の記録／再生とLogic接続

2026-10-19。[49カテゴリの実装目標](instant-game-capability-roadmap.md)を継続し、P0-07と横断目標の入力保存／Logic接続を追加した。[公開契約](../spec/input-recording-logic-v1.md)。Windows CoreCLR／NativeAOTのCPU・独立DLL例を確認した限定対応。

## 変更

- Engine.GameplayにInputRecording／RecordedInputFrame／InputPlaybackとreflection不要のschema1 codecを追加。任意Action／Q32.32・edge、順序Pointer、exact float bits、surface、累積lossを保持する。16MiB／65,536frame／4,096Pointer、失敗Appendの以前の内容を維持する。
- Engine.Gameplay.SceneにLogicInputActionsを追加。任意名からraw／bool signalとPointer event countを既存のatomic LogicInputBatchへ接続する。未知Action、重複field、範囲、world／actor寿命は既存契約で拒否する。
- 独立DLLのみの[InputReplayStarter](../examples/InputReplayStarter/README.md)を追加。記録processと別processの再生を比較する。
- 既存Gravity InputTape、Action Map、Pointer controller、ECS codec、物理／Rendererは変更しない。新しいpublic APIは別fileへの追加。

## 検証

保存先は`artifacts/instant-game-input-replay-20261019/`。製品／Source hashと比較の集約は[input-replay-completion.json](../artifacts/instant-game-input-replay-20261019/input-replay-completion.json)。

|検査|最終保存先|実結果|
|---|---|---|
|CoreCLR CPU|`cpu-v4`|71条件passed。元9assemblyのCompileは`cpu-v1` 200.85秒・警告0／error0。UTF-16識別子検査を加えたGameplayだけ`cpu-v3`で3.66秒・警告0／error0、残り8DLL再利用。最終test-only Compile 7.75秒・警告0／error0|
|NativeAOT CPU|`native-v3`|実ILC／exeで同じ71条件passed。reflectionのJSON metadata依存なし|
|旧compiled APIの回帰|`legacy`|従来PointerPicking53、Input／Free Camera36を最終runtimeへoverlayしてpassed。test／gameの再Compileなし|
|独立DLL例 CoreCLR|`consumer-coreclr-v2`|ProjectReference0、game Compile2file、Build2.37秒・警告0／error0、記録と再生を別processで実行|
|独立DLL例 NativeAOT|`consumer-native-v2`|同じ9engine DLLを参照しgame2fileだけからILC／exe生成、別processで記録／再生|
|相互再生|`cross-native`／`cross-coreclr`|CoreCLR記録をNativeで、Native記録をCoreCLRで読み、同じ初期状態から同byteに再生|

CPU fixtureは日本語／補助平面Unicode、短いtap、device別axis／delta、focus取消、Pointer順序、往復dragと最後のUp、resize取消、overflow CancelAll／loss、同時touchを含む。実CPU Meshから再選択し、4Click／1DragStart／1DragEnd／2Cancel、score5を確認。これはscripted Mouse／Touch sampleであり実deviceの検査ではない。

CPUの10frame入力は両runtimeで同byte、SHA `ececa46cfbd5717e1ff7f37df088a0ec381d57fbd6315503c8a5218bf939adfd`。ECS保存2,201byteは同byte、SHA `e34cb22449f171dfac39cbcbf1054b0b9541b00c6f8f5773e258e23d34876af6`。同一初期状態からの読込前後もC#のSequenceEqualで比較した。

独立ゲームの6frame記録3,103byteは記録／再生・両runtime・相互再生で全byte一致、SHA `8e203e4f29071099ea0970b4e7a01cd8ef57616117c209b049e31a7fe4ed34ef`。ECS2,201byteも全byte一致、SHA `eb382c6fe46c96553841aa239ccf3475f889fa9bb1ce6d9267d91755914c0d39`。x=1 Q32.32、score1、look=16 Q32.32。Pointer fixtureとゲーム結果が異なるのは入力が異なるため。

未知Action、重複field、field範囲、foreign world、destroy／recreate、restoreで失効するmappingを検査。壊れた／重複／未知JSON、精度外raw、非有限float、sequence、surface、loss、size超過、不正UTF-16を拒否する。拒否前後の記録／world byteを比較し、以前の内容を保持した。byte上限を実際に満たす長い記録も検査した。

途中の`cpu-v1`は範囲違反が重複field拒否に先行するfixtureで停止した。duplicateの値を有効範囲に直して`cpu-v2`で67条件passed。UTF-16の置換によるidentity変化を防いだ4条件を追加し、さらにforeign Action集合の検査を有効なframe番号で通すようにして最終71条件とした。初回log・旧製品を削除せず保持する。

再実行は`eng/verify-input-replay.ps1`、独立例は`eng/verify-input-replay-consumer.ps1`。初回fixtureのpackage lock生成後はlocked restoreを使う。NativeAOTは固定C++工具とWindows SDKを既存helperから使用する。今回は新SDKのexportを行っていない。

CPU Mesh再選択の入力再生は、実deviceやGPUでの再生とは区別する。新Window SDKへのpicking／入力保存／Logic同梱、Web、Camera群、全ゲーム保存は継続。今回の追加を49カテゴリ全体の完了にはしない。
