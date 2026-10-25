# 共通海面データと型付きShader部品

2026-10-12。改善案③「波・泡・光学が参照する共通データ契約」から、②「Shaderを独立した部品として組み立てるAPI」の順に実装した。[海面契約](../spec/ocean-surface-data-v1.md)／[Shader部品契約・C#例](../spec/shader-components-v1.md)を参照する。①差分反映と④比較Sessionは[前工程](live-authoring-session-progress.md)を維持する。

## 実装と制作への接続

`OceanSurfaceData`は同Graphの既存式を束ね、連続した作者波面、実生成Triangle、同Viewのrasterを区別する。Position／接線／固定parameterの時間微分、持上げ前contact・泡flow、輸送泡の平均年齢・出生座標、光学Normal／footprintを明示する。必要なchannelがなければ具体的に拒否する。実Geometry／Viewとのsample依存も照合するが、任意の作者式・clock・GPU世代の一致を自動証明するものではない。

Tidal CoveのGeometryは同じ時間付き波面を使い、泡のcontact／flowは同じ持上げ前contactを読む。集光は現在の生成Triangleを通し、Signalの光学Normalは同Viewのraster契約を通して既存shared shading Bufferへ渡す。物理速度や新しい時間微分を発明せず、前成功頂点Motionを維持する。

`ShaderComponent<TInput,TOutput>`は標準C# recordへGPU型／semantic、Stage、実resource handleのport契約を付ける。未宣言の捕捉式・resource、新規Input／Uniform、別Graph、未対応Stageを拒否する。factory途中失敗では部分候補Graphを再使用しない。定義を複数Graphで再利用でき、返却式を再利用すると同じnodeを参照する。Tidalの集光残余計算を`TidalCausticMicroSurface`として接続した。

部品単位の依存・Native・sample・未到達nodeと、Program全rootの構造費用をInspectできる。これはGPU時間ではなく、未到達nodeも暗黙削除しない。新しいPass／History／GPU資源、Shader式やNative枠の増加はない。制作Source配置に伴うSource map／Cook keyの変更とは区別する。

## 対象製品とCPU確認

成果物は`artifacts/ocean-surface-components-20261012`。最終製品は`build-v2/products`のWindows CoreCLR Release。対象Live project Buildは29.73秒、警告0／error0。全SDK／AOT／他Targetの受入には使わない。

- `cpu-surface-v1/report.json`：21確認。束がIR node／Native／resourceを追加せず、固定SourceSpanの直接構成とcanonical IRが一致する。owner／query／channel／View依存の拒否も確認。
- `cpu-components-v2/result/checks.json`：25確認。直接helperのIR／生成Source一致、複数Graph再利用、port／resource／Stage拒否、途中失敗の部分Graph拒否、未到達除算の既存Compute guard保持を確認。
- `catalog-v1/report.json`：9確認。最終DLLで総出力32,662／32,768bytes、新APIと仕様の詳細取得を確認。上限を拡張していない。

途中の`cpu-components-v1`はfixtureがresourceを使わないCPU helperに未到達除算のeager拒否を期待して失敗した。実sampleを持つComputeと生成Sourceのguardを検査するfixtureへ修正した。productionの評価・削除規則は変更していない。Catalogの私有fixture初回は`Assembly.Location`のIL3000を出し、`AppContext.BaseDirectory`へ直した最終Buildは警告0／error0。原本は保持する。

## GPU統合の途中結果

初回`gpu-v1`は既存受理済みのSharpと異なるNear集光を選び、初期候補の`user-buffer-tidal-caustics-map`で非有限値拒否となった。producer855／855、live0／allocation0で拒否候補を回収した。Nearの低Sun投影にはSharpと同じCoastalDay残差包絡gateがなく、mapの8／16cell上限との不整合が有力だが、実bad cell値は未取得なので原因確定とはしない。拒否を緩めず、既存Sharp／Baked条件で今回のAPI統合を確認する。

`gpu-v2`は私有検証スクリプトの引数組立てで起動前に失敗した。`Profile + Frames0`の180frame自動終了も避け、十分なbounded frame数と`close.request`による終了を使う。

`gpu-v3`は1080p producer／1440×810共有137Present、Camera136変更、不正port拒否・旧revision保持、同Sourceの復旧後3frameを描画した。producer各867／867、consumer37／37、handleとcontextを回収した。ただし私有脚本の環境変数名がLive hostの実装と異なり、main同期の経路だった。Renderer再利用を必須とした脚本判定が失敗した結果を、background差分反映の確認として扱わない。APIのGPU表示・拒否・完全復旧は成立している。

`gpu-v4`は正しいLive host変数でGPU2を選んだが、同時のGPU Profileは既存契約で非対応のため起動時に`GPU_FRAMES_PROFILE_UNSUPPORTED`として拒否された。`gpu-v5`はProfileなしのGPU2で初期候補を受理した後、CPU変形泡Motionの`CPU_DEFORMATION_MOTION_COMPLETED_OWNER_REQUIRED`で最初のframeを拒否した。producer925／925・live0／allocation0、consumer exitは確認したが、Pending drainのcleanup failureを残すrunである。この私有脚本の失敗でproductionの上限・拒否を変更しない。閉泡Motionは現行の完了owner／GPU1契約を維持し、最終`gpu-v6`でGPU1の描画スレッド／背景Reloadを確認する。

## 最終GPU統合

最終`gpu-v6`／[summary原本](../artifacts/ocean-surface-components-20261012/gpu-v6/summary.json)はbuild-v2による17確認passed。Continuous／CoastalParametric／Virtual／Spectral／Material、CoastalDay、Sharp／Rendered／Baked／SurfaceMatched、Reflection Temporalを使う。CPU閉泡Motionは完了ownerを必要とするので、GPU1の描画スレッドを使い、Profileは無効とした。

1920×1080 producer／1440×810共有485Present、Camera484変更、24作者Pass／4Historyを確認した。不正portは`SHADER_COMPONENT_PORT_TYPE`で候補を拒否し、旧revision1の表示を継続する。元のC# sourceへ戻したrevision2は`LIVE_DELTA_NO_CHANGE`でRendererを再利用し、その後150frameを描いた。復元候補のCook／Compiler起動は0、Total2955.56ms、Main切替85.43ms、準備中の旧版89frame。Totalは準備を含み、Main切替も全drain・全停止時間ではない。初回59.59秒は残る。

通常表示の画像readback／CPU画像転送は0。定期Captureは必要時の診断として別に保存し、最後の実PNGは`gpu-v6/live/consumer/aureole-480.png`。producer863／863、consumer25／25、export／NT9／9、process1／1、native live0／allocation0、render thread閉鎖、collectible context残留0を確認した。最終History世代は4本とも2。Profileなしなので、新GPU時間・安定60FPSは主張しない。

使用6runtime製品と16C#入力のhashは`products.json`、GPU側の同入力一致・最終確認は`completion.json`へ保存する。これは今回のAPI接続・候補拒否・同Source復旧の確認であり、海の泡密集・孔縁・参照動画品質や全時刻・他Targetの認証ではない。

## 残る工程

波／泡／光学の個別部品の移行、clock／generationの一般snapshot契約、共通実波面との全contact一致、Console内の部品診断・比較UIとSession永続復元、実LLM制作課題の成功率・修正回数・完成時間の評価。Near集光と低Sunの包絡対応、海の泡密集・孔縁・参考画質、GPU負荷／安定60FPSは別の残務として維持する。
