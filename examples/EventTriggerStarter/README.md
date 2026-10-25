# 接触・入力から扉を開く独立ゲーム

4game C#／11engine DLL参照、Engine ProjectReferenceなし。[共通Event API](../../spec/gameplay-events-v1.md)／[実結果](../../plans/instant-game-events-progress.md)。

青い球が自動で進み、黄色のTriggerへ入ると一度だけ10点。赤い扉への実接触impulseを数え、黄色の中でEを押すと100点を加えて扉のcollider／描画を除去する。「加点イベント」やworld clickも同じ共通event形式でLogicへ流す。Tab／Shift-Tab・Enter／SpaceでUI、右dragでCamera、WASD／QEで視点移動、Shiftで加速、Qで終了する。球の移動は操作対象と別の自動物理例である。

```powershell
pwsh -NoProfile -File eng/verify-event-scene.ps1 `
  -EngineProductRoot artifacts/instant-game-events-20261019/runtime-v3 `
  -ShadersRoot artifacts/instant-game-audio-sdk-20261019/EngineSdk-v1/shaders `
  -OverlayShadersRoot artifacts/instant-game-audio-sdk-20261019/EngineSdk-v1/shaders `
  -Runtime CoreCLR -OutputDirectory artifacts/events/my-new-run
```

NativeAOTは`-Runtime NativeAOT`。self-testは40Present、4physics step／Present、E入力、Pickup1／Door1／正の接触／Score113、UI3／world Click1／取消1、resize／Focus／AnchorとCamera近遠／移動を検査する。記録した40個のevent batchを新しいLogicへ流し、同一保存bytesを確認する。これはevent→Logic再生で、物理や画面の再生ではない。

通常の手動操作は生成productの`EventTriggerStarter.dll`を固定dotnetで、または`EventTriggerStarter.exe`を直接実行して、`<base-shaders> <overlay-shaders> <new-output>`を渡す。`--self-test`を省略する。manualでは履歴を蓄積しない。self-test履歴は4096frame以内、`event-history.bin`は各GEVENT01のLE32長さ＋本体の列。`session.bin`／`logic.bin`はそれぞれのownerの保存、`event-result.txt`は機能結果である。

黄色の板は可視化したTrigger volumeなので、球／壁と交差する。描画と接触の自然さ・写実画質の受理には使わない。hostは校正用の固定step数で、実時間追従や60FPSを認証しない。音声SDKは新event APIを含まないため、この例では上記runtime製品を使う。G3の共通Gameplay Kit／Scene Flow／全game checkpoint／SDKは継続する。
