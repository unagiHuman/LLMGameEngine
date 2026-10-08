# 反射先検査のTrace重複削減

2026-10-06。ユーザーの「追加した反射先検査の負荷削減」に対応。[公開C#・CLI](../spec/screen-reflection-hit-sharing-v1.md)。Windows CoreCLRの代表GPU確認を完了した。

## 変更

`ScreenReflectionHitRecord.Encode/Read/Decode`を公開し、現在frameのUV／正距離／confidenceを一つのFloat4 Bufferへ保存する。`ScreenReflectionAuthoring`は反射先情報が必要なとき、既定の`ShareHitInformation=true`でCompute Traceを一度だけ実行し、Raw Colorとsource検査へ同じhitを接続する。Trace settingsは`Passes["hits"]`のtyped Parameterへ集約する。`Plan.Hits`からInspect用producerも取得できる。

sourceの完全なMotion.Valid、中間finite、confidence0 hit、current missと新登録時のHistory拒否、receiver応答を一度掛けるProbe交換は維持する。固定PipelineやSample分岐を通常制作の条件にせず、旧Trace／IR／Shader ABI／DPV schemaは変更しない。旧owned製品と共有falseの明示経路を残す。recordの正距離契約と極端なzero-distance hitの未確認範囲は公開仕様に記録した。

## 同じ実Sceneでの短時間比較

旧入力は `artifacts/screen-reflection-quality/gpu-core-v4/quality.dpv` の凍結製品。新旧二つのRendererへ同じ256×144／9instance Roomを渡し、jitter8frame、小Camera移動、Object9の同uint IDでの再登録、Camera cutの11frameで比較した。Raw／Filtered／Resolved／Guide／receiver ID／source IDの全f32 bytesと最終RGBAが各frame一致。測定後の代表frameも一致した。

測定は4warm＋16 Capture GPU、4warm＋12通常Draw wall。frameごとに新旧の実行順を交互にした。CaptureのGPU値はreadbackを含むPostで、Deferred Geometry／Lightingを除外する。

|区間|変更前 平均／中央値|変更後 平均／中央値|観測|
|---|---:|---:|---|
|Trace＋Raw＋source GPU|0.832906／0.793600ms|0.661120／0.654848ms|平均約20.6%、中央値約17.5%減|
|source検査Pass GPU|0.567562／0.511488ms|0.026688／0.026624ms|marchが共有producerへ移動。これ単独を全削減量としない|
|共有hit producer GPU|なし|0.620032／0.613376ms|完全なCompute finite検査を含む|
|Post全体 GPU|1.394202／1.356640ms|1.836562／1.315952ms|中央値約3.0%減、平均は悪化。新側max10.653536msを保持|
|通常Draw全段階 wall|2.042325／1.868550ms|1.897233／1.670650ms|平均約7.1%、中央値約10.6%減|

前工程のsource平均1.776128msには9.675776msの1回が含まれ、中央値は0.644608msだった。この事実と原本を保持し、今回の対比較へ置き換えて旧値を消さない。今回も全Postに外れ値があるため、安定した全frame高速化とは扱わない。

native peakは20,590,880→21,180,624bytes、589,744bytes増。hit Bufferそのものは589,824bytesで、他metadata差を含むpeakと区別する。DPVは495,196→425,665bytesで69,531bytes減。Shader march重複の削減と追加GPU Bufferの代償を別に記録する。1080p hit Buffer約31.64MiBは16B/pixelからの計算値であり、実1080p測定ではない。

## 主要確認・原本

`artifacts/reflection-source-cost/gpu-core-v1/report.json`、`performance.json`、`statistics.json`、`shared.dpv`、`before.png`／`after.png`が原本。Buildは `artifacts/reflection-source-cost-build-v1.log`、0警告／0エラー。20主要確認passed。再登録1,555画素の旧History拒否、owned coldのRGBA一致、History weight変更のCook／native確保増加0、不正値の旧Revision／画像保持、通常Drawの画像readback／mapped bytes0を確認した。観測4 Renderer Created=Destroyed=1,136、live0／allocation0。Catalog v31／21契約／実CLI出力32,759bytes。

通常Drawの計測には画像取得を加えていない。比較のためのCapture／Tensor取得は別経路。今回の原本と旧同値確認は、一般Scene品質、他GPU／Target、1080p全GPU・実Present・長期60FPSの認証ではない。

## 次

重複Trace削減は主要経路確認済み。次は共有hit Bufferの寿命／packingによる容量削減を費用と比較し、薄面・画面端・Depth不連続、roughness依存GGX filter、反射点Motion／lighting変更検査へ進む。zero-distance hitを含む極端なfrustum条件の表現共有も品質対照へ残す。2 Probe完全保存容量の延期を維持する。

Console新制作操作・一般材質の反射項分離、NativeAOT／SDK／他Target、LLM制作評価、全旧回帰／CI／正式保存点は別工程。主要確認が通ったため、無関係なmatrixへ広げず本工程を終了する。
