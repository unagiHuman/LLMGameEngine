# 共通Gameplay APIのSDK接続

2026-10-19。G3のEvent／Gameplay Kit／Scene Flowを配布SDKへ接続した。Windows CoreCLR／NativeAOT、Sourceなし・空NuGet展開cacheから3templateの生成／Build／実windowを確認した。[公開契約](../spec/scene-gameplay-sdk-v1.md)。49カテゴリのgoalは継続中。

## 配布製品

最終SDKは`artifacts/instant-game-gameplay-sdk-20261019/EngineSdk-v3`。通常の`eng/engine.ps1 sdk build --output <new-dir>`でexportした。15profile／520payload／548,027,109byte、参照snapshot2,154file。manifest SHA256は`fac79de4f62697066c40c177794d01faa99a400a49418a9b9640a5d67fc8bf46`、SourceFingerprintは`47ea069fc3a0c112c56d32eab2c5b12c9c56ebcef54e17f2ef1f7d70044fbc9c`。

最終exportは`artifacts/binary-sdk-export/619fca59b6e54722a80cab10addaa93f/report.json`のpassedを確認。既存4familyの閉包・generator・固定Shader／Materialを準備し、Compileの警告／errorは0。scene-windowの両runtime各15DLLを旧音声SDKと比較し、Scene1DLLだけ変更・他14同byte。途中SDK v1／v2ともこの30DLLは全byte一致し、違いは生成templateの修正である。既存SDKを上書きしていない。

|Template|schema|game Compile|factory／serializer|
|---|---:|---:|---|
|scene-events|14|4|SceneGame.Create／MutableRigidSession|
|scene-kit|15|4|SceneGame.Create／MutableRigidSession|
|scene-flow|16|3|SceneGame.Definitions／GameplaySceneFlow|

11engine assemblyの公開閉包と既存scene-window familyを共有する。descriptor・code・README、schema検証／factory選択、export／new-game wrapperへ追加した。旧12templateは維持する。SDK内の文書はexport時の準備版snapshotであり、consumer実行後の結果はこのcheckoutとcompletionへ残す。SDKのsnapshotを後書きで変更しない。

## Source不要の実行

`eng/verify-gameplay-sdk.ps1`はbinary payloadだけをcheckout外の`C:/Users/tiger/AppData/Local/Temp/lgg-a48e7733/S`へ配置した。engine `src`と参照`sources`なし、NuGet展開cache `P`が空の状態から、`G/events`／`G/kit`／`G/flow`へ生成した。各game manifestを最終SDKのSHA／profileへ固定し、Compile4／4／3・ProjectReference0、全Compile itemが各game内であることを確認。NativeAOTは配布ILとgameをILC／linkする。

|両runtimeそれぞれの結果|Event|Kit|Flow|
|---|---:|---:|---:|
|実Present|40|40|60|
|Score|113|13|7|
|主な結果|Pickup1／Door1／接触1・再生成功|HP85／Timer0／Goal完了・再生成功|red／Play／Timer13／Physics28|
|Renderer回収|230/230|238/238|666/666|
|Presenter／window handle|24/24・9/9|24/24・9/9|23/23・9/9|
|Font native回収|117/117|136/136|619/619|

Flowは保存2／読込1、GameOver→Retry、候補失敗時保持、Title復帰、古いUpの発火抑制とscene7/7回収も確認した。全6runでF10の実Win32入力から終了Actionを検査。Event／Kitのworld clickは静的な扉を実Cameraで投影し、同frameのDown／Upで検査した。通常描画の画像readback／CPU転送0、診断captureのみ別途使用。固定回数の検証であり、実時間60FPSの認証ではない。

## 公開API・保存・互換

配布DLLでEvent67／Kit65／Flow53条件を両runtimeでpassed。最初の配布DLLで実施したCPU検査を、最終SDKと両runtime30DLLの全byte一致により照合した。保存／破損拒否／rollback・recipient報酬・HP回復／Timer／Goal・候補失敗時保持／Pause停止／Retryなどの範囲は、各機能の進捗とCPU logを参照する。

