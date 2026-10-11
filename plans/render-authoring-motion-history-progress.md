# Motion／View History併用の進捗

2026-10-11、`codex/webgpu`。[公開契約](../spec/render-authoring-motion-history-v1.md)／[制作例と操作](../assets/showcase/render-authoring-motion-history/README.md)。作業は`artifacts/worktrees/webgpu`。Windows CoreCLR／Vulkanの既存描画環境を維持し、rootの別作業branchを変更していない。

## 実装

共通PlanでMotionとView Color History、Shared Numeric Historyを併用できるようにした。前成功UVからHistoryを読む最小例は5作者Pass／4Retained診断Buffer／2History、固定数値状態1×1と通常opaque CPU Mesh2個。保存schema2、packet4、Motion table ABI、宣言上限と候補256MiB予算を維持する。

BrowserではHistoryのimmutable initialを追加し、cut／appearance／projection時にViewだけを読む初期値へ切り替える。実bindingのRun／Build／Asset／RenderEpoch／SimEpoch変更と巻き戻しは全Historyの初期化を優先する。guardとqueue／commitが成功するまでfront・世代・前Camera／poseを変更しない。明示要求は成功まで保持する。Windowsは既存History／MotionのscopeとFence経路を利用し、新しい通常描画実装へ置き換えていない。

事前レビューで、明示reasonの`cold`／`none`がsynthetic初回／無変更と混同される問題、`resetViewHistory('run-change')`が理由名だけでSharedを消す問題を修正した。privateな実不連続flagとAPIのscopeを分け、これらも新Browser確認へ含めた。

## 今回の確認

host18（新CPU13含む）、Windows63、Browser93が全て成功。対象BuildはTool12.21秒／Windows43.34秒、双方警告0／error0。旧0History suiteや全root／SDK／Nativeの確認を反復していない。結果原本は`artifacts/webgpu-motion-history`の`run-v2/site/build-report.json`、`windows-v1/report.json`、`run-v2/browser-report.json`。

同dirの`completion.json`に今回の10 receipt照合、17選択Source／6対象DLLのhashを集約する。全依存Source／全エンジン製品の認証ではない。専用previewは停止し、空stderrと停止済みPID記録を整理した。再利用する工具／package／shader cacheと結果原本は保持する。

Windows RTX4070 Laptop、121×81とfresh125×83 owner。同じC#とJSONからCookし、Motionが返したUVを使う独立Nearest／Clamp readerとColor blendを全pixelへ照合した。最大誤差1.1920929e-7（許容2e-5）、成功ColorのHistory storeはbit一致。cut／appearance／projectionはView、epoch／identity／巻き戻しは両方、clock／数値stepは継続、CPU不正binding／incarnation拒否後の旧History／Motion保持、通常readback0と回収を確認した。通常post GPU NaNのWindows rollbackを認証していない。Windows resizeは新ownerであり同ownerのin-place resize確認ではない。

Chrome Intel gen-12lp、121×81→125×83。同じ入力から前成功History読取とblendを照合し、最大sampling誤差1.1920929e-8／resolve誤差3.2782555e-8（許容2e-4）。Camera＋object移動は3591可視pixelでUV移動を確認した。cut／appearance／projectionとShared継続、epoch＋cut／pending View要求の全reset優先、巻き戻し／binding変更、任意reasonのscope、post NaN／失敗full resetの旧front・世代・Depth・前Camera保持と再試行、失敗候補回収、resize coldを確認した。JSON保存リンクからdownloadした原本をworkspaceへ同bytesでコピーした。

WebGPU run-v1は追加Cook4／process4、review修正後run-v2はCook0／validation Cook0。run-v1はBrowser未実行の準備物で、失敗GPU結果の置換ではない。Plan／Scene／C#とWindows製品は同じで、JSと新Browser fixtureだけを直したため、成功済みWindows GPU確認を繰り返していない。WindowsはCook5／compiler starts8／cache hit0。これをビルド高速化の比較や全Shader cache認証へ読み替えない。

## 短期費用・回収

各4warm／12frame。GPUと計測対象範囲が異なるためBackend間や前回工程との速度比較を主張しない。

|条件|GPU stage中央値／p95|wall中央値／p95|memory|
|---|---|---|---|
|Windows121×81|.050144／.053696ms|Capture .5345／.5934ms|native peak5,727,136bytes|
|Browser125×83|.262144／.262144ms|Draw11.5／13.60ms|logical peak5,421,364bytes、終了直前2,790,420bytes|

Windows GPU集計はreadback／diagnostic-copy／hostを除外し、Present／compositorを含まない。Browser GPU集計はCompute／guard／Forward／extract／postだけで、commit copy／resolve／Present／queue gaps／mapsを含まない。Browserの値はtimestampの粒度も含む。wallはそれぞれCaptureとvalidation待ちを含むDrawで、同じ尺度ではない。1080pや長期60FPSの認証ではない。

WebGPUのprivate initial追加は125×83で166,016bytes（Color166,000＋数値16）。通常画像CPU転送0。明示diagnostic Tensor／Depth readbackと16byte guard receiptは別集計。Windows2ownerのcreated／destroyedは180／180と146／146、live／allocation0。Browserはlive55→0、全logical bytes0、候補／旧owner／resizeを含む回収を確認した。

## 次

生成Geometryの前成功頂点対応を公開宣言へ接続する。その後、前成功Depth／Identityによるdisocclusionと作者が選ぶTemporal resolveを進める。現Validはrigid対応であり遮蔽判定ではない。Transparent、作者MaterialとのGPU組合せ、NativeAOT GPU／SDK／一般Gameplay WASM／他Target、海やVFX全体、1080p長期品質・性能と正式受入は別工程。
