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

Engine.XR がカメラ、頭部、左右のコントローラーの型を定義し、Engine.XR.OpenXR が OpenXR のセッション、入力同期、スワップチェーン取得と提出を行う。各眼の Vulkan 画像を sRGB カラーアタッチメントに使う。ゲーム更新は両眼で 1 回。対応ゲームでは両眼をまとめて描画し、非対応時は左右を順に描画する。座標は右手系、前方 -Z、単位はメートル。基準は LOCAL、頭部は VIEW を予測表示時刻に取得する。

C# では VulkanXRGame を継承し Update と RecordEye を実装する。RecordEye は動的レンダリングの中で実行され、コマンドバッファは呼び出し中だけ有効。NativeCheck.cs が JavaScript を起動しない例。ホストをビルドした後、node src/Engine.Quest.Simulator/run.cjs --native 72 live で実行できる。中央と両手のマーカーを左右別々の投影で描く。

JavaScript では EngineXR.register に update、renderEye、必要に応じて blur と stats を渡す。update の left と right は未追跡時に null。aim と grip は位置 xyz と回転 xyzw。trigger、squeeze、x、y、primary、secondary、stickPressed を渡す。renderEye は eye、width、height、pose、projection を受ける。Three.js は通常のカメラで線形色を出力する。旧セッション API を使うゲームは新しいテンプレートに合わせて更新する。

## Vulkan Multiview

新しい作業台は renderStereo(left, right) を登録する。左右とも renderEye と同じカメラ形式。Vulkan が 2 ビュー以上に対応し、左右の推奨サイズが等しく、ランタイムが 2 層スワップチェーンを作成できるとき、1 回のシーン描画と GPU 完了待ちで両眼を提出する。左がレイヤー 0、右が 1。session.json の multiview にセッションごとの選択を記録する。比較時は起動前に $env:ENGINE_XR_MULTIVIEW='0' を設定し、終了後に元に戻す。

作業台は等倍、単一サンプル、直接描画。標準、基本、線のマテリアルの投影を gl_ViewIndex で切り替え、どちらかの眼に見える物体を描く。透明物のソートは左眼基準。独自シェーダー、後処理、MSAA を使うゲームは対応を確認するまで renderEye のみ登録する。renderStereo を登録しない既存ゲームは変更不要。

C# では VulkanXRGame の SupportsMultiview を有効にし、RecordStereo で ViewMask=3 のパイプラインとビュー別の変換を使う。非対応環境用の RecordEye も実装する。NativeCheck は左右別描画の互換性試験。

## 検証

live は実際のランタイム入力。exercise は 60 フレーム以上で移動・両手の操作・トラッキング消失・空フレームを模擬する。restart は同じゲームと描画デバイスで OpenXR セッションを作り直して同じ試験を 2 回行う。短い試験を繰り返す場合、ビルド済みの出力を指定して node src/Engine.Quest.Simulator/run.cjs GAME_OUTPUT 72 restart を使用できる。fail-gpu と fail-eye は意図的な失敗を起こす診断用で、非ゼロ終了と Live = 0 を確認する。

各回の共通 artifacts/engine-quest/stereo-* に session.log、session.json、正常終了時の stereo.png を記録する。各眼の推奨解像度で描画し、最終フレームだけ画像を読み戻す。同期描画を行うため性能評価には使用しない。Simulator 76 は Vulkan enable2 とセッション終了時の空間の警告を出すことがある。アプリの local 空間 1 個、view 空間 1 個と操作空間 4 個はログのハンドルを照合して確認する。
