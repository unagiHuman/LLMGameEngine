# Scene Flow

青いSphereと赤いBoxの二つの実シーンを公開DLLから切り替えるWindowsゲーム。Title／Play／Pause／GameOver／Retry、物理＋Logicの明示checkpoint、失敗した候補から現sceneを保つ経路を試す。

`EngineSdk/new-game.ps1 -Template scene-flow -Name MyFlow`で生成し、同SDKの`build-game.ps1 -Project <game> -Runtime CoreCLR`でBuildする。NativeAOTも指定できる。製品のDLLまたはexeへ`<SDK/shaders> <未作成の出力dir> [--self-test]`を渡す。self-testは60Presentで終了する。

ボタンで開始／停止／再開／Retry／別scene／保存／読込／Titleへ移る。20ゲーム更新後にGameOver。Nは別scene、Bは候補検証失敗を起こす。右dragで視点、WASD／QE・Shiftでcamera移動、F10で終了。Tab／Enter／SpaceでもUI操作できる。保存はセッション内のcheckpointと出力fileへ残す。別起動のfile pickerは含めない。

3game sourceのみをCompileする。保存はsceneが明示するPhysics＋Logicが対象で、Camera／UI focus／音声は含まない。ゲーム更新自体の跨owner atomic commit、Web／非同期読込は未対応。公開契約はSDKの`sources/spec/gameplay-scene-flow-v1.md`と`scene-gameplay-sdk-v1.md`を参照する。
