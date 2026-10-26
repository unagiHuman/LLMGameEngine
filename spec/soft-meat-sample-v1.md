# 柔らかい肉のgrab・有限刃切断Sample契約

2026-10-10。`src/Samples.SoftMeat`は、肉塊をつかんで変形させ、自由な画面位置・方向の刃操作で局所的に切り進め、分離後も各断片の柔らかさを保つ最小Sample。初期形状は60node／144tetの一つの肉塊で、寸法は.72×.28×.40m。皮・骨を持つ動物全体の解体へ進む前に、肉の体積変形と切断面の生成を検証する。

実装は[SoftMeatModel](../src/Samples.SoftMeat/SoftMeat.cs)、[操作と描画loop](../src/Samples.SoftMeat/Program.cs)、[Camera・Mesh投影](../src/Samples.SoftMeat/MeatScene.cs)、[入力窓](../src/Samples.SoftMeat/MeatWindow.cs)、[60Hz待機](../src/Samples.SoftMeat/MeatFramePacer.cs)。本契約はv4のconforming refinementと最終Hostを対象とする。実測・実行製品・品質結果は[制作進捗](../plans/soft-meat-sample-progress.md)へ分け、本契約の上限や近似と混同しない。

## CPUの状態と変形

現在の通常肉はstrain modulus4500／volume modulus70000、速度減衰1。初回6500から形状剛性だけを下げた[柔らかさ調整](../plans/soft-meat-softness-progress.md)で、係数以外のcut・solver・品質guardは保つ。これらはSampleの制作係数であり、校正済み物性ではない。スライスの係数は別契約へ記録する。

位置、前位置、rest形状、速度、質量、tetの逆rest行列とXPBDの乗数はCPUの`double`が権威を持つ。既存`Engine.Physics`／`Engine.Simulation`とは独立した有界実験で、その整数数値・保存・決定性契約へ変更を加えない。描画／GPUの結果を物理へ戻さず、`Vector3`への変換は操作入力と表示投影に限る。

操作成分は有限かつ±16の範囲を検査し、1e-5単位のround-to-evenでdouble命令へ量子化する。画面から操作平面への投影も1e-4mへ丸める。これらの有限操作とCPU計算を用いる契約であり、跨Runtime／CPUのbit一致を保証するものではない。

通常の更新は`FixedStep=1/120秒`。tetごとのGreen strainの3対角・3非対角制約とsigned volume制約をXPBDで6反復し、重力、減衰、grab、床投影を適用する。初期向きを正に整序し、切断後のtetにもrest体積と逆行列を作り直す。密度1040kg/m³から各tet質量を4nodeへ分配する。grab補正は各反復で最大node移動.01m、終端速度は最大3m/sに制限する。

床は`Y=.50m`の平面。6回のXPBD反復では各回の最後に床へ投影する。その後、signed体積比が.55未満のtetへ体積barrier補正を行い、床投影と交互に4回反復する。barrierでは床上nodeを下へ押す勾配のY成分を除外し、床contactと体積補正のactive setを共有する。.55は補正の目標で、Step採用の体積比下限.2とは区別する。接地時には水平速度を.8倍にし、下向き速度を除く。

通常自由切断モードでは、肉の自己接触、分離したfragment同士の接触、刃との接触応答は実装していない。fragmentが重なっても相互に押し返さない。追加の[1〜2cmスライスモード](soft-meat-slice-v1.md)には限定した刃impulseと元肉塊AABBへの一方向contactがあり、その範囲は別契約で示す。

## 操作

