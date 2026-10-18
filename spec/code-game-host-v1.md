# 2026-10-18追補

通常操作の方向はユーザー指定によりゲーム軸（+X右、+Z前）へ変更した。以下の画面基準の記載は前回実装の履歴。ポインターと3作品目の現行契約は[共通ポインター入力](code-game-pointer-v1.md)を参照。

# コード制作ゲームの共通ホスト v1

Lantern TrailとClockwork Crossingを同じWindows共有表示ホスト／WebGPUホストで実行する限定profile。ゲーム追加はC#の`CodeGameSession`実装とcatalog登録、素材・設定で行う。別の入力、通信、WASM export、float配列の実装は追加しない。

## 制作側とホスト側

`CodeGameSession`はゲームの更新、Save／Restore、状態JSON、`ForwardFrameInput`、通常／portableの`RenderAuthoringPlan`を提供する。`TrailSession`は既存Logic／Scene／Lookを接続する。`ClockworkSession`は独自LogicRecipeによる3レーンの往復、接触・復帰、勝利、赤い失敗pulse、法線に反応する独自Surfaceを持つ。公開Logic／Rendering APIだけで制作し、ゲームごとのVulkan／WebGPU処理は持たない。

このprofileの状態JSONは`tick`（整数）と`won`（bool）が必須。`summary`をゲーム側の進行表示に使い、Lantern Trailの互換表示だけ`count`へ対応する。`x`／`z`などの追加状態は作品側の検査情報。更新周期はこの初期profileでは64Hzに固定する。

`WebGpuScenePacket`が共通の52float CameraとInstance配列、32件×最大4ページへの変換を担当する。空Scene／128件超／特異な変換を拒否する。既存WebGPU側の単ページ上限、重複Object ID、混在Cameraの検査は維持する。

`eng/webgpu-sdk/common/CodeGameExports.cs`が共通C ABIを提供する。アプリ側はpartial factoryだけを設定する。既存`trail_*` export名は互換用に維持し、二作品とも同じbridgeを使う。既存GravityGate binary Browser SDKの受入profileを拡大したことは意味しない。今回は同じSourceホストの再利用を検証する。

## 画面基準の移動

`ScreenPlaneInput.Direction`が現在のCameraの投影を地面XZ上で逆変換する。右／左／上／下は画面上の方向。近景でも同じCameraから計算する。移動の長さを正規化して整数Q1024へ量子化し、決定論的Worldへ渡す。特異な投影は`INPUT_PLANE_EDGE_ON`で拒否する。リプレイ用`Tick`は従来のworld軸入力で、通常操作の`Controls`と区別する。

Webはphysical `code`を優先し、仮想キーの`key`を代替として扱う。短い押下は次の更新まで保持する。blur／非表示／reset／closeでは保持・押下を消す。`PlaybackGate`は操作の予約時と実行時にepoch・focus・終了状態を検査する。close開始後に予約済み描画を無効化し、現在実行中の処理の後でGPUとゲームを破棄する。

## 保存と検証

Web保存キーは`code-game:<gameId>:save:<saveSchema>`。envelopeにgameId／saveSchema／sourceHash／payloadを記録する。Source hashは来歴であり、見た目だけの変更は保存先を変えない。異なるゲーム・schemaは拒否し、World側でもRecipe契約を検査する。旧sourceHashキーのデータは削除・自動移行しない。Lantern TrailはQ1024入力への契約変更によりschema2、Clockwork Crossingはschema1。互換性のない旧Saveは明示的に拒否する。

WindowsもgameId／schema／Source来歴を持つenvelopeを原子的に置換する。Lantern Trailの既定データdirectoryは従来の`%LOCALAPPDATA%/LLMGameEngine/LanternTrail`、二作目は`.../clockwork-crossing`。F5／F9、プレビュー、CaptureなどはJSONと同じ実行・結果処理へ通す。未保存、破損、書込拒否は現在のWorld・描画を保ち診断を返す。GPU接続断は致命的障害として伝える。

`--verify-player`は常に一意な`verification/<id>`を使用する。`--data`指定時も検証用の親directoryとして扱い、その親の通常Saveやlast-runを変更しない。省略時はTemp以下。`--verify-player-fail`は最初の保存後に意図的に失敗させ、同じfinally回収を通す。

Webの自己検証は別のWASMゲームinstanceとメモリー保存adapterだけを使う。通常のSave／進行状態を変更せず、finallyで元の表示と停止状態へ戻す。フォーカス喪失・closeの方を優先する。

## 生成と対象

既存の`eng/publish-lantern-trail.ps1`と`eng/publish-lantern-trail-web.ps1`へ`-Game clockwork-crossing`を渡す。省略時はLantern Trail。WindowsはCoreCLR self-contained／Vulkan、Webは固定NativeAOT-LLVM／WebGPU。両方ともビルド時のSource／DLL／Cook／payload hashを固定する。二作目も同じmanifest・対応機能検査・Cook・配布処理を使う。

WebのShadow／Bloom／FXAA省略はゲーム作者が選んだportable Planとして診断に残す。Windowsとの画質一致や全Target対応を主張しない。性能、画像転送、数値guard、資源回収と画質の受理を分ける。別PC／別GPU／fresh browser profileの受入は別の検証単位。
