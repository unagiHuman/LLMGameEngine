# デモのFreeCamera — 2026-10-11

WASDとマウスによる自由視点を、海固有の入力ではなく共通のWindowsデモhostへ実装した。[操作・公開契約](../spec/showcase-free-camera-v1.md)。右マウスで相対look、WASD移動、QE昇降、Shift加速、Fで作者カメラへ復帰。Esc／focus喪失／終了でcursor clip/captureを解除する。

## 実装

- 共通 `ShowcaseWindow` がwindow入力を収集し、既存stdio返信へ小さなDTOを追加する。マウスのcountはpipelined返信で累積して一回消費し、button-up返信で未消費countを消さない。
- ホストはSimulation時計とは別の実時間で移動し、元のprojectionと最新の照明を保持する。mode切替はTemporalをresetする。通常表示へ新しい画像転送・GPU資源を追加しない。
- 公開 `RenderSceneFrame.WithCamera` と任意 `IRenderLiveView.SetViewCamera` を追加。通常frame、初回／Reload候補のParameters前へ通知する。海の7入口は対応し、CameraLodの更新には作者のauto位置ではなく最終view位置を使う。
- 一般Cascadeを持つデモは、作者のShadow選択viewを明示して既存mapを再利用する。Shadow mapの自由視点への再fitは今回の実装ではない。

## Buildと通常確認

今回のRenderingは現workspaceの105 C#入力から新しくBuildした製品である。旧海工程の「19製品をそのまま再利用」とは区別する。Rendering.Liveと両デモhostも新Buildし、受理済みCore／Vulkanなどは再利用した。4対象Buildは警告0／error0。変更後のLive hostも警告0／error0で再Buildした。

最終実行製品は `artifacts/showcase-free-camera/build-v1/runtime-v4`。CPU math28、pipelined入力／source-generated IPC7がpassed。通常の静的hostはBuild確認、実window／GPU確認はLive海デモを代表に行った。全root／SDK／NativeAOT／他Targetの受入ではない。

[実入力結果](../artifacts/showcase-free-camera/input-check-v3.json)の13確認はpassed。1080p producer／1440×810共有表示37frame、実raw mouse count `(60,-20)` がconsumerからproducerへ届き、入力で12frame／全体13frameのCamera変更を確認した。固定time6・Simulation一時停止中でも移動し、最終Eyeは `(7,2,8)` から `(7,5.2652783,8)` へ上昇した。

Escでlook解除後もデモを維持、実focus喪失でclip復元、Fの切替、通常closeを確認した。producer／consumerのLive資源とAllocationBytesは0、共有NT handleは双方9開閉、retired ALCは0。通常Drawのreadback0は既存host guardが確認している。Capture2枚は診断取得である。[最終実画面](../artifacts/showcase-free-camera/input-run-v3/consumer/aureole-35.png)。短い入力確認であり、FPS／画質の認証や性能比較は行っていない。

## 失敗記録と残務

input-run-v1／v2は、sandbox側からの前面window取得ができず操作fixtureを止めた。各デモは3frameで正常close／全資源回収した。判定は緩めず、限定した自分のデモへの入力検証をsandbox外で行ったv3を最終結果とする。初回製品コピーにCPU起動を重ねてDLLが一時lockされた記録も保持し、後続runtimeを新しい場所に構成した。

Console内Game Viewの操作、一般moduleの追加のcamera依存Pass値、広域Shadowの追従／再fit、NativeAOT／SDK／他Targetの確認は後続。自由飛行には衝突や重力はなく、水中表現への自動mode切替も今回の対象に含まない。

確認したエンジンで起動するには[起動スクリプト](../artifacts/showcase-free-camera/start-demo.ps1)を使用する。各起動は新しい `interactive-*` へ出力する。
