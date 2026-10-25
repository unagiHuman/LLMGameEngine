# Scene Events

共通Event／Triggerを公開DLLから使うWindowsゲーム。実物理のEnter／Stay／Exit・contact impulse、Action／UI／PointerをLogicへ接続し、Pickup／Doorと保存されたonce／cooldownを試す。

`EngineSdk/new-game.ps1 -Template scene-events -Name MyEvents`で生成し、同SDKの`build-game.ps1 -Project <game> -Runtime CoreCLR`でBuildする。NativeAOTも指定できる。製品のDLLまたはexeへ`<SDK/shaders> <未作成の出力dir> [--self-test]`を渡す。self-testは40Presentで終了する。

黄色の領域内でEを押すと扉が開く。左clickでUI／3D選択、Tab／Enter／SpaceでUI操作。右dragで視点、WASD／QE・Shiftでcamera移動。F10で終了する。

4game sourceのみをCompileする。event-historyはLogic再生用で、Physics／Logicのsnapshotは別owner。Camera／UI／音声を含む全game checkpointやWebは未対応。公開契約はSDKの`sources/spec/gameplay-events-v1.md`と`scene-gameplay-sdk-v1.md`を参照する。
