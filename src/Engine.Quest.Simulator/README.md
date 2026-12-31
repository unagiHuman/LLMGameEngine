# Quest 3 シミュレーター用ホスト

Windows x64 と Meta XR Simulator 76 用の開発用プログラム。共通リポジトリの公開 SDK、固定 dotnet と gpu-lock を使用する。通常のゲームや SDK の起動には OpenXR を要求しない。APK と WebXR API は未実装。

## 手順

SDK 公開後に公開版 new-game.ps1 で js-three を作り、build-game.ps1 で CoreCLR 版を作る。次の引数はゲームのビルド出力を指定する。以前の標準ページを使う場合は VR 対応の index.js が必要。エンジン側の作業フォルダに固定版 libnode-feed を用意しておく。

```powershell
$common = git rev-parse --path-format=absolute --git-common-dir
$dotnet = Join-Path (Split-Path $common) '.tools/dotnet/dotnet.exe'
& $dotnet build src/Engine.Quest.Simulator -r win-x64 -c Release -p:RestoreLockedMode=true
node src/Engine.Quest.Simulator/test-stereo.mjs
node src/Engine.Quest.Simulator/run.cjs C:/Games/.build/QuestStereoBox 3600 live
```

最後の引数の後に指定した絶対パスを子プロセスの XR_RUNTIME_JSON に設定できる。信頼するシミュレーターの JSON のみ使用する。既定ではインストール済みの 76 を使用する。PC の既定 runtime は変更しない。

- live は OpenXR の左右の姿勢と非対称視錐台、両手の aim と trigger を使用する。青は左、ピンクは右。押すと箱が緑に変わり、押した側へ振動を要求する。
- exercise は試験入力。60 フレーム以上で頭と手に移動を加え、左右の押下を重ね、手の消失と空フレームを模擬する。実際の操作の証明には使わない。
- fail-gpu と fail-eye は GPU 不一致と右目の転送失敗を注入する。非ゼロ終了と Live = 0 を確認し、live を再実行する。

実行ごとに共通 artifacts/engine-quest/stereo-* に session.log と session.json を保存する。正常時の stereo.png は提出前のキャンバスと同じ左右配置を持つ診断画像。各眼 840×880 を推奨解像度へ拡大する。同期転送を使うため性能測定には適さない。短い試験ではシェーダーの準備中に終了することがある。
