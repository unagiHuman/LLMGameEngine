# Browser Host Starter

同じ `IGameHostClient` をCoreCLR／Windows NativeAOT／実WASMで実行するG7の最小例。固定更新・入力保留／一度消費・停止復帰・checkpointと既存AudioMixerを接続する。WebGPUの3形状はclient側の機能確認用描画。

```powershell
pwsh -File eng/build-browser-host.ps1 -Runtime CoreCLR -OutputDirectory artifacts/my-host-core
pwsh -File eng/build-browser-host.ps1 -Runtime NativeAOT -OutputDirectory artifacts/my-host-native
pwsh -File eng/build-browser-host.ps1 -Runtime Wasm -EmsdkRoot artifacts/worktrees/webgpu/.tools/emsdk -OutputDirectory artifacts/my-host-wasm
pwsh -File eng/publish-browser-host.ps1 -Product artifacts/my-host-wasm/product -OutputDirectory artifacts/my-host-site
pwsh -File eng/play-browser-host.ps1 -Site artifacts/my-host-site
```

最初の2commandはportable検証も実行する。WASMは `eng/verify-browser-host-wasm.cjs <product> <CoreCLR verification.json> <new-output>` で実Node実行し、CoreCLRと状態／save／PCMを比較する。新checkoutでは固定工具を準備し、EmsdkRootを実際の固定工具へ合わせる。

http://127.0.0.1:8787/ を開き、画面をclickして右drag／WASD・QE、Spaceを使う。近景／遠景・Pause・保存／復元・動作検証・終了buttonを用意した。動作検証には明示時計と合成DOM入力を使い、保存／trace／PNGをpreviewの診断先へ記録する。人の実device／聴取・全GPU frameの60FPS認証ではない。

公開契約は [browser-game-host-v1](../../spec/browser-game-host-v1.md)。Windows／Webの全Scene API・全template移植、Web SDK配布、Gamepad・複数touch、AudioWorklet／streaming・3D音と完全checkpointは継続する。
