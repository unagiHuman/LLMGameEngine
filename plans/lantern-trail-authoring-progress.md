# Lantern Trail：部品から制作ループへ（2026-10-17）

後続の[共有GPU表示への接続](lantern-trail-gpu-view-progress.md)で通常表示の読み戻しを除き、expectedRevisionを追加した。以下はPR #5時点の制作記録として保持する。

公開制作APIだけで、入力→移動→3アイテム回収→門→クリアと、昼夜の試行→同条件Capture→採用／取り消しを接続した。main `9ef67ed`を基点に独立branchで制作し、エンジンsource・既存の未コミット変更・既存budgetを変更していない。

[制作契約](../spec/lantern-trail-authoring-v1.md)／[起動・操作・JSON要求・最小C#例](../src/Samples.LanternTrail/README.md)。`eng/lantern-trail.ps1 -Action Play`で起動、`-Action Verify`と`-Action Smoke`が代表検証入口。

## できたこと

- `LogicInputBatch`で量子化入力、`ILogicRule`の明示順序で移動／回収／勝利、`LogicSnapshot`から`RenderSceneBuilder`へ位置・表示・門・ランプ・材質を反映する。
- movement slotだけで歩行／ダッシュを差し替える。回収／勝利と描画は同じ実装。ルール変更のhot reloadや異なる契約のSave読み替えは追加しない。
- 共通`RenderAuthoringBuilder`から独自発光Surface、独自色Shader、Bloom／Tone／FXAAを作る。ゲームlibraryにVulkan依存はなく、実Cook／GPU候補／WindowはWindowsホストへ限定する。
- Windowのキー操作と`request.json → response.json`で、現在の設定を取得し、任意の照明・色設定を候補表示し、Captureして採用／取り消しできる。候補中はTickを停止する。JSON更新のsequence／サイズ／再送・更新検出を持つ。
- 画像とSave／Scene／Plan、Source／DLL hash、Tick／Seed／Camera／解像度／履歴条件を対応付ける。履歴は0、比較の準備は2frame。通常Drawの再Cook／画像転送不要と、GDIプレビューの毎frame転送を区別する。

ゲーム側C#は約300行（ルール106、Scene約100、Geometry53、Look約40行）。Windowsの実行・制作hostは約400行、代表検証約140行。短い起動例だけを制作に必要な実装量として数えない。

## 実行証拠

最終runはrootの`artifacts/llm-collect-game-20261017/final-v7/`。旧runは別Sourceとして保持し、新しい結果を付け替えない。

- Windows CoreCLR／固定.NET 10.0.401。対象7project閉包のBuild、警告0／エラー0。固定Shaderは同branchから`eng/build-pipeline-shaders.ps1`で生成し、実行driverが製品hashを保存する。
- Verifyの25条件：歩行／ダッシュ、閉門、Restore後入力、入力テープによる全回収／開門／クリア、同テープのSave全byte一致、昼夜の実画素差、取り消しの画素全byte一致、不正候補の旧revision／package／画素／ゲーム保持、短いCamera移動、明示Target拒否、正常回収。
- 実RTX 4070 Laptop GPU。10 Captureのうち昼夜の近遠と門／クリアは実1920×1080。全景の拡大を近景の証拠にしていない。画像と条件は`run/captures/*/{color.png,receipt.json,logic.save,scene.json,plan.json}`。
- 実WindowのSmokeでは`WM_KEYDOWN → 入力 → ルール → snapshot → Scene → Vulkan → GDI`を通し、候補中のTick停止、昼夜の採用／取り消し、任意JSON候補と返信も確認した。人による物理キーボード操作の確認ではない。
- Verifyの11 GPU ownerはCreated＝Destroyed、Live0／AllocationBytes0。Windowの終了後のownerも`window-smoke/teardowns.json`へ記録し、全回収を確認する。

代表負荷は`run/representative-profile.json`の16frame。512×288、同SaveのCamera補間、CaptureにCPU readbackを含む。Source／Frameを準備した後のwall時間とPass timestamp合計、追跡native peak、Scene instance数を記録する。GDI表示や全ゲーム処理を含む60FPS計測ではない。数値の最終集計は同runとrootの`summary.json`を参照する。

初回失敗：Historyなしへのresetは`TEMPORAL_NOT_CONFIGURED`で拒否された。History0を明示しresetを省略する形へ修正した。512×288の`SaveCurrent`は既存の`DEV_PIPELINE_EXTENT`で拒否された。上限を緩めず、採用済みIR／Material programを既存の公開Createで256×144にexportし、既存presentation rendererで1080p Captureする形へ接続した。クリア画像で門の上昇が画面外へ切れたため、最終版は左hinge回転へ変更した。

## 制作して残った手間

|実際に必要だった処理|今回の対応／次に整理する範囲|
|---|---|
|snapshot値をTransform／表示／材質へ反映|ゲーム側の`TrailScene.Bind`。ゲーム固有の表現計算を残し、二作目でも繰り返す部分から共通化する|
|Restore後に入力用handleが失効|各Stepで公開`Resolve("player")`を使用。stable IDと寿命の使用例・診断を制作入口へ置く|
|共通描画定義とVulkan Color stackの型が異なる|ゲームは共通Plan、Windowsは既存adapter。今回のための汎用feature executorは増やさない|
|GPU表示・package・通常描画の解像度契約が異なる|512×288 preview／256×144 export／1920×1080 Captureを明示。正式な表示・配布profileの接続が次の課題|
|LLMが実行中の候補へアクセスする入口|このサンプルに小さなJSON要求口。既存CLI／観測基盤へ統合する際に必要な操作が具体化した|
|実Windowと入力の配線量|既存Win32 helperを利用してもhost約400行。既存GPU共有表示へ接続し、毎frame画像転送を除くことを次の実行基盤作業とする|
|使用例だけでは公開契約の制約が分からない|履歴reset、保存extent、Material program登録の境界では実装sourceの参照が必要だった。入口のドキュメントと検索性を改善する対象|

## 品質と未確認

昼夜・近遠ともアイテム、プレイヤー、門を識別できる。独自Glowは実SurfaceのEmissionで、場面の明かりを照らすPoint Light／GIを実装したという意味ではない。スタイライズドな小型Sceneであり、写実品質との比較は目的にしていない。

影には近景で縞／段差が残り、画質完成は未受理。実行成功や有限性を画質受理の代わりにしない。入力・接触は固定平面／扉のゲーム規則に限定し、一般物理、pedestalとの剛体衝突、段差移動やアニメーションは今回の範囲外。GPU共有表示、固定SDKによる配布、NativeAOT／Web／他CPU、長期性能・LLM制作成功率も未認証。

制作ループが動くことを今回の到達点とし、次はこのゲームが実際に使う機能の実行／配布経路へ進む。影の調整・材質やカメラの拡張は具体的な見た目の問題に対応して行い、汎用ラッパーの数を増やすことを目的にしない。