CPUの10保存file組と、実windowの物理／Logic／checkpoint／結果／Flow traceの10組は両runtime全byte一致。最終runではEvent／Kitの完全履歴とUI traceの4組も一致し、計24組の一致を確認した。Event／Kitは各完全履歴から保存Logicへの再生も行う。最終Kit Logic SHAは`70b72de849378d5324a690bbd9bb0f2b10ba04b158c174f74f6c254703131b7b`、Flow finalは`ab1cf3a472b54ef52711003d0e9515aa2b888b65a9517f2dbf2e39c824227982`。

最終配布generatorと旧音声SDK generatorで、既存12templateの生成125fileが全byte一致。新3templateそれぞれid／source欠落／overlay欠落／serializer違いの計12descriptorを、game fileを書き出す前に拒否した。公開APIの参照Source10fileとraw template20fileも、SDK／export manifest／現在の制作入力で照合した。

## 近遠・移動と未受理の画質

最終Flowの両runtimeと、Event／KitのCoreCLRで近景・移動・遠景のnative1920×1080を実閲覧した。全22capture組の元RGBAも両runtime間で比較した。同じSource／runtime製品・scene・照明／色処理・self-test clock／dt・解像度、Historyなし。camera以外にも時刻が進む条件である。

Event／Kitはhover各1pixel／最大16階調、far各3pixel／最大26、他各5枚は同画素。FlowはTitle3pixel／最大73、Pause2pixel／最大1、移動1pixel／最大26、他5枚同画素。原因を断定せず、小さな差をそのまま保存した。黄色のdebug trigger volumeと物体の交差、簡略な陰影／接触は残るため、自然なscene・写実・海の画質は未受理を継承する。

## 途中の失敗と修正

- local generator v1は限定Build後の依存DLLが不足して起動に失敗。受理済み閉包へ限定Buildを重ねたv2から検証し、最終SDKは通常exportを使用した。
- consumer v1では実windowのUI trace／履歴をrun間の完全一致条件にして停止した。354eventを全件読んだ診断では、scoreのUI Exitが13／15frameに届く差だけで、物理／Logic／結果は一致し各履歴の再生も成功していた。実入力到着時刻とゲーム状態の決定性を区別し、完全な履歴を保持した。ゲームへ渡すeventを削っていない。
- SDK v1のconsumer v2は6run完了。その後、F10のcontrol名が既存Windows adapterと不一致であることを発見し、`key-79`へ修正。SDK v2からF10の実入力assertを追加した。独立Flow例も同じ結線へ修正した。
- SDK v2のconsumer v3はworld click0／Score112で停止。動く対象の遮蔽やDown／Up間のOS Moveによるdrag化を検査の原因候補とし、静的な扉へ同frameで完全clickを送る形へ修正。Event／Kitの独立例も同じ修正を行った。修正後の生成2gameを実windowで先に確認し、SDK v3のconsumer v4で6run完了した。

失敗記録・途中SDKを保持し、成功した最終保存点へ付け替えない。

## 起動と保存点

```powershell
pwsh -File artifacts/instant-game-gameplay-sdk-20261019/EngineSdk-v3/new-game.ps1 -Template scene-kit -Name MyKit
pwsh -File artifacts/instant-game-gameplay-sdk-20261019/EngineSdk-v3/build-game.ps1 -Project MyKit -Runtime CoreCLR
```

表示された製品のDLL／exeへ`<SDK/shaders> <未作成run-dir> [--self-test]`を渡す。`scene-events`／`scene-flow`も同じ入口。右dragで視点、WASD／QEとShiftで移動、F10で終了。詳しい操作は各templateのREADMEを参照する。

|記録|artifacts/instant-game-gameplay-sdk-20261019以下|
|---|---|
|最終SDK|EngineSdk-v3|
|Sourceなし6run・binlog・計44PNG|consumer-v4|
|公開API CPU|events-cpu-*／kit-cpu-*／flow-cpu-*（各runtime v1）|
|生成互換・拒否|generator-compat-v4/report.json|
|Source／template／DLL照合|reference-proof-v3.json|
|初回UI履歴差の診断|history-audit-v1/audit-final.log|
|最終再照合|completion.json／eng/record-gameplay-sdk-completion.ps1|

次はG4のCamera／Tween／2Dへ進む。Web host、Camera／UI／音声を含む全game checkpoint、跨owner simulation更新atomic commit、非同期scene読込と自然な描画品質は残る。P0-13〜15はWindowsのSDK経路を確認した限定対応として記録する。
