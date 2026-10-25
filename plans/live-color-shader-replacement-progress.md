# 同DeviceでのColor Shader差し替えとLLM制作

2026-10-12。公開C#でColor Shaderの式を変更し、受理済みDeviceで候補を検査・交換する経路をLiveへ接続した。対象のShader以外の資源・Uniform・Sceneを維持できる場合に限り、Renderer再作成と共有画像の再接続を省く。[制作・実行契約](../spec/live-color-shader-replacement-v1.md)。

最終の[閉鎖run gpu-v2](../artifacts/live-color-shader-replacement-20261012/gpu-v2/live.json)では、前工程のB→Cと新しいLLM制作C→Dを同Deviceで反映した。非有限候補は拒否し、拒否後・Source復旧後とも旧Dと同じ実PNGを保持した。[凍結Source・製品・receipt照合](../artifacts/live-color-shader-replacement-20261012/completion.json)／[実画像の比較](../artifacts/live-color-shader-replacement-20261012/comparison.html)。

## 対象と実装

Windows CoreCLR Release、render thread／GPU frames in flight 1、私有Aureole制作Sourceが対象。1920×1080を描画・Captureし、共有Game Viewの実Presentは1440×810へ縮小する。driver pipeline cacheは明示off、Shader Cook cacheは使用した。固定Camera／時刻の確認で、移動時品質やGPU2の差し替えは評価していない。

最終build-v2はVulkan／Liveだけをfocused Buildした。wall timeは40.63秒／10.74秒、いずれも警告0／error0。他runtime製品の再利用とSourceの対応はcompletionへ保存する。このBuild時間と、実行中のShader編集から反映までの時間は別である。

`ColorShaderReplacement.Compare`を独立した厳格分類として追加し、既存numeric Reloadの条件は緩めない。初期範囲は正確に1つの既存Color Shader Passで、変更するのはそのShader IR／製品keyと派生Composition identityだけである。

- Pass ID・順序・依存・入出力、buffer配置・extent・format・予算、Target・Stage・ABIを維持する。
- Uniformの名前・型・順序・既定値と、同clockの更新batchを一致させる。
- Scene ID・Mesh・Camera・Light・Materialと凍結外部製品hashを維持する。
- 対象Shaderは明示sample／追加resource／view・Motion descriptorを読まず、retained RGBA32Floatへ出力する。
- PlanのHistory／generated Geometry／Material field／Compute reuse、複数Shader・Compute変更、GPU2は完全候補へ送る。

変更しない前段のComputeとMotion入力は保持できる。今回のDeferred screen処理はMotionを使用するが、差し替え候補は完了済みの前段出力をread-onlyで読み、Motionの準備・reset・commitを行わない。C受理、D受理、非有限拒否の各receiptでMotion before／afterが一致した。これはHistory付きPlanの交換を認定するものではない。

候補のModule／delegateをGPU laneへ渡さず、engineの型付きPlanを渡す。旧Moduleと候補を同clockで評価する。UnsupportedならCPU候補の所有権を戻して完全候補へ進み、GPU検査で拒否した候補は旧Module／Shaderを保持して退役させる。成功後は実GPU ownerのPlanへBindingを戻し、新Moduleの数値更新を再接続する。

## 実測した待ち時間

各変更につき1回の観測である。CPU Compile・Module生成・Compose／Cookは背景worker、GPU候補準備・検査は受理済みowner lane上で行う。Main切替には同clock検査、owner呼出し、旧replyの処理などが含まれ、表のGPU時間を足した別区間ではない。

| gpu-v2の変更 | CPU Compile | Module生成 | Compose／Cook | GPU候補準備 | GPU検査 | Shader commit | Main切替 | 最初の新Present |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| B→C、29→47node | 163.45ms | 72.32ms | 835.81ms | 12.42ms | 8.85ms | 0.1783ms | 96.34ms | 1215.53ms |
| C→D、47→51node | 132.20ms | 75.24ms | 466.26ms | 7.51ms | 11.90ms | 0.0189ms | 64.85ms | 777.03ms |
| Dの非有限候補、拒否 | 37.08ms | 95.58ms | 499.82ms | 12.38ms | 17.93ms | 0ms | 54.00ms | 受理なし |
| 同D Sourceへ復旧、numeric no-change | 39.07ms | 11.09ms | 72.02ms | 0ms | 0ms | 対象外 | 9.59ms | 166.44ms |

Cは新Cook0／Compiler0、memory hit16／disk hit1。Dと非有限候補はそれぞれ新Cook1／Compiler1、memory hit16。C／D／拒否候補の先行numeric Drainは0、同D復旧はDrain1である。CPU準備中には旧版が61／39／26frameを描画し、同D復旧でも7frame進んだ。

最初の新Presentは内部Reload開始からの記録で、Source編集開始、watcher検出待ち、LLMによる画像観察までの全時間ではない。GPU候補準備中はowner laneの通常Drawが停止する。Main切替64～96msも残っており、CPU Compose／CookとModule生成の待ちが大きい。一瞬の反映や無停止Compileは達成していない。

## 初回の対象外経路とCPU確認

[gpu-v1](../artifacts/live-color-shader-replacement-20261012/gpu-v1/live.json)は正常閉鎖したが、B→Cを`COLOR_SHADER_REPLACEMENT_MOTION_UNSUPPORTED`として完全候補へ送った。Renderer再利用false、owner作成273.41ms／検査54.33ms、最初の新Present1951.24msである。同Device差し替えの成功例には含めない。

