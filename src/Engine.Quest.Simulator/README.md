# Quest 3 VR 作業台

Windows x64、PowerShell 7.5+、Node 24、Meta XR Simulator 76、Vulkan を使う開発用ホスト。共通リポジトリの .tools/dotnet、artifacts/gpu-lock と、ホストの作業フォルダにある .tools/libnode-feed が必要。OpenXR Loader はホストにのみ入る。

公開済み SDK で作った js-three のフォルダを指定する。既存プロジェクトを自動で VR に書き換える処理はない。今回のテンプレートでは、通常の Windows・Web は従来の箱、シミュレーターでは VR 作業台が開く。

```powershell
pwsh -NoProfile -File eng/run-quest-sim.ps1 -Project C:/Games/Workshop -Frames 3600
pwsh -NoProfile -File eng/run-quest-sim.ps1 -Project C:/Games/Workshop -Mode restart -Frames 72
node src/Engine.Quest.Simulator/test-stereo.mjs
```

ゲームの manifest が指す公開済み SDK で CoreCLR 版をビルドし、新しい兄弟フォルダ .build/quest-sim-* を作る。既存の製品には上書きしない。ホストはエンジンの作業フォルダでビルドされる。RuntimeJson は信頼できるシミュレーターの JSON だけを指定する。XR_RUNTIME_JSON は子プロセスのみ有効。

## 操作

- 左右のグリップで近くの箱かレイの先の箱をつかむ。動かして離すと手の速度で飛ぶ。箱の衝突は回転なしの簡易計算で、床・天板・箱同士に対応する。
- 左スティックを倒すと移動できる場所に緑の輪が出る。離すと移動。箱をつかんでいる間は移動できない。
- 左右いずれかのレイを右の回転矢印に合わせてトリガーを押すと、箱と立ち位置が戻る。A / X でもリセット。B / Y は立ち位置だけ戻す。
- ライブ操作はシミュレーター側で Quest 3 の Touch 入力を使用する。物理デバイスでの検証は含まない。

## 接続範囲

quest.mjs は Three.js r174 用の WebXR の一部を提供する。immersive-vr と local に限定し、renderer.xr.setSession、getController、getControllerGrip、setAnimationLoop を利用する。aim と grip は別々に追跡し、grip が無効なら aim を使用する。xr-standard の buttons は 0 がトリガー、1 がグリップ、3 がスティック押下、4 と 5 が A/X と B/Y、axes の 2 と 3 がスティック。セッションは 1 つだけ。ブラウザーの全 WebXR API、ハンドトラッキング、APK は含まない。

## 検証

live は実際のランタイム入力。exercise は 60 フレーム以上で移動・両手の操作・トラッキング消失・空フレームを模擬する。restart は同じゲームと描画デバイスで OpenXR セッションを作り直して同じ試験を 2 回行う。短い試験を繰り返す場合、ビルド済みの出力を指定して node src/Engine.Quest.Simulator/run.cjs GAME_OUTPUT 72 restart を使用できる。fail-gpu と fail-eye は意図的な失敗を起こす診断用で、非ゼロ終了と Live = 0 を確認する。

各回の共通 artifacts/engine-quest/stereo-* に session.log、session.json、正常終了時の stereo.png を記録する。各眼 840×880 から推奨解像度へ拡大する。同期転送を行うため性能評価には使用しない。Simulator 76 は Vulkan enable2 とセッション終了時の空間の警告を出すことがある。アプリの local 空間 1 個と操作空間 4 個はログのハンドルを照合して確認する。