| 入力 | 操作 |
| --- | --- |
| 左buttonを押す・dragする | 現在の表面をrayでpickし、triangleのbarycentric位置をつかむ。押下時のCameraに向く平面上でtargetを動かし、肉塊を変形させる |
| 左buttonを離す | grabを解除する |
| 右buttonを押す・dragする | 任意の画面位置から刃を開始し、前の刃segmentから現在segmentまでの有限sweepを順次切断する。開始点は肉の外でもよい |
| Shiftを押して右buttonを押す | そのstrokeの刃の深さを.10mに固定する。通常は.60m |
| 中buttonをdragする | Cameraをorbitする。次の刃操作を開始すると、そのViewに従う切断方向を選べる |
| R／C／Esc | 初期状態へreset／明示画像Capture／終了 |

刃の深さ方向は右押下時のCamera forward、移動はそのときの操作平面に固定する。画面内のstroke方向とCamera orbitを組み合わせて斜めの切断面を作る。これは固定axis／固定切断位置のpresetではない。押下位置と押下時のShift状態を入力窓に保持し、Hostがそのstrokeの深さを一度だけ選ぶ。stroke途中のShift変更では深さを変更しない。右解放時には残る最終segmentも処理する。

左／右buttonの押下・解放は、位置とその時点のShift状態を付けて最大64件の有限edge queueに保持し、Hostが発生順に処理する。一つの返信内の右解放→次の右押下も別のstrokeとして扱う。右解放の残りの切断は、そのedgeの処理中に直ちに適用する。右解放→左押下なら、切断とgrab解除の後に更新済み表面をpickして再grabできる。複数のsweepが一つのframeに入った場合も順番に切断する。`cuts.json`には受理した各sweepと刃segment長の`BladeDepth`を残し、frameの`CutAccepted`はそのframeに一つでも受理があったことを表す。

受理した切断はgrabを解除する。左buttonを再度押せば新しい断片をつかめる。mouse captureの取得はbutton押下時だけ行い、button保持中かつ現在のcapture先がその窓と異なる場合に限る。mouse移動ごとには再取得しない。buttonを離して左／右／中のすべてが解放されるとcaptureを解除する。Sampleのparent窓とImage窓の間のfocus／capture移動は保持入力とShift状態を維持する。

別の窓へのfocus喪失、cancel mode、保持中の外部へのmouse capture喪失、edge queue上限超過時には保持buttonと未処理edgeを消去してcancelを渡し、Hostがgrabと未完了の刃gestureを破棄する。cancel edgeの`Reason`はそれぞれ`external-focus-loss`、`cancel-mode`、`capture-loss`、`edge-overflow`。cancelされたgestureの残りを右解放切断として処理しない。cancel後の新しい押下は新しいgestureとして扱う。

既定はprogressive切断。`--stroke-end`では一つのstrokeを右解放時に処理する比較動作を選べる。`--progressive`は明示指定としても受け付ける。

通常実行は60Hzの描画提出を目標に待機し、hostのframe間隔を最大.05秒のaccumulatorへ入れて120Hzで物理を更新する。待機はSample所有のWindows high-resolution waitable timerと`Stopwatch`の絶対frame予定時刻を使う。予定を過ぎていれば追加待機せず、機械全体のtimer分解能は変更しない。遅延時のaccumulator上限により、任意の長い停止時間をすべて物理で追いつく契約ではない。

`--bench`は待機なし、`--bench --pace60`は通常と同じ60Hz待機を加える。どちらのbenchも描画frameごとに`1/120秒`のStepを2回実行する固定負荷で、実時間accumulatorは使わない。待機なしbenchの物理進行速度をwall時間の120Hzとみなさない。`RequestedRenderHz`は待機ありで60、待機なしで0を記録する。

## 有限刃による局所切断

公開入口は`CutSweep(bladeA0, bladeB0, bladeA1, bladeB1)`。四つの点から二つの有限triangleを作る。初めて接触するplaneでは現在world tetとの交差を必要とし、最初の接触tetからworld→material／rest空間のaffine mapとrest切断planeを求める。coplanarな二triangleは同じplaneで処理し、非coplanarの場合は各triangleを順に処理する。

