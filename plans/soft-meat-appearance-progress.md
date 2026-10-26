# 柔らかい肉Sample：鹿肉の色・繊維・切断面

2026-10-10。`codex/venison-butchery`、開始commit `f1f661a`。[Sample入口](../src/Samples.SoftMeat/README.md)／[材質と材料座標の契約](../spec/soft-meat-appearance-v1.md)／[素材・厳密Prompt](../assets/showcase/soft-meat-appearance/README.md)。脂肪の少ない生の鹿肉として、深い赤の色むら、細かな筋繊維、薄い結合組織、弱い凹凸と湿った艶を追加した。外面と新しい切断面に別の材質を使う。

![実描画のスライス肉](../assets/showcase/soft-meat-appearance/preview.png)

[実録画GIF](../assets/showcase/soft-meat-appearance/preview.gif)は実1080p描画の300PNGから作った960×540、simulation clockで10秒の再生である。再生速度を実測FPSへ読み替えない。原本は[visual-v1](../artifacts/soft-meat-appearance/visual-v1/report.json)へ保存する。

## 制作と主要確認

内蔵imagegenで2枚の色画像を生成し、原本を保ったまま512×512 RGBA8へ形式変換した。外面は筋繊維、切断面は繊維端と薄い結合組織。材質は公開C#の`Texture2DAsset`／Surface shader／`MaterialNormalMapping`から組み立て、木製板もC#画像で制作した。画像を実録画として扱わない。材質の弱い凹凸は実形状の変位ではない。

`ExportSurface`へ描画専用Rest座標を追加し、三角形ごとの材料UVを作る。つかむ・たわむ・分離・転倒時も模様が現在の肉片へ追従する。現在Position／Normal・cut indexは元のままで、UV seamのため描画頂点だけを分ける。物理状態、120Hz・6反復・4barrier、刃・係数・切断予算・Jobs既定2workerは維持した。

focused Build 34.29秒、warning0／error0。frozen製品のCPU39項目は全通過。旧版と主測定2,400rowの全非時間fieldが一致し、300録画Frame／Tick／slice診断も一致した。切離phase105、静止確認176、最大たわみ4.580457mm、最終傾斜89.863623°、床30接点、主肉proxy貫通0を維持する。[品質・完成台帳](../artifacts/soft-meat-appearance/completion.json)。画素は今回の材質変更で意図的に変わる。

実録画では切断中・切離直後・転倒・静止を確認した。別の自由操作600frameでは、つかむ・浅い切れ込み・分離・片の再grabを含む38回の成功cutと20枚の実PNGを確認した。大きな伸びでは模様も伸び、粗い境界と矩形の輪郭は残る。角を丸めた新しい肉形状、全方位の繊維方向、内部散乱・透過・血液、皮・骨・調理は後続へ保持する。

## このPCの描画込み測定

i7-13620H／16論理CPU、RTX4070 Laptop 8188MiB／driver610.78、Windows CoreCLR・固定.NET10.0.401。旧component-v2のEngine.Core／Rendering／Vulkan DLL・PDBを完全再利用し、engine Sourceは変更していない。新しいSurface材質のためHDR Forward、Shadow、既存extract／tone／scale／packを使う。Bloom／FXAAはOFF。色画像だけの負荷比較ではない。

旧版→今回版を各一回、600frame warmup＋1,800frame、15mm、producer1920×1080／consumer1440×810、FIFO・3 Present contexts、60Hz pacing、2×120Hzで測定した。PNG録画・内部GPU Profile・latency観測はOFF。Workは入力・cut・物理と診断・surface・Draw／共有・consumer返信を含み、startup／pacing／観測の保存を除く。切断〜30連続frameの静止確認まで117×3周期＝351frameを全対象集計した。

| 方式 | 中央値 | p95 | 最大 | 16.67ms超過 | 刃終了後の超過 / 168 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 旧Jobs・2worker | 9.1967ms | 16.5618ms | 30.6973ms | 16 / 351 | 7 |
| 肉材質・2worker | 9.4581ms | 18.2182ms | 36.0656ms | 22 / 351 | 7 |

全1,800frameの超過は旧57／新54。新frame開始間隔は平均16.673087ms、平均59.9769frame/秒、p95 17.1049ms／最大38.8398ms。**切断から静止まで安定60FPSは未達**。今回のactive中央値差は+.2614msだが、p95と超過数は増えた。実行順反転とPC条件の厳密固定をしていないため、差のすべてを材質コードへ帰属しない。[旧主測定](../artifacts/soft-meat-appearance/main-baseline-2/analysis.json)／[新主測定](../artifacts/soft-meat-appearance/main-appearance-2/analysis.json)。

別の自由操作＋GPU Profile runは600frame・20PNG。先頭30とCapture frameを除いた551件の7pass query範囲の合計は中央値2.042528ms／p95 2.617248ms、Forward .405504ms、Shadow .023712ms。これはpass時間の和で、frame span・共有copy・consumer Present・物理・wall FPSを含まない。主測定への合算や性能改善の根拠にしない。[GPU原本と集計](../artifacts/soft-meat-appearance/gpu-summary.json)。

## 資源と保存

3画像のmip込み論理容量は3,145,724bytes。主測定producer native peakは旧80,976,096bytes→新261,504,848bytes。HDR画像・post bufferを含む増加であり、肉textureの3MiBだけではない。consumerは両主runとも26,542,080bytes。録画runはconsumer stagingを含み34,836,480bytesになる。全4runで正常終了、producer／consumer Live・AllocationBytes0、serial完了・NT handle閉鎖、通常画像readback0を確認した。

新Sample DLL SHA256 `b616408292de7187880cd68bbb103ba0eebb0d1d2cd70869d7aad7dfbed6ad8a`。[Source・embedded素材とEngine照合](../artifacts/soft-meat-appearance/appearance-v1-freeze.json)、各runのmanifest、run専用Cook2packageとcompiler記録を保持する。材質IR `f4ce8bf97af7b1606d523d86d90ac9bdcee535887a2396c49851bfc12a540cd9`、Surface cache key `76f9d972f939aed3e661f29fef43a7167acd21e3ee1d290255ed3657f7123568`。Cookは起動時だけで、描画loopにはない。固定compilerとeffects SPIR-Vは祖先checkoutの既存製品を使う。`-ShadersDirectory`へ旧6Shaderだけを渡す場合は、effectsも必要になる。

次は矩形輪郭と繊維方向の自然さ、必要ならHDR postの転送量・保持画像の削減を対象にする。切断・物理・描画の外れ値という前工程の性能残務を維持する。SDK／NativeAOT／別Target・全root回帰・全角度全画素・長期安定60の正式受入とは区別する。
