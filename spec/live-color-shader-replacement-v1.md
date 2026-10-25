# 同Deviceでの互換Color Shader差し替え

公開C#のShader式を変更してCook・実画像確認・修正へ進む制作工程を短くする。制作APIの表現を固定Pass列へ制限せず、互換な変更だけを小さなGPU候補へ送り、それ以外は既存の完全候補で処理する。

`ColorShaderReplacement.Compare(accepted, candidate)` はCPU契約検査だけであり、GPU出力の有限性を証明しない。`ForwardRenderer.TryReplaceColorShader(candidate, finiteValidationShaderPath)`、およびRenderThread版の同名Asyncが、受理済みDevice上で新Pipelineを作り、独立出力を全float検査し、成功した場合だけ差し替える。Liveは明示Delta Moduleに対してこの経路を選ぶ。

初期対象は正確に1つの既存`kind=shader` Color Pass。Pass ID・順序・依存・入出力・buffer宣言・配置・extent・format・資源予算・Target・Shader ABIとUniformの名前／型／順序／値を維持する。対象PassのShader式／製品keyと、それに由来するComposition identityだけが変わる。その他のShader、Deferred、Material、外部製品を変えない。宣言を比較する際にShader式を暗黙に削除しない。

最初の対象Passはsample／view／Motion等の追加descriptorを使わず、retained RGBA32Float bufferへ出力する。PlanにはHistory、generated Geometry、Material field、Compute reuseを含めない。変更しない既存Compute Passは保持できる。GPU frames in flightは1。追加Pass、Uniformや資源の変更、対象外のStage・配置、保存製品の更新、有限検査reference比較は完全候補へ送る。拒否理由をreceiptへ残し、未対応を黙って置換しない。

Liveはbackend検査に加えて、Descriptor、凍結した外部資源hash、Scene ID／形状／値／材質、同clockのUniform更新batchが等しいことを確認する。候補のModule／delegateをGPU laneへ渡さず、engineの型付きPlanだけを渡す。旧Moduleと候補を同clockで評価し、単なるアニメーションと編集を分ける。

候補は受理済み入力とUniformをread-onlyで読み、専用output、descriptor、finite flag／readbackへ書く。対象から後段builtin／scale／packをprivate bufferへ再実行し、既存finite領域の全floatとprivate scaleをGPU scanする。packed uint32はfloatではないためscanしない。16bytesだけを読み戻す。旧output、History、Motion、共有画像を書き換えて検証しない。変更しない前段にMotion入力があっても、その完了済みデータだけを読み、Motion準備・reset・commitを行わない。before／afterのMotion metadataをreceiptへコピーする。不良結果は旧Shaderと旧Moduleを維持し、候補のnative資源を回収する。成功時にはGPU Pipeline、PassのShader製品、Inspect／実行graphの対応を更新し、同じ共有接続を使って新revisionをPresentする。

`ColorShaderReplacementResult.Supported=false` は完全候補へのfallback、`Supported=true/Applied=false` は互換候補を検査して拒否した結果、`Applied=true` は受理を表す。receiptにはDevice世代、準備／検査／commit時間、readback量、前後のnative資源計数を残す。

GPU owner lane上でPipeline生成と検査を行うため、その間は通常Drawが進まない。別Device作成や共有再接続は省けるが、任意Shaderの無停止Compileや一瞬の反映を保証しない。CPU Compile／Compose／Cookは引き続きresident workerへ送る。内部Reload開始から最初の新Presentまで、GPU候補の各段階、Source公開から検出まで、LLM制作開始から実画像の観察までを分けて測る。Main切替時間にはGPU呼出しも含まれるため、GPU準備／検査を二重加算しない。

限定CPU／実GPU確認と使用製品は[進捗](../plans/live-color-shader-replacement-progress.md)へ記録する。Historyを持つPlan、resource付きShader、複数Pass／Compute変更、GPU2、一般LLM制作成功率、Session永続復元は次工程であり、この初期経路の成功と合算しない。