細分化と分離は別の操作である。rest切断planeを横切る全tetを、有限刃の外側も含めてclipする。edgeごとの同じ交点nodeと共通face三角分割を両側で共有し、未切断部分をconformingな接続のまま細分化する。この全体refinementだけでは断面を開かない。

有限triangleをrest空間へ写像して、prepared plane上の未切断faceのうち、その隣接tetが有限patchと交差するfaceを選ぶ。選んだfaceの中心を両側で共有して細分化した後、faceを切断面としてtag付けする。未切断face経由でつながるincident-tet fanは同じnodeを保ち、切断faceで分かれたfanだけにnodeを複製する。これにより浅いstrokeの未切断部分は接続を保ち、横断した切断では`PieceCount`が増える。

切断面がcrack-tip edgeで合流して表面edgeが非多様体になる場合、そのedgeを含む全tetをmidpointで二分してからnode fanを分離する。局所の片側だけへ交点を追加しない。この修復は最大4巡とし、修復後も不適合なら候補を拒否する。位置・rest位置・速度は元edge／内部点から補間し、質量は新tetのrest体積から再分配する。分離後も同じXPBD制約を使い、断片をrigidbodyへ置き換えない。`ExportSurface()`は外側の`Indices`と断面の`CutIndices`を分け、実際に更新したtriangleを描画する。

同じworld planeを繰り返すstrokeでは、最初の接触で保存したrest planeとaffine mapを再利用する。world normalの内積>.999999かつplane offset差<.0001mを同一planeとみなす。後続の有限triangleを保存済みmapでrest空間へ写像し、そのrest plane上へ投影して切り進める。最初の接触後は現在worldでの刃／tet交差を毎回要求しない。これは変形した断面が元のworld planeから移動してもprogressive操作を続けるための近似で、変形する各cellを毎回同じworld刃planeへ厳密に再写像する方式ではない。

切り込み先端はprepared planeの接触cell／faceの精度で近似する。選んだfaceを部分領域でさらにclipして開く方式ではないため、断面や先端は有限刃の厳密な領域より広がる場合がある。この先端精度の制限と、v4で採用前に要求するconformingな接続を区別する。

変形後のほぼ同位置のplaneで再細分化すると、既存の細分化との間に微小要素が生じ、`CUT_TINY_ELEMENT_OLD_STATE_HELD`で拒否される場合がある。同じ画面pixelから切り直しても、変形後のworld planeと保存済みmaterial planeが同一になる保証はない。候補の微小要素guardを維持して旧状態を保持するため、任意の近接planeを常に切断できる契約ではない。

## 上限・拒否・rollback

受理する切断は最大64回、nodeは1500、tetは2000。progressiveでは受理した局所sweepごとに1回を数える。切断候補はnode／tet／material planeとaffine mapを私有copy上で作り、上限、最小rest体積1e-10m³、rest体積保存、有限state、正の質量、変形の許容範囲を確認してから一括採用する。全体refinementも同じnode／tet上限に含まれる。

候補には`InspectTopology()`と同じtopology gateを適用する。未対応の内部face、3tet以上が共有するface、内部共有faceの境界tag不一致、表面edgeのincident triangle数が2以外となる箇所を数え、四つの件数がすべて0の場合だけ`IsConforming=true`として採用する。失敗理由は`CUT_NONCONFORMING_TOPOLOGY_..._OLD_STATE_HELD`。体積保存だけで候補を採用しない。`report.json`の`FinalTopology`にも同じ診断を残す。

不正命令、退化刃、極小tet、上限超過、体積不一致、不正変形では`CutResult.Accepted=false`と理由を返し、元のnode／tet／grab／切断数／`TopologyRevision`を保持する。新しい材料を切らない場合は`CUT_NO_NEW_MATERIAL`。受理時だけ`TopologyRevision`と切断数を増やし、grabを解除する。`StateFingerprint()`は比較用の状態hashで、Save／Load入口ではない。

