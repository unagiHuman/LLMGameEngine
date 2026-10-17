# 二作品の共通ホスト・保存と入力の境界

2026-10-18。PR #7の264eafaへのレビュー対応。作業先は`artifacts/worktrees/lantern-trail-gpu-view`の`codex/lantern-trail-delivery`。元rootの作業branchは切り替えず、HEAD・index・未コミット611entryが開始時と一致することを確認した。マージはこの工程では行わない。

## 実装

- Windows検証は、引数の有無にかかわらず専用の一意なdirectoryへ隔離。検証の親directoryにある通常Saveを触らない。
- WindowsキーとJSONを共通コマンドへ接続。未保存・破損・書込失敗を拒否応答とタイトル／Inspectへ返し、World・描画を保持する。GPU接続断は引き続き致命的障害。
- Webの`PlaybackGate`がfocus・pause・preview・closeと予約の有効性を管理。古いSpaceで再開しない。close開始後の予約描画を無効化し、実行中処理を排出してから解放する。
- Web自己検証は別WASMゲームとメモリー保存だけを使う。正常終了・途中失敗とも通常Saveと実行中Worldを変更しない。
- 保存はgameId／schemaを検査し、Source hashを来歴に分離。Lantern TrailはQ1024入力によりschema2。旧Saveは自動削除・自動移行しない。
- `ScreenPlaneInput`が現在Cameraから画面の右左上下を地面へ逆投影する。世界軸のリプレイと通常の操作を分離。Webは仮想キーの代替と短い押下の保持も追加した。
- 二作目`ClockworkSession`は異なる周期の3障害物、接触時の復帰、失敗pulse、ゴール、独自Surfaceをゲーム側C#だけで構成。既存Windowsホスト・manifest・Cook・Webホストを再利用し、共通`CodeGameSession`／`WebGpuScenePacket`／source-linkするWASM bridgeへ機械的な配線を集約した。

契約は[code-game-host-v1](../spec/code-game-host-v1.md)。従来GravityGateのbinary SDKが任意描画ゲームへ対応した、という意味ではない。

## 検証

証拠rootは`artifacts/lantern-trail-reuse-20261017/`。途中の失敗も別runとして保持し、新結果を旧製品へ付け替えていない。

|対象|結果／証拠|
|---|---|
|Windows保存・入力|`windows-safety-review/safety-report.json`の29条件passed。未保存F9・破損F9・書込不能F5をキー／JSONで実行し、同じWorldと共有Captureの画素を保持。実保持キー4方向、近遠Cameraの投影方向も確認。通常画像読み戻し0|
|既存通信と順序|`windows-boundaries-review/boundary-report.json`の15条件passed。2→Enter、Space二回、focus、実35秒lease、採用後終了／不正JSON／Release・返信欠落の回収順を再確認|
|Windows Player|Lantern Trailは8条件・208通常frame、Clockworkは8条件・101通常frame。Cook0、通常画像転送0、native owner全回収。`trail-default-player-report.json`、`final-clockwork-data/verification/**/player-report.json`|
|検証データ隔離|`default-player-isolation.json`で--data省略の通常Saveは不在のまま。`final-windows-isolation.json`で通常Saveのsentinel hashは成功・意図的途中失敗を通して一致。失敗runもnative回収true|
|共通Web状態機械|`host-lifecycle-final.json`の9条件passed。実際に使用するmoduleへ遅延Promiseを挟み、Space→blur、close後の予約描画拒否、成功／失敗時のSave隔離、Source変更後の保存到達、仮想キーを確認|
|実Native WASM|最終`site-publication/web-*/nativeaot-wasm.json`。206／99入力後にCoreCLRと状態・Save完全一致。二作目は2回失敗してからクリア。両作品とも近遠各4方向の実controls exportを確認|
|公開HTTPS|[ChatGPT Sites](https://llm-game-lab-lantern-clockwork.red-kiwi-9143.chatgpt.site)へowner-private公開。新しいHTTPS originでChrome／NVIDIA Lovelaceの実WebGPUを確認。ローカル確認と別に`https-*.json`を保存|
|配布とSource照合|`final-inventory.json`で各249入力が最終Sourceと一致、各52fileの配布payloadとSites配置が全byte一致|

最終Web Source hashは`3e3e2d6f65d91b3b0d9eaaeb57d705a9af1408a339d9c41c7d7b89cb8a08a48b`。Web payloadはLantern 3,496,572byte、Clockwork 3,456,642byte（自身のmanifestを除く）。Windowsはそれぞれ205file／90,040,209byte、205file／90,036,938byte。

## 製品と操作

- Windows：`artifacts/lantern-trail/review-ready/windows-trail/player/`、`windows-clockwork/player/`。同じexe名を各folderから起動する。配布ZIPは証拠rootの`LanternTrail-Windows.zip`／`ClockworkCrossing-Windows.zip`。
- Web：`artifacts/lantern-trail/site-publication/web-trail/site/`／`web-clockwork/site/`。Sitesの入口から作品を選ぶ。公開範囲は既定のowner-privateを維持。
- WASD／矢印は画面方向、Shiftはdash。Windows F5／F9で保存・読込。Webでは保存・読込button。フォーカス喪失後は明示再開する。

## LLM制作上の観察

二作目の制作では、障害物を160／208／256tickの異なる往復へ変更、失敗時24tickの赤いpulse、法線に反応する独自発光Surfaceをゲーム側に追加した。入力、通信、float配列、WASM exportを二作目用に追加していない。これらの表現のためにエンジンの新しいShader演算を追加していない。

制作中は`LogicFrame.Tick`、`ForwardGeometry`、`ShaderGraphBuilder`、`ForwardContracts`、`LogicWorld.Restore`などの定義を参照した。APIを参照せず制作できたとは評価しない。基盤統合中にEcsExceptionのnamespace、移動したsource-link、仮想キーの扱いを修正し、固定RID指定を一度訂正した。人によるコード修正はこの工程では受けていない。三課題だけの参照量・修正回数を分離した盲検評価は未実施で、今回の制作記録と区別する。

## 限界

別PC・別GPU・fresh browser profile・モバイルでの実行は未確認。同じPCの新しいHTTPS originでの確認を、その代わりにしない。Webは作者が選んだShadow／Bloom／FXAA省略版で、Windowsと同画質ではない。数値guardの読み戻しは画像転送0と別計上。全engine suite、一般的な描画品質、長時間の安定60FPSは認証していない。

二作目の絵はスタイライズしたprototype。HTTPSの実Camera近景等倍PNGでは球と床の接触が弱く浮いて見え、Web省略版は影がなくtileの斜辺にaliasingも残る。総合画質は未受理。近景／全景の観察と起動・クリアを、自然な接触・影・短い距離移動を含む総合画質の受理に読み替えない。全Targetや独立した任意ゲーム制作SDKへの対応も残務。
