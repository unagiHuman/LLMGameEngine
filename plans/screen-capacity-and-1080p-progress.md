# 16ステップ構成の容量削減と1080p実測

2026-10-04の明示依頼。公開Shader / Pass / Resourceの[Screen品質構成](screen-space-quality-progress.md)について、16 march / 4 refinementの保存拒否を解消し、実AOを含むfull 1920×1080へ接続した。[契約と公開API](../spec/screen-capacity-and-1080p-v1.md)を参照する。W74 / W75と制作ロードマップS3 / S5の限定追加であり、UE相当全域・LLM制作成功率の完成ではない。

既存の保存512KiB、展開8MiB、各製品1MiBは維持した。Slang `-O2`と依存Keyの更新に加え、予算超過時だけSPIR-Vのbyte配置を可逆変換するDPV4を追加した。O2ではSource、IR、Binding、有限値検査を維持し、DPV4ではCook済みGPU命令の全byteを保存前後で維持する。Pass削除・8ステップへの暗黙変更は行っていない。旧DPV1 / 2 / 3の読込も維持した。

|対象|以前の製品|O2製品|結果|
|---|---:|---:|---|
|SSR 16 / 4 SPIR-V|748,628 B|649,412 B|約13.3%減。生成Sourceは同じ|
|AO空間filter SPIR-V|644,108 B|606,348 B|有限値検査を維持|
|SSR空間filter SPIR-V|598,428 B|570,224 B|有限値検査を維持|
|従来の品質fixture・16 / 4保存|512KiB超で拒否|367,967 B / 展開4,242,480 B|DPV4。診断専用2Passは作者が明示除外|
|実AO16 + SSR16 / 4 + 相対Hi-Z + filterの保存|今回追加|412,875 B / 展開4,554,656 B|CoreCLR / NativeAOT全bytes一致|

以前の8 / 2保存494,132 Bとの画像同値は主張しない。今回の旧16 / 4 fixtureは独立した数値参照で確認した。全ShaderのSource / IR / Reflection / SPIR-V digestが保存前後で同一で、既存Loaderの各製品検査を通る。

CoreCLRの[品質run](../artifacts/screen-capacity1080/quality-core-v2/report.json)、NativeAOTの[品質run](../artifacts/screen-capacity1080/integration-native-v1/run-NativeAOT/report.json)は各105検査。各正常8 Rendererに加え、別PIDの復元1 Rendererがlive / allocation0。NativeAOTは直接関連する[Temporal AO / SSR回帰](../artifacts/screen-capacity1080/integration-native-v1/regression-NativeAOT/report.json)各76検査・正常7＋復元child1の回収も確認した。[統合script記録](../artifacts/screen-capacity1080/integration-native-v1/report.json)を保持する。全旧回帰・Clone・CI・正式保存点は追加していない。

相対Bufferの`RenderLevel(0..11)`、一般Bufferの明示`StorageBudget`、schema9の保存 / Export / Target再構成を追加した。固定1〜512、既定64MiBは維持する。性能構成は256MiB上限を作者が明示し、実数値7Bufferの論理合計176,256,000 Bを使う。各BufferはDEVICE_LOCAL。Image / staging / shared slotを含む総VRAM予算とは別である。過大予算、未知 / 重複field、固定 / 相対extentの矛盾、旧schema偽装を拒否する。小解像度の相対Hi-Z 3階層は独立min / max参照と差0。

測定機はWindows x64 / NVIDIA GeForce RTX 4070 Laptop GPU / Vulkan1.4.341。実AO16 samples、SSR16 / 4、Hi-Z 3階層、Depth / Normal / ObjectIdを照合する3×3 AO / SSR filter、typed合成とTone / outputを全1920×1080で実行した。16:9直交Cameraの2枚の不透明Quadでtarget z=-0.4。Temporal、Bloom / FXAA、Neuralは含まない。

別PIDのWin32 consumerへ3 slotのGPU画像を共有し、1920×1080 Swapchainへ実`vkQueuePresentKHR`、Present fence、releaseを確認する。2秒warmup＋6秒以上の測定。raw / [CoreCLR結果](../artifacts/screen-capacity1080/performance-core-v2/report.json) / [NativeAOT結果](../artifacts/screen-capacity1080/performance-native-v1/report.json) / [原本からの集計](../artifacts/screen-capacity1080/summary-v1/report.json)を保持した。

|Runtime / 構成|計測Present数|実Present / 秒|GPU平均 / p95|外側frame p95 / 最大|
|---|---:|---:|---:|---:|
|CoreCLR / Forward対照|976|162.49|1.359 / 2.754 ms|14.542 / 22.078 ms|
|CoreCLR / 新構成|505|84.02|7.907 / 9.525 ms|14.197 / 17.102 ms|
|NativeAOT / Forward対照|883|147.08|1.30 / 2.12 ms|16.88 / 36.10 ms|
|NativeAOT / 新構成|505|84.02|7.51 / 9.14 ms|14.99 / 19.05 ms|

