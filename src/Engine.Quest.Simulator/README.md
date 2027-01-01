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

作業台の既定は等倍、単一サンプル、直接描画。標準、基本、線のマテリアルの投影を gl_ViewIndex で切り替え、どちらかの眼に見える物体を描く。透明物のソートは左眼基準。独自シェーダー、後処理、MSAA を使うゲームは対応を確認するまで renderEye のみ登録する。renderStereo を登録しない既存ゲームは変更不要。

C# では VulkanXRGame の SupportsMultiview を有効にし、RecordStereo で ViewMask=3 のパイプラインとビュー別の変換を使う。非対応環境用の RecordEye も実装する。NativeCheck は左右別描画の互換性試験。

## 固定フォービエイテッドレンダリングと動的解像度

開発ホストの既定は FFR 無効、推奨サイズの 100% 固定。新しい PowerShell で設定する例。

```powershell
$env:ENGINE_XR_FFR='medium'
$env:ENGINE_XR_DYNAMIC='1'
$env:ENGINE_XR_GPU_US='8000'
pwsh -NoProfile -File eng/run-quest-sim.ps1 -Project C:/Games/Workshop -Frames 720
```

- ENGINE_XR_FFR は off / low / medium / high。直接描画・単一サンプルの Three.js 用。C# マーカー試験では無効。動作経路は session.json の quality.method で確認する。
- VulkanVRS は VK_KHR_fragment_shading_rate のアタッチメントに 1×1 と 2×2 を指定。両眼とも中央は等倍、楕円の外側でシェーダーの実行頻度を下げる。楕円の半径は各辺の半分の 88 / 70 / 52%。視線追跡は使わない。
- MetaDensity は [Meta の OpenXR 拡張](https://developers.meta.com/vr/documentation/native/android/os-fixed-foveated-rendering/) と VK_EXT_fragment_density_map、非サブサンプル画像対応を要する。ランタイムから受け取る密度マップと描画領域の中心を保つため、ここでは固定倍率を使う。Simulator 76 ではこの経路と実機の動作は未検証。両経路とも利用できなければ Off。
- ENGINE_XR_SCALE は 70〜100 の整数。固定時はその倍率でスワップチェーンを作成。ENGINE_XR_DYNAMIC=1 で動的にすると初期倍率になる。推奨サイズの画像の一部に直接描画し、各眼の提出矩形も同時変更する。解像度を戻せるよう、カラー画像の確保サイズは維持する。
- ENGINE_XR_GPU_US は両眼分の目標 GPU 時間（1000〜13000 µs、既定 8000）。予測周期の 75% を上限とする。目標の130%を3枚連続で超えたら、最小のGPU時間と目標の比から画素数を見積もり、最大20ポイント下げる。通常の調整では最初の24枚と変更後12枚を除外し、GPU の移動平均が目標の105%を8枚連続で超えたら5ポイント下げ、72%未満が60枚続けば5ポイント上げる。計測値が無い場合は維持。CPU やコンポジターの負荷でフレームが遅れても GPU に余裕があれば下げない。
- timing.csv はセッション、フレーム、倍率、両眼の GPU 時間、xrWaitFrame 復帰から xrEndFrame 完了までの時間、予測周期。各セッション最後の1枚は画像保存を含むので比較対象から外す。PC での結果は実機の持続性能を示さない。

## 検証

live は実際のランタイム入力。exercise は 60 フレーム以上で移動・両手の操作・トラッキング消失・空フレームを模擬する。restart は同じゲームと描画デバイスで OpenXR セッションを作り直して同じ試験を 2 回行う。短い試験を繰り返す場合、ビルド済みの出力を指定して node src/Engine.Quest.Simulator/run.cjs GAME_OUTPUT 72 restart を使用できる。fail-gpu と fail-eye は意図的な失敗を起こす診断用で、非ゼロ終了と Live = 0 を確認する。

各回の共通 artifacts/engine-quest/stereo-* に session.log、session.json、正常終了時の stereo.png を記録する。各眼の推奨解像度で描画し、最終フレームだけ画像を読み戻す。同期描画を行うため性能評価には使用しない。Simulator 76 は Vulkan enable2 とセッション終了時の空間の警告を出すことがある。アプリの local 空間 1 個、view 空間 1 個と操作空間 4 個はログのハンドルを照合して確認する。

## 差分転送とフレーム間隔の確認

CPUが内容を所有する頂点・索引配列は `EngineXR.createBufferStream` で更新できる。VAOを選んでから `upload` を呼ぶ。更新後も同じバッファーが対象にバインドされる。頂点や索引の有効な個数はゲーム側で管理する。

```js
const indices = EngineXR.createBufferStream(gl, {
  target: gl.ELEMENT_ARRAY_BUFFER, reserveBytes: 8192
})
// 更新時。新しい配列でも前回と同一ならバッファーへの書き込みは0バイト。
gl.bindVertexArray(vao)
const sentBytes = indices.upload(indexArray)
gl.drawElements(gl.TRIANGLES, indexArray.length, gl.UNSIGNED_INT, 0)
// このメッシュを破棄するとき
indices.dispose()
```

既定は ARRAY_BUFFER と DYNAMIC_DRAW、追加の予約領域は0バイト。入力はTypedArrayまたはDataViewで、関数が戻った後に配列を変更したりワーカーへ返したりできる。バイト単位で前後の一致範囲を除いた連続領域を送る。縮小した後に長さを戻すときは再び有効になる末尾も送信する。比較用メモリの上限は1本あたり maxCacheBytes（既定4 MiB）で、超えた配列は毎回全体を送る。関数は送信したデータのバイト数を返す。buffer は他のコードやGPUから書き換えない。静的データや毎回全体が変わる配列には通常の bufferData が使える。

シミュレーターは timing.csv に加えて cadence.csv にセッション別の予測表示時刻、予測周期、次の予測表示時刻までの差をnsで記録する。各セッションの最後の間隔は空欄。session.json の cadence に全提出（all）と先頭30組・最後の画像保存1組を除いた区間（steady、残りがない場合はnull）の集計が入る。処理時間のP95・P99は切り上げ順位。overBudget はそのフレームの予測周期を超えた処理数、longIntervals は間隔が1.5周期を超えた数、estimatedSkippedPeriods は周期数に四捨五入して1を引いた正の値の合計。submissionsPerSecond は次の時刻がある間隔数をその時間の合計で割った値。予測時刻からの推定で、実機の表示回数ではない。セッションの再開をまたいで差を取らない。

単体確認はリポジトリ直下で次を実行する。

```powershell
node src/Engine.Quest.Simulator/test-buffer-stream.mjs
node src/Engine.Quest.Simulator/test-cadence.cjs
./.tools/dotnet/dotnet.exe run --project tests/JsUploadArena -c Release
```
