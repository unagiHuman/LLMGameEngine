# Shader Cook依存生成の待ち時間削減

2026-10-12。成功したShaderのSource生成・wrapper組み立て・Source SHA／依存key計算を、current jobと明示Session snapshotで再利用する。標準C#によるShader／Passの構築と変更、現在の型・resource・C#行の検査を維持した。[一致条件・所有・容量の契約](../spec/live-cook-dependency-reuse-v1.md)。

固定した公開C#制作課題のwarm 8変更で、依存区間中央値は **26.3428→1.9290ms（約93%削減）**、Compose／Cook Buildは **60.5173→42.0269ms（約31%削減）**。[原本と記録の照合](../artifacts/live-cook-dependency-20261012/completion.json)。前工程の約46msを今回の変更前値へ付け替えず、今回同条件で測り直したbaselineを基準にする。

## 実装

post／material／gbuffer／gbuffer-lightingの4 familyへ適用。生成成功時の要求identity・family・Source SHA・Binding ABI・従来のCook keyだけを不変recordで保持する。ShaderProgram、生成結果／Source map、作者Module／callback／collectible Type、GPU handleは保持しない。失敗をcacheに保存しない。

要求identityはIR／Stage、Shader kind、packed／scalar policy、vertex IR、screenData、G-buffer layout、固定wrapperの内容hash、Cook recipe、生成binaryのMVIDを区別する。scalar samplingの環境設定は要求時に一度読み、その値を実生成にも使う。固定forward／HDR wrapperは毎回実ファイルを読み、承認済みhashを検査する。既存disk製品keyは変更しない。

canonical IRが含まないNode／NativeのSource spanは現在のProgramで検査する。不正なら成功cacheを使わず、通常生成のfresh診断へ送る。部品port／resource／C#行のinspectionとComposeのTarget検査も現在の宣言から作る。再利用後もPackageのIR／Source／ABI／layout／screenDataを照合し、disk／coldの通常製品検査を維持する。

current／snapshotのdescriptorはそれぞれ32件／4MiBのUTF-16論理本文まで。snapshotへは実際に使用した製品のdescriptorだけを残し、超過は通常生成へ戻す。BeginJob／ReleaseCookCacheはcurrent descriptorとrestore sourceを解放する。最終warm snapshotは17件／22,166bytesで、既存file17件／4,223,688bytes、Package receipt17件／7,577,072bytesとは別計上。3層のcurrent＋snapshot論理上限264MiBは、CLR object等を含む実heap上限ではない。

## CPU比較の条件と結果

Windows CoreCLR Release、pinned .NET 10.0.401。以前のAureole制作C／Dと、その公開式の係数だけ変更したEの同じ凍結byteを使用した。15作者Pass／History0、同Camera／clock1.6。CPU fixtureはDevice能力を明示宣言し、実GPUを作らない。新しいLLMが別課題を解いた制作評価ではない。

baselineは前工程の受理済みDLLを使用し、今回あらためてCPU計測した。optimizedは今回のfocused Build。両者は同じ初期Cook cacheの独立コピーから開始し、C prime→最初のD→初回E→D／E交互8変更の11roundを各1回実行。primeと初回変更はwarm中央値から除外した。

| warm 8変更の中央値 | baseline | optimized |
| --- | ---: | ---: |
| 依存区間全体 | 26.3428ms | 1.9290ms |
| Compose／Cook Build | 60.5173ms | 42.0269ms |
| Snapshot export・cleanup込みReady | 62.4060ms | 44.2766ms |
| current threadの累積割当 | 24,825,340bytes | 16,335,952bytes |
| EnvironmentLighting Bake | 12.5484ms | 14.0211ms |
| 検査済み16製品のreceipt再利用 | 0.0237ms | 0.0269ms |
| 製品file export | 0.6204ms | 0.6103ms |
| Snapshot export | 0.7278ms | 0.7613ms |

optimizedの各warm変更は16依存descriptorを再利用し、変更したShaderの1依存だけ生成した。内側のdependency-generate中央値0.3263ms／dependency-reuse 0.0110msはdependency全体に含まれるため、足し合わせない。Source guard、固定wrapperの読込・hash、ABI、要求identityと照合はhitでも残る。Buildの範囲はbaseline52.92～76.50ms、optimized35.13～53.58msで、前工程とのJIT／runtime等のばらつきもある。

両製品の全warm変更で新Cook／Compiler startは0、16製品のPackage receiptを再利用した。全11roundのPlan／Scene hash、現在のCost／Components／Bindings、file件数・bytesは一致。Source SHAは絶対pathを含むため出力directory間で異なり、各絶対pathと同じ凍結作者byteから再計算して照合した。各11collectible contextを退役し、残留0。