Stepは全nodeの有限性、tetのsigned体積比.2〜4、edgeのrest比3倍以下を検査する。不成立なら位置をStep前へ戻し、旧速度を.25倍に減衰させ、XPBD乗数を消去する。このrollbackは完全な旧速度保持ではない。`AppliedSteps`／`RejectedSteps`を公開し、`frames.jsonl`と`report.json`にはframeごとの適用／拒否数、切断理由、体積比、strainを残す。rollbackしたStepを物理更新成功へ含めず、速度抑制や拒否による見かけの安定性を記録で区別できるようにする。

## 描画と観測入口

既存`Engine.Rendering`／`Engine.Rendering.Vulkan`の`ForwardMesh`、`ForwardFrameInput`、`ForwardRenderer.ConfigureGpuSharing`／`DrawSharedGpuFrame`、`SharedGpuPresenter.PresentPipelined`を利用する。CPUで表面と法線を再生成してMeshをuploadする。engine Source、Shader ABI、描画API、保存schemaは変更しない。producerは1920×1080、別processの窓は1440×810の共有GPU表示。通常frameで画像をCPUへ戻さず、Cまたは`--record`で明示したCaptureだけを診断転送する。

起動引数は`--output <new> --shaders <fixed-shader-directory>`。`--checks --output <directory>`はCPU確認入口。有限負荷の観測は`--bench --frames N --warmup N`、60Hz待機ありの観測はそれに`--pace60`を加える。`frames.jsonl`は入力、切断、solveと品質診断、表面生成、Draw、consumer Present返信を分けて記録する。`InputMs`は入力処理loop全体から、その中で適用した切断時間を引いた値。`CutMs`はframe内のすべての切断適用時間を合計し、切断判定だけでなくfeedback、grab状態更新、受理したcutのログbuffer追加とpiece数取得も含む。同じframe内で切断後に再grabした状態を確認するため、`Grabbed`と断面triangle数の`CutTriangles`も残す。Present返信の時間にはprocess間通信、consumerの共有GPU表示とrelease返信、producerのrelease受理までを含む。

`input.jsonl`は対話実行でbutton edge、cancelまたはresetを受け取ったframeの入力を最大40000件記録し、押下／解放順、Shift状態とcancel理由を確認できる。全mouse移動frameやbenchの生成入力は記録対象にしない。入力記録のbuffer追加は`InputMs`に含み、ファイルへの書出しはrun終了後に行う。

`WorkMs`はpacing後のframe開始からPresent返信の受理までで、起動、待機、`frames.jsonl`向けのframe観測rowのbuffer追加、周期log、run終了後の観測ファイル書出しと資源回収は含めない。入力eventと受理したcutのbuffer追加は、それぞれ`InputMs`／`CutMs`および`WorkMs`に含む。`IntervalMs`は連続するframe開始間のwall時間なので、pacingとbuffer／log費用を含む。`report.json`はwarmupを除き、`All`、右刃操作中の`Cutting`、一つ以上の切断を受理したframeの`ActualTopologyChanges`、frame間隔と完了した1秒窓のframe開始数を分ける。1秒窓はframe開始が0件だった窓も含め、`MinimumStartedFrames`／`MaximumStartedFrames`へ集計する。待機あり／なしの設定、製品hash、最終物理・topology診断、通常画像転送量、回収結果も記録する。

既存PresenterはFIFO／3 Present contextを使う。Present receiptはresource-retirement Fenceの観測で、物理scanout時刻ではない。`MeanFrameStartFps`と1秒窓はproducerのframe開始の観測として読み、物理的な表示完了やscanoutのFPSへ読み替えない。実測値と60FPSの評価は制作進捗に記録し、Cまたは`--record`による画像Capture／PNG保存を含む録画runをその評価へ合算しない。

今回の対象は独立した柔らかい肉塊と刃操作。皮の剥離、骨・筋付着、調理、完全Save／Load、SDK配布、NativeAOTは未実装である。
