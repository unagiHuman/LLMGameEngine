# 予算付きProbe更新 → 完全世代交換 → 動的GIの初回進捗

後続の[停止時間削減](dynamic-probe-hitch-progress.md)で、私有Capture・GPU候補検査・旧owner破棄を背景へ移した。本資料の原本・同期経路の測定値を保持し、同期spikeを次とする記述は本工程時点の履歴として読む。

2026-10-06。ユーザーの「それぞれ順番に作業よろしく」に対応。[公開C#契約・CLI](../spec/dynamic-probe-update-v1.md)。この工程の新規実装と代表確認を記録し、静的Probe・過去のConsole認証と区別する。

## 実装

1. 私有Source snapshotのCaptureを面単位、Diffuse／GGXをtexel単位、Depth visibilityをpixel単位へ分割した。Setup／所有Cube・hash確定も独立stageとした。旧同期Bakeと共通の積分を使用する。Queueに明示priority／開始Tick／同ID最小間隔と、Job数／合計論理payload上限・排他所有を追加した。
2. 完全なDiffuse／Specular／Visibility世代だけを公開する。現在Capture SourceとRevisionを照合し、最新受理済み値へTPB2をrebaseして全明示Cube pathを候補交換する。失敗時は旧描画owner・warm・archiveを保持する。所有GPU候補検査と回収を再利用し、追加Cookを要求しない。
3. 公開Shader／Pass／Resourceの間接Diffuseへ接続した。小室の直接光・発光・扉移動からProbeとDepth visibilityを更新し、主照明と独立した追加照明出力へ同じ世代を使う。直接光を含まないreceiver表示を用い、GI成分の反応を切り分ける。

## 確認状態

Windows CoreCLRの代表確認を完了。原本は`artifacts/dynamic-probe-update/`へ各Build／API／GPU出力を別名で保持した。最終製品は`products/core-v6`、CPUは`api-core-v6.json`、GPUは`gpu-core-v6/report.json`／`summary.json`。Buildは0警告／0エラー、CPU159・GPU425検査passed（sliceごとの繰り返しassertを含み、独立425課題とは数えない）。17 Renderer観測はCreated=Destroyed=2,341、live0／allocation0。Catalog v36／21契約／32,753 UTF8 bytes、Plan15と保存予算は維持。

CPUはramp sourceの全Cube bit、同extent mip0、独立constant energy、partial／cancel／zero／Disposeと公開Catalog予算を確認する。GPUは一回の同期pairとsliced pairの全SPB／SPV bytes、更新中の旧表示、通常Draw画像転送0、lighting-onlyのDepth維持、扉移動のDepth変化、間接光の反応、全明示pathの世代一致、最新値維持、stale／CAS保持、Queue所有・間隔、partial owner回収と完全保存／cold復元を対象とする。

48×32の間接光だけを表示するreceiverと16×16 Capture・Diffuse3／GGX8／16samplesを使用した。主照明と追加出力は全HDR値一致、受理済みgain .8は旧archiveを渡した最初の交換でも保存された。同期pairと分割pairは全SPB／SPV bytes一致、最終TPB2からのcold復元は全RGBA一致。正常Draw間の画像転送0は更新時や診断Captureの転送と分ける。

|変更|間接光の反応|反映wall|TPB2 bytes|
|---|---|---:|---:|
|直接光1→2|1,086 receiver画素変化。全RGB energyは各5.032169→10.064338で正確に2倍|314.0534ms|91,750|
|暖色発光追加|1,086画素変化。energyはR21.780973／G10.650170／B10.210796となり赤の増分が優勢|291.4258ms|91,943|
|扉を閉じる|1,135画素変化。Depth Cubeも更新され、各RGB energyは8.657938へ低下|297.1534ms|91,493|

4世代（同期一致用baseline＋3変更）をsoft2ms、最大1面／41積分texel／128 visibility pixelで進めた。以下は各AdvanceのCPU wallで、GPU timestampや通常Draw／診断／呼出し間の待ちを合算した更新遅延ではない。

|処理単位|回数|平均wall|最大wall|2ms超過|
|---|---:|---:|---:|---:|
|Setup|4|220.1775ms|237.9377ms|4|
|1面Capture|24|6.1023ms|13.1145ms|24|
|積分slice|56|0.0879ms|0.8159ms|0|
|Visibility slice|48|0.0248ms|0.3309ms|0|
|各Finalize|12|6.4152ms|20.9851ms|4|

hard作業数は全sliceで予算内、soft2msはSetup／面Capture／一部Finalizeで未達。別の同期候補反映wallは上表の約291〜314msであり、この実装をframe hitchの解消や60FPS中の継続更新完成とはしない。

最初のGPU `gpu-core-v5`はfixtureが未宣言の`tone`診断を呼んでfailedとなった。直接Deferred.Colorを返す構成の実出力`extracted`へ直し、検査許容を変えず最終v6で確認した。failed原本を保持し、v5の成功した部分を最終受入へ継承していない。CPU v3のCatalog32,820bytes超過と前Buildの型／変数衝突も原本を保持し、容量上限を広げず同じ公開契約と参照を保って例を短縮した。

再実行（GPUは固定Shader製品を明示し、新しい出力先を使用）:

```powershell
./.tools/dotnet/dotnet.exe artifacts/dynamic-probe-update/products/core-v6/Engine.Rendering.PipelineProbe.dll dynamic-probe-api-probe
./.tools/dotnet/dotnet.exe artifacts/dynamic-probe-update/products/core-v6/Engine.Rendering.PipelineProbe.dll probe-dynamic-gi --engine-root . --output artifacts/dynamic-probe-update/retry-new --shaders artifacts/render-authoring/integration-v4/run-CoreCLR/fixed --gpu
# 公開CLI（必要ならCoreCLR製品を準備）
./eng/engine.ps1 render probe dynamic-gi --output artifacts/dynamic-probe-update/cli-new --shaders artifacts/render-authoring/integration-v4/run-CoreCLR/fixed
```

公開CLIのPowerShell構文は確認した。上記GPU受入はbuilt製品からの直接起動で、公開wrapperの再Build・実GPU経路、Console／SDK／NativeAOT・他Targetは今回追加認証していない。

## 残務

`SoftMilliseconds`は不可分作業の途中で停止しない。Setup・1面Capture・Asset Finalizeや、別の同期GPU候補交換のspikeが残る。更新時のHDR／Depth readbackは残り、通常Drawの画像転送0と区別する。Sourceが変わり続ける場合の遅延許可／最大age、GPU非同期Capture・積分・descriptor部分更新、Console専用scheduler／watcher、一般Sceneの更新優先度と品質／漏れ・時間安定性、1080p／長期60は後続。

R11は単一donor・単一bounceの限定着手。多bounce、屋内外、大規模streaming、Lumen相当の完全品質、他Target、LLM制作課題評価、全旧回帰／CIは未確認。2 Probe完全保存容量の延期を維持する。branch／commit／pushは本工程で行わない。