平均・p95は6秒windowの値で、Driverの内部時間や長時間安定60FPSを認証するものではない。外側時間にはCPU準備、描画Fence、共有copy、consumer Present、JSON / IPC、1ms polling、profile NDJSON出力を含む。GPU時間は描画graphの連続bottom-of-pipe完了差分の合計。共有copy / consumer PresentはGPU Pipeline時間の外にある。各p95を加算しない。Core / Nativeの差は同じShader製品でも計測条件・周波数等で変わり、NativeAOTによるGPU高速化とはしない。

|GPUの主な完了区間|CoreCLR平均|NativeAOT平均|
|---|---:|---:|
|SSR 16 / 4|2.22 ms|2.18 ms|
|AO空間filter|1.15 ms|1.11 ms|
|AO16 samples|1.10 ms|1.04 ms|
|SSR空間filter|0.89 ms|0.82 ms|
|合成|0.65 ms|0.59 ms|

SSRが最も重いPass。次にAO / SSR filterとAO計算が占める。新構成のCoreCLR外側平均11.899msに対しGPU7.907msなので、GPU外には共有・Present・CPU / IPCなど約4msの差が残る。これは個別費用の独立測定ではなく、2種類の測定区間の差である。

効果を実行した画素数も計測外のTensor取得で確認した。両RuntimeともAO Surface 410,832画素、visibility < .995の遮蔽322,776画素、最小visibility0.91128826、SSR hit84,240画素、最大confidence0.39690006。要求時の[実1080p画像](../artifacts/screen-capacity1080/performance-core-v2/quality16/consumer/capture-671.png)を保持する。計測中はproducer画像readback / consumer画像readback / CPU画像転送0。計測後の画像1回8,294,400 BとAO / SSR Tensor計66,355,200 Bは要求時診断として別に記録し、時間windowへ入れていない。

性能probeは各Runtime 16の構成 / JSON / 相対Hi-Z検査に加え、全通常frameの画像転送ゼロ、timestamp Query成功、実Present完了、資源回収を内部検査する。各Runtimeのsession / 旧owned復元は正常5 Renderer、性能producerはForward118 / 新215 native資源を作成し全回収。consumerは各23 / 23 / live0、各接続NT duplicate9 / 9、producer export9 / 9とprocess handle1 / 1を回収した。新producerの追跡allocation peakは約601.96MBで、Driver内部allocationを含む総VRAMとは区別する。

初回[CoreCLR性能](../artifacts/screen-capacity1080/performance-core-v1/report.json)はtarget z=-0.425の場面で82.98 Present/s、GPU7.921ms、frame p95 14.488msだった。効果の画素数を測っていなかったため、z=-0.4のhitを含む場面と計測外Signal診断を追加してcore-v2 / native-v1を測った。初回を成功するまで取り直した値として上書きせず、異なるfixtureの結果として保持する。

初期`build-core-v1`はprobeが未存在のPlan.Bufferを呼んだため、`build-core-v3`はinternal ExportFilesをprobeから呼んだため失敗した。public宣言handleとManifest digest照合へ修正した。[quality-core-v1](../artifacts/screen-capacity1080/quality-core-v1/report.json)はO2 / quality9でも保存予算を超えた原本。DPV4追加後に保存を通した。O3、via-GLSL、単純delta / xorの局所容量試験は採用せず、[試作原本](../artifacts/screen-capacity1080/optimization-v1)を保持する。

Catalog v7は17契約、CLI保存32,552 UTF-8 bytesで32KiB内。`eng/shader.ps1 catalog --id pipeline.numeric-buffer`と`--id screen-space.effects`から公開入口と制約を取得できる。再確認は次を使う。

```powershell
pwsh -File eng/verify-screen-performance.ps1 `
  -OutputDirectory artifacts/screen-performance/<new> `
  -ShaderDirectory artifacts/gpu-game-view/integration-v7/shaders/a
```

今回CoreCLRは品質build-v4 / 性能build-v6、NativeAOTは既存品質scriptのbuild / 性能build-native-v2で実行した。品質後の変更はCatalog説明と性能fixture / 診断で、GPU実行基盤の変更ではない。新scriptは同じ個別commandをまとめたもので、parser / 差分確認済み。今回その新wrapper全体を再実行していない。文書編集後も同じGPU検査を追加反復していない。

残る範囲は、長時間 / 広範囲動画の性能・品質、空間＋Temporalの統合、階層ray traversalと小さい交差の拾い方、Console / SDKでの新構成の保存・再開、複数View / 一般変形 / 他GPU / 他Target、一般GI / Volume / RT、LLM制作課題の比較評価。今回の短時間実Presentをこれらの完成に読み替えない。
