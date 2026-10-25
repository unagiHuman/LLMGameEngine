# Shader／Pass構造変更の待ち削減と実LLM制作

2026-10-12。Deferredで未使用のPipeline作成、構造候補準備前の不要なDrainを削減し、初期化の内訳をLiveへ公開した。さらに、作者LLMが独自Color Passを作り、実画像を見てShader構造を修正する1課題を実施した。[契約・計測の読み方](../spec/live-structural-iteration-v1.md)。

## 対象と実装

Windows CoreCLR Release、GPU1／render thread。`build-v1/products`はVulkanとLiveだけをfocused Buildした。wall timeは22.07秒／8.37秒、両方警告0／error0。Core、Rendering、Rendering.Liveは前工程の固定製品をSHA一致で再利用した。凍結Source、入力／製品hash、reused productsは[completion](../artifacts/live-structural-iteration-20261012/completion.json)から参照する。

Deferredの標準Forward／UI／named Forward Colorを省略し、Shader製品の読込とShadowは保持した。この課題では各ownerで3 Pipeline省略・実graphics Pipeline4を記録した。旧／新のnative作成数はAで478→469、Bで486→477。3組のShader Module／Pipeline作成が減り、同A・同Bの1920×1080 PNG SHAは旧／新で完全一致した。

宣言onlyの先行比較により、Shader／Pass等の構造候補はDrain0で完全候補準備へ進む。互換候補ではDrain後の同clock Scene検査とaccepted Bindingへの再接続を保持する。限定CPU13で宣言・外部製品・History変更、数値適用、変形Mesh、拒否旧receipt保持とJSON往復を確認した。実GPUでもB／C／非有限候補の先行Drain0、同Cへの復旧でDrain1／Renderer再利用を確認した。

## 待ち時間

旧／新ともdriver pipeline cacheを明示off。Shader Cook cacheとdriver内部のwarm状態は別に記録する。以下は1回ずつの観測で、効果の平均や安定性を認証しない。

| 変更 | CPU Compile | Authoring／Cook | GPU owner作成 | GPU検査 | Main切替 | 最初の新Present |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 旧版 A→B 新Pass | 142.58ms | 1121.71ms | 257.28ms | 49.31ms | 91.74ms | 1771.93ms |
| 新版 A→B 同新Pass | 137.28ms | 786.98ms | 256.54ms | 47.94ms | 100.53ms | 1439.87ms |
| 新版 B→C Shader構造修正 | 131.49ms | 450.37ms | 231.45ms | 55.56ms | 84.62ms | 1054.03ms |

旧Bは新Cook1／Compiler1、新Bはdisk再利用でCook0／Compiler0、Cは新Cook1／Compiler1。したがって1.77→1.44秒を今回の変更だけの効果としない。warm状態のGPU owner作成は旧／新とも約0.26秒で、大幅な短縮は示せていない。新B／Cの準備中には旧版92／51frameを描画した。これらの処理時間を全frame停止時間にしない。

初回Aのowner作成は旧7335.64ms／新6686.62ms。新しい内訳では`render-pipeline`6358.68msが大きく、主要Compute Pipeline作成が3074.06／1213.80／1038.47msだった。これは初回driver作成のCPU wall timeである。初回とwarm候補を同条件の改善率にしない。

非有限Shaderは実GPUで`PIPELINE_NONFINITE_RESULT: resource=user-color-cyan-response`を拒否した。候補作成259.13ms／検査63.42ms／回収84.19msはraw `reloadGpuPreparations`に保存されている。旧Cを保持し、同Cへの復旧はRenderer再利用、最初の新Present157.04ms。復旧CaptureのSHAはCと一致した。

## 作者LLMによる制作

課題は「Aureoleのcyanの輪・床線の発光を強調し、石・金・夕空を保つ独自Shader／Color Pass」。評価専用copyの基準Aでは作者がFogを外し、既存枠内でA14→B／C15Passを制作した。元Sampleを変更していない。

作者LLMがBの実画像を`view_image`で観察し、絶対輝度と色純度の区別が不足する点を理由にCへ修正した。型付きDot／Divide／演算を用いてcyan純度の正規化、C1選択、明部への追加量制限を組んだ。Shaderは29→47node、Native0、明示sample/input resource0、History0。Bで1080p HDR出力buffer1を追加し、producer native peakは33,177,616bytes増えた。CはBと同容量である。

[実A／B／C切替比較](../artifacts/live-structural-iteration-20261012/final-verification/comparison.html)はすべて1920×1080、同Camera、start1.5秒／step1/60秒／warmup6／最終1.6秒の実Capture。基準の中央cyan選択pixelではBのG/B平均が+18.13／255、Cが+12.74／255。遠景Skyと暖色柱の固定ROIはAと全pixel一致し、255飽和はない。LDR補助診断であり、HDR正しさや画質の絶対評価ではない。

制作のSource公開B／Cは2回、構造修正1回、Capture3／Compare2の5命令だった。作者はCをより落ち着いた寄与と判断したが、Bも既に良好で、Cの一般的な画質優位や参考海動画の再現は主張しない。初期Source準備、画像観察後の制作、全体経過とengine Build／旧新版測定の待ちは[作者記録](../artifacts/live-structural-iteration-20261012/authoring-task/task-record.json)に分けて保存する。別モデルやThree.jsとの成功率・完成時間比較はまだ行っていない。

API摩擦として、汎用Moduleでは`--inspect-source`用の任意interfaceが未実装であり、その入口は拒否された。実行後の一般Shader診断は取得できた。作者がFloat2成分の便利な型付き入口を見つけられず、UVによる中央強調を今回は見送った点も記録した。APIが存在しない証明ではなく、探索性の評価課題として扱う。

## 回収と残務

新runは23529共有Present、通常画像readback／CPU画像転送0、Capture4（制作3＋復旧検査1）。受理済みproducer3、拒否producer1、consumer49／49、共有NT27／27とprocess3／3、collectible context5／残留0、render thread閉鎖・native live／allocation0を確認した。[閉鎖receipt照合37](../artifacts/live-structural-iteration-20261012/final-verification/summary.json)はCPU13や一般GPU suiteに合算しない。

初期launcherがLive前にoutput directoryを作って拒否された試行、warmupだけの1Present、未対応SourceInspectionの試行は原本を残して成功runから除外した。GPU／CPU条件を緩めて受理していない。

次は同Deviceで互換Shader／Passだけの候補を作る設計へ進む。History／Geometry Motion／出力資源を候補側で隔離し、失敗時に旧状態を維持できる範囲から実装する。並行して、Compute／Resource／History接続を含む制作課題を追加し、探索・エラー修正・操作数・反映時間を比較する。Session永続復元、全DebugConsole profile、全Target／SDK／AOT、海の参考画質・GPU時間・安定60FPSは残務である。
