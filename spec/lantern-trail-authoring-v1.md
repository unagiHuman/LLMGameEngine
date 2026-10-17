# Lantern Trail：公開制作APIの実動サンプル

以下はPR #5の制作確認時点の契約。通常表示とrevision要求は後続の[共有GPU表示契約](lantern-trail-gpu-view-v1.md)で更新した。GDI表示の記述はPR #5時点の履歴として読む。

入力から結果の画像まで、小さな作品として接続する。エンジンのラッパーを増やさず、繰り返しと制約をゲーム制作の中から特定する。

## 完了条件

- ゲーム側の`LogicInputBatch → ILogicRule → LogicSnapshot → RenderSceneBuilder`で移動・3アイテム回収・扉・勝利が動く。
- `movement`スロットだけを通常移動からダッシュ対応へ交換でき、回収・勝利・描画コードを変更しない。
- 昼夜の照明・材質・独自発光Surface・色効果をゲーム側のC#で作る。描画定義は`RenderAuthoringBuilder → RenderAuthoringPlan`を使用し、ゲームlibraryはVulkanを参照しない。
- 試行・採用・取り消し、現在の構成取得、同条件CaptureをWindowsホストから操作できる。失敗候補は採用済みGPU／保存物／画素／ゲーム状態を保持する。
- CaptureにSource／DLL／Plan／Scene／Save／画像のhash、Tick、Seed、カメラ、解像度、履歴初期化と準備フレーム数を残す。

## 制作境界

`TrailGame`のPoseは整数mm。64Hzは既存ECS経路の契約を使用する。接触はプレイヤー半径を考慮したサンプル固有の範囲・扉判定であり、一般物理の代用や新しい物理APIとは扱わない。描画のfloatをゲームルールへ戻さない。

`TrailScene.Bind`が薄い接続層。snapshotから位置、回収物の表示、扉の移動、進捗ランプ、材質色を通常C#で計算する。エンジン本体の内部状態を参照しない。入力更新はWorldの所有thread、描画は確定済みsnapshotを読む。静的Geometry／材質はSceneに保持し、通常の状態更新でShaderを再Cookしない。

`TrailLook.BuildPlan`は今回の共通`RenderFeatureBindings`から設定を読み、既存の共通Shader／Material／Bloom／Tone／FXAAへ展開する。Vulkan専用Color stackを移植した汎用executorは追加しない。このサンプルで必要な通常C#の組み合わせを先に試す。

## 比較・失敗

見た目のpreview中はホストのゲームTickを停止する。Enterで採用、Backspaceで採用済みの見た目へ戻す。不正候補のBuild／TryApply失敗ではShown／Acceptedを変更しない。コード変更である歩行／ダッシュのルール差し替えは新しいゲームで比較し、異なるルール契約のSaveを無断で読み替えない。

比較Captureは同じSaveとsnapshot、Camera、解像度で行い、履歴を明示resetして2フレーム準備する。今回のPlanにはHistoryを含めない。将来のTemporal効果を同Tickだけで比較できるという保証ではない。day/nightで変更する光・色・材質は意図した比較差として記録する。

Windowsの試遊表示は512×288のVulkan最終色をGDIへ読み戻す開発用プレビュー。通常Draw自体の読み戻し不要と、このプレビューの毎frame転送を区別する。native Captureは同じ採用済みpackageから1920×1080で描く。一般SDK配布、GPU共有表示、NativeAOT、Webの実行、長時間60FPSを今回の成功に含めない。未対応Targetは既存`RenderTargetSupport`の診断を返し、自動fallbackしない。

`SaveCurrent`のpackageは256px以下という既存契約を持つ。その上限は変更せず、採用済みIR／Material libraryを既存の公開`DevelopmentPipelinePackage.Create`で256×144としてexportする。プレビュー512×288、package256×144、実Capture1920×1080をreceiptで区別する。Historyが0の場合はresetを呼ばず`not-configured`と記録する。

実行中のホストは`request.json → response.json`でもinspect／preview／capture／accept／revert／pause／resumeを受け付ける。sequenceを明示し、64KiB上限と更新検出を持つ。旧sequenceは二重実行せず、不正な更新は同じfileでエラーを毎frame増殖させない。これはサンプルのローカル制作入口であり、新しいエンジン共通RPCではない。

## 通常確認

`eng/lantern-trail.ps1 -Action Verify`で対象Build、ルール差し替え、入力によるクリア、昼夜画素差、取り消し、候補拒否、再現Save、代表近遠Captureと資源回収を確認する。`-Action Smoke`は短時間の実Windowとキーmessage→入力→描画経路を確認する。無関係な全suite／SDK／Runtime matrixは実行しない。具体的な画質不良を見つけた場合は修正し、CPU／GPUテストの件数で画質合格を代替しない。

実行結果と制作上の残務は[専用進捗](../plans/lantern-trail-authoring-progress.md)、操作と最小例は[ゲームREADME](../src/Samples.LanternTrail/README.md)を参照する。