v1では変更しない前段Motionも拒否していた。v2はprivate後段検査がそのMotion stateを書かない条件で許可した。v1 Cは新Cook1、v2 Cはdisk再利用でCook0なので、1.95→1.22秒をGPU交換だけの短縮率としない。初期v2 owner作成8289.88ms／初回検査705.56msも残る。

[限定CPU25](../artifacts/live-color-shader-replacement-20261012/cpu-v1/report.json)はbuild-v1製品で実行した。単一Shader互換、Uniform／Scene／外部製品／History／予算変更の拒否、旧receipt保持、numeric条件保持、公開Composition付き互換と別Profile／Scene宣言の拒否を確認した。CPU検査をv2で再実行したとは扱わず、共通の分類部分とfixtureのSource対応はcompletionで別に照合する。Motion許可後の実行と回収はgpu-v2の証拠である。

## 新しいLLM制作課題D

前工程のCを基準に、cyan ringの明瞭さを維持しながら暖色Sceneとのつながりを調整する小課題を実施した。作者LLMは追加radianceだけへ16%のwarm-neutral成分を混ぜる公開C#のScale／Lerpを制作した。既存`cyanLift` Float／1.25、入力・出力・alpha・Pass・Resource ABIを維持し、実IRは47→51node、Native／sample／明示Shader resource0、全体15Pass／History0のまま。

DのSource制作区間は105.31秒で、API読取とtool待ちを含むwall time。前工程の制作時間や、完成後のengine実装・Build・GPU準備待ちを加算しない。runtimeの`authoringMilliseconds`はengineのPlan生成時間で、LLM制作時間とは異なる。[作者Source・操作・実観察記録](../artifacts/live-color-shader-replacement-20261012/authoring-task/task-record.json)。

作者が実C／DのPNGを直接観察し、Dのcyanが少し淡く中立寄りになり、ringと暖色柱・空・金色coreの区別を保ったと判断した。初作D1件、画像に基づく追加E修正0件。Cは既に妥当で、Dは配色上の選択である。1固定構図の作者判断であり、一般画質の優劣・LLM成功率・Three.jsとの完成時間比較ではない。

実B／C／D／拒否後D／復旧Dは同Camera、start1.5秒／step.016666668秒／warmup6／最終1.6秒、cold時計列の1920×1080 Capture。B／C／DのPNG SHAはそれぞれ異なる。D、RejectedD、RestoredDの実ファイルとreceipt SHAは完全一致した。Cの部分交換は別Deviceの完全候補Cと前工程CにPNG byte単位で一致した。

LDR補助診断ではC→Dで26,984pixelが変わり、前工程と同じ遠景Sky／暖色柱の固定ROIは全pixel一致した。中央ring ROIのC由来cyan選択18,288pixelではRGB平均差が約+0.816／−0.487／−0.900（各0～255）、Dの255飽和pixel0。わずかに中立寄りという観察を支えるが、画面全体の空／全柱の不変、HDRの正しさや芸術的優位性へ拡大しない。座標と全指標はcompletionに保存した。

## 候補の検査とメモリ

対象ShaderからBloom／ToneMap／FXAA／scale／packの6段をprivate bufferへ再実行し、前段を含む17個のfloat資源を検査した。packed uint32はfloat検査から除外する。GPU scan結果のhost readbackは各候補16bytesで、通常画像を読み戻して検査しない。

候補scratchは174,182,432bytes、約166.1MiB。C／Dの受理と非有限拒否のいずれも、前後の常駐allocation758,314,944bytes／native live431は同量だが、検査中peakは932,497,376bytesへ増える。追加GPUメモリ0とはしない。

非有限候補は同じUniform ABIのまま`COLOR_SHADER_REPLACEMENT_NONFINITE: resource=user-color-cyan-response`を検出し、commit0で拒否した。旧revision3／D Sourceと画面を保持し、復旧はnumeric no-changeとしてrevision4へ進んだ。この技術検査を作者の画質修正回数へ混ぜない。

## 閉鎖と次工程

最終v2は共有27731Present、通常画像readback／CPU画像転送0、Session Capture5。producer603／603、consumer25／25、discovery76／76を回収し、native live／allocation0を確認した。共有NT export9／9・consumer NT9／9、process handle1／1、outstanding slot0、consumer終了確認true。collectible context5／残留0、render thread／背景準備worker閉鎖、failure／cleanupFailureなしである。

v1の7597Presentとそのproducer2つ・共有再接続の回収は別runへ保存し、v2のsameDevice成功数へ加算しない。全suiteや別Targetの認証をこの限定CPU／GPU確認へ合算しない。

次は残るCPU Compose／Cook・Module生成・Main切替の内訳と再利用、scratch容量を先に改善し、その後、資源を読むShader、Compute／Resource／History接続や複数Pass編集を含む制作課題へ広げる。候補の依存範囲・History／Motion保持と失敗旧状態維持を明示してから、GPU2や大きいPlanへ拡張する。

API探索では、実装に一致する入力・Capability・最小例、成分操作とエラー経路の取得を改善する。Sessionの永続保存・復元、一般LLM制作課題の操作数／修正数／実画像までの時間、全DebugConsole profile／Target／SDK／AOTは残務。今回の成功は海の参考画質、任意の描画編集、安定60FPSの達成を示さない。