初回Eは両製品で新Cook1／Compiler1。Build383.2469→322.9614ms、Slang実行218.9637→230.3299ms。この単発の全差をcacheだけの改善率にしない。C# Compile・Module構築はBuild／Readyの外で別計測し、割当はcurrent threadの累積量で実常駐heap量ではない。

## 限定確認と実GPU

[新規CPU fixture17項目](../artifacts/live-cook-dependency-20261012/cpu-dependency-checks/report.json)がpassed。4 familyの旧key一致、current／別owner再利用、使用済みsubsetとrecipe、kind／packed／screen／vertex／layout／scalarの区別、現在の不正Source span、実wrapper変更・欠落、明示解放、32件fallbackを確認した。既存の検査済みPackage fixtureを使用し、compiler／GPUは起動しない。4MiB超過の実負荷試験は実施せず、上限条件を監査した。Source spanのReflection破壊fixtureはその診断だけの確認であり、任意のReflectionによるグラフ破壊を保証しない。旧CPU全suiteは反復しない。

実GPUは今回の新製品でC／D／Fを描画し、前工程で保存した受理済み製品の実PNGと比較した。旧GPU runを今回再実行したとは扱わない。GPU1／render thread、固定Camera／cold clock1.6、History0、driver pipeline cache明示off。1920×1080 producer／Capture、共有Game ViewのPresentは1440×810へ縮小。C／D／Fの実PNGは旧記録とbyte単位で完全一致し、Capture条件も一致した。Fは今回の独立cacheで新Cook1／Compiler1。

同Fの分母を0にした候補は実GPUで `COLOR_SHADER_REPLACEMENT_NONFINITE: resource=user-color-cyan-response` として拒否。拒否後と同Source復旧後の実PNGは受理済みFと完全一致。交換前後のDevice世代・前段Motionを保ち、候補scratch約166.1MiBを退役し、native net増分0。

今回の単発Reloadは、初回worker DでCompose／Cook769.0730ms・最初の新Present1105.0865ms、新Cook Fで414.3266ms・702.0271ms。復旧no-changeは39.4686ms・132.3066ms。初回compiler確認やC# Compile／Module／Main、GPU待ちが含まれるため、これらをCPU反復中央値の短縮へ読み替えない。GPU profilingはoffで、GPU速度／60FPSを認定しない。

共有15,681Present完了、通常画像readback／CPU転送0。cold Captureは5回。所有processを閉じ、producer603／603、consumer25／25、discovery76／76、NT／process handle、旧context5・残留0、worker／render threadを回収し、failure／cleanupFailureなし。最終completionの記録照合は実験原本からの集計で、新規回帰suiteではない。

## 対象製品と再現

- baseline：`artifacts/live-cpu-authoring-20261012/build-optimized/products`。今回の[固定DLL・以前のSource・CPU・旧GPU reference](../artifacts/live-cook-dependency-20261012/baseline-runtime.json)から辿る。
- optimized：`artifacts/live-cook-dependency-20261012/build-optimized/products`。凍結Source、Build、製品hash、同hashの再利用DLLは同directoryのJSONへ保存。
- focused BuildはVulkan22.9128秒／Live8.2565秒のwall time、各警告0／error0。Core／Rendering／Rendering.Live DLLは前工程から明示再利用。Build中と最終確認後のSource／製品hashを照合した。
- CPU CLI：`authoring-cpu-benchmark --engine-root <repo> --output <dir> --variants artifacts/live-cook-dependency-20261012/variants --cook-cache <independent-cache> --rounds 4`。
- 限定CLI：`cook-dependency-reuse-check --output <dir> --fixture artifacts/live-cpu-authoring-20261012/cache-seed`。

CLIはpinned dotnetから対象 `Engine.GraphicsShowcase.Live.dll` を起動する。今回のBuild／CPU／GPU確認に新しい失敗はなく、前工程の失敗原本は前工程へ残す。

## 次の優先

1. 初回workerのcompiler確認、Module構築とMain切替の待ちを、実測区間ごとに削減する。
2. 反復に約14ms残るEnvironment Bakeと、新Shaderだけの生成・Slang Compileを調べる。
3. GPU候補scratchの容量と準備、その後resource付きShader／Compute／Historyの制作課題・差分交換を広げる。

API探索と失敗箇所／接続経路、Session永続保存・復元、一般LLM成功率・修正回数・完成時間、全DebugConsole profile／SDK／NativeAOT／他Target、海の参考画質とGPU高速化／安定60FPSは別の残務として維持する。
