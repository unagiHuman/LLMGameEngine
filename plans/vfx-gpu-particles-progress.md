# GPUパーティクル・初回V1進捗

現在のroot制作追加は[双彗星の連結トレイル](vfx-trail-sample-progress.md)／[Sample契約](../spec/vfx-analytic-trail-sample-v1.md)。粒子残光に続き、二本の80segment indexed stripを公開Compute Geometry／Additive／Bloomで制作した。512頂点、8作者Pass／6Compute／8Buffer／0History。accepted engine DLLを再利用し、限定CoreCLR／GPU1のfocused16（CPU／Cook含む）、owned247,092bytes・bindingなしcold exact、1080p共有360／Camera336・通常画像転送0・回収を確認。[AI素材と実録画](../assets/showcase/vfx-trail-lab/README.md)。有限作者軌道を再生成するゲーム側helperで、未知attachment履歴の新engine APIではない。以下は過去の工程とし、結果を合算しない。

現在のroot次工程は[魔法弾・出生点軌道](vfx-magic-flight-progress.md)／[公開契約](../spec/vfx-birth-path-v1.md)。炎を`codex/vfx-campfire`へcommit／push（`d0af0ef`）後、出生clockのBezier位置へ残光を置くAPIと、有限の飛行／着弾Sampleを追加した。18作者Pass／14Compute／19Buffer／4History、限定CoreCLR／GPU1のfocused70（CPU含む）／Catalog76、3atlas owned436,228bytes・bindingなしcold、1080p共有240／Camera178・通常転送0・回収を確認。[AI素材と実録画](../assets/showcase/vfx-magic-lab/README.md)。以下の炎工程と元V1は各時点の履歴として読み、件数と製品範囲を合算しない。

現在のroot追加は[炎の立体感と煙の流れ](vfx-volume-flow-progress.md)／[公開契約](../spec/vfx-volume-flow-v1.md)。一般の有界発光／吸収と出生点curl変位を使い、体積炎・横風・裂けた煙を21Pass／4Historyへ接続した。限定CoreCLR／GPU1のfocused118（CPU含む）／Catalog76、3atlas owned499,458bytesとbindingなしcold、実1080p共有720／Camera719・通常転送0・全回収を確認。[実GIF](../artifacts/vfx-volume-flow/vfx-volume-flow-final.gif)。以下の19Pass版と元checkoutのV1は各時点の履歴で、合格件数を合算しない。

現在のroot追加結果は[共有Campfire・広いBloom・Heat](vfx-campfire-progress.md)／[公開契約](../spec/vfx-campfire-v1.md)。3Emitter／128slot・燃料／局所光／Bloom／Heatを19Pass／4Historyへ接続し、限定CoreCLRの統合116／Composite67／Bloom84／旧単体炎34／Catalog76確認、3atlas owned保存・2cold／1080p共有720・通常転送0・回収を確認した。[実GIF](../artifacts/vfx-campfire/vfx-campfire-final.gif)。以下は元checkoutのV1履歴で、root結果と成功件数を合算しない。

2026-10-09。`codex/vfx`／`artifacts/worktrees/vfx`で、固定capacityのGPU mesh火花とHDR Forward Additiveを実装し、**限定V1の主要経路をWindows CoreCLR／GPU1で確認した**。[追加計画](vfx-gpu-particles-plan.md) / [公開C#・layout／clock／保存契約](../spec/vfx-gpu-particles-v1.md)。V0の契約とV1の縦切りを対象とし、一般Emitterや煙などV2以降は後続。

## Sourceの現在地

- `GpuParticleAuthoring.BuildBurst/CreateMesh/EmissiveMaterial`と`GpuParticleBurstOptions`／`GpuParticleBurstComposition.WithTime`を追加。8〜16,384の2の累乗capacity、固定tetrahedron、解析ballistic位置／速度、ageによるemission fadeを公開C#から制作する。
- 2 NumericHistoryのpositionAge／velocityClockをGeometry前依存へ接続する限定能力を追加。使用時だけPlan JSON25と`compute-geometry-history-v1`を要求し、既存schema選択を維持する。
- 同clock保持、rewind／長いgap／cold ownerからのage0再開始を宣言。owned保存は現在宣言／clockとCook製品を保持し、GPU状態はcold復元する。
- `ForwardMaterialBlend.Additive`を追加。Opaque後のHDR RGB加算、read-only opaque Depth、ObjectId／Surface guide不変更、destination alpha保持、shadow caster拒否を接続する。
- ゲーム側の`assets/showcase/vfx-lab/Scene.cs`／`Module.cs`とPipelineProbeの`VfxParticleChecks.cs`を追加。Live例の周期burstはmoduleの明示rewindであり、一般Emitterの実装ではない。

LogicalStateAndVertexBytesはcapacity×352bytesで、8,192 slotなら2,883,584bytes。これは宣言の論理値であり、attachment／静的Mesh／Material／native peakや実性能の確定値ではない。

## 検証台帳

|対象|現在の判定|
|---|---|
|対象CoreCLR Build・公開API／Cook／JSON25／Capability拒否|Probe／Liveとも警告0・エラー0。GPU focused 32確認passed、既存Compute Ocean API＋Catalog 89確認passed|
|独立CPU式対照のGPU position／velocity／age|64 slot、初速最大error 1.02548e-6、0.3秒位置3.20981e-7・速度1.01852e-6。ageも一致|
|同clock bit保持、Camera、rewind／gap／寿命|passed。CameraのTickを同値に保ち、rewindはShader clockの変化で確認。dead slotの有限・縮退・UV.xの正規化age1確認|
|Additive overlap／Opaque遮蔽／alpha／Depth|重なる2 instanceのHDR寄与が倍、destination alpha保持、後登録のOpaque壁による遮蔽が背景と一致。ID／Surfaceのwrite maskはSource確認|
|owned cold保存／候補失敗旧版保持／GPU回収|passed。zero-normal GPU候補拒否後にrevision／state／保存bytes／pixel保持。6 ownerのcreated=destroyed、Live0・allocation0|
|1080p共有Present・移動Camera・通常転送量|2,048 slot、180frame／Camera179変更、1920×1080→1440×810、2 History世代1、通常画像転送0、回収確認|
|GPU時間／host throughput／native peak／長期60|下記の短期比較・600frame確認済み。安定60は未認証|
|NativeAOT／SDK生成ゲーム／他Target・LLM制作評価|未確認|

## 確定したProductと原本

全記録はVFX checkoutの`artifacts/vfx-v1/`。`final-source-manifest.json`に対象Source30ファイルとProduct5ファイルのSHA256を保存した。Probe hashは`1d7eb72065a7946e39f50d352b102f4081b16787f8b5dc4f5078c0dd6cdc9467`、Live hashは`9f5a6d63f2821010e4515b39594879a68345be72ca68957d71bc7167bca341a1`。ゲーム側Scene＋Module hashは`98ba80008ed665a0bba85a7df72043522fe1895afddf20467277e928fed606fa`。

- `build/build-probe-v7.log`／`build/build-live-v3.log`: 最終CoreCLR製品。locked restoreと固定.NET／Slangを元checkoutから再利用した。
- `gpu-v5/report.json`／`plan.json`／`vfx.dpv`／4 Capture: focused 32確認。`build/catalog-api-v2.json`: API89確認。Catalog v65／22契約、overview raw32,737bytesで32,768bytes内。API9件以上は先頭4＋末尾4、参照5件以上は先頭2を概要に表示し、省略数と`--id`取得を明示する。Unsupportedと個別契約の全情報は保持。
- `live-v2/live.json`／`consumer/aureole-*.png`: 実共有表示とCapture。`vfx-lab.gif`は31個の実consumer PNGを960×540へ縮小し、simulation clock間隔でGIF化。生成画像による動作再現ではない。
- `profile-v2/`／`baseline-v1/`／`noprofile-v1/`: 費用の原本。`metrics.json`と`analyze_runs.py`に集計と方法、`source-baseline/`に火花を外した比較Sourceを保持。

途中のBuild／GPUの失敗原本は削除しない。初回BuildのAPI名、gpu-v1のMaterial検証ABI指定、gpu-v2のJSON空白依存の判定を修正した。gpu-v3／v4は途中Sourceの成功原本として保持。最終Wang32乱数・clock検査・速度oracleはgpu-v5で確定し、以前の成功を加算しない。統合時のCompute Ocean GPU成功もVFX成功へ数えない。

## 実共有表示・回収

DeviceはNVIDIA GeForce RTX 4070 Laptop GPU、Vulkan1.4.341。Native validation layerは有効化していない。LiveはWindows HDR Forward、RenderThread1、GPU受付容量1、2,048 slot、seed17、life2秒、明示3秒rewind、Camera移動。Forward GPU2は未対応で`GPU_FRAMES_FUSED_DEFERRED_REQUIRED`を返す。

live-v2は180frame完了／Present180、Camera179変更、値更新180、History世代[1,1]／frame[181,181]。producer1920×1080をconsumer1440×810へ縮小表示し、通常imageReadback／cpuImageTransferは0。要求したPNG CaptureとGeometry guardの小さい検査metadataは別に扱う。値更新は不要Cook／native再作成／粒子ごとの通常readbackなしをfocusedで確認した。

producer190／190・peak258,354,256bytes・submitted/completed186／186、discovery76／76、consumer23／23・submitted/completed180／180、export NT9／9・consumer NT9／9・process1／1を回収。consumer exit確認、retired owner Live0、失敗・cleanupFailureなし。600frameのNoProfile runもproducer190／190・serial606／606、consumer600／600、NT9／9、2 History世代1／frame601で正常回収した。回収台帳を独立した資源寿命総数へ合算しない。

## 短期費用比較

同じ最終Product、床／Box／Camera／extent／animation-step、180frameのProfileで、火花とそのComputeを外したbaselineを比較した。比較順はVFX→baseline、GPU runは逐次実行。先頭30frameを除いた150frameのproducer timestamp Pass合計を用い、consumer Present時間は含まない。seedを使わないbaselineは別Source hashである。負荷・画面占有率・作品品質の一般性能へ外挿しない。

|指標|火花なし|2,048火花|
|---|---:|---:|
|producer GPU Pass合計 中央値／p95 ms|1.158576／3.273280|1.195616／2.057696|
|Forward pass 中央値／p95 ms|0.060416／0.063488|0.075776／0.092160|
|粒子更新・頂点展開・guard・History copy 中央値／p95 ms|0／0|0.024896／0.026240|
|producer native peak bytes|257,272,160|258,354,256|

全GPU中央値の差は0.037040ms、native peak差は1,082,096bytes（約1.032MiB）。粒子関連PassとForwardの各中央値の単純合計は0.100672msだが、floor／Box描画を含み、粒子だけのdraw時間ではない。最大capacityや強いoverdrawは未計測。粒子状態・生成／安全頂点の論理量は2,048×352=720,896bytesで、静的MeshやMaterial／alignment／attachmentを含むnative peakと区別する。

true NoProfile600frameはCamera599変更・Present600。先頭30とCapture frameを除いた569frameのreply中央値11.8833ms／p95 21.4252ms。最初と最後のwarm enqueue間から求めた短期host throughputは153.556FPS（間の要求Capture等も含む）。これはconsumerの表示周波数や長期60の認証ではない。GPU profilingなしをlive.jsonで確認し、p95が16.67msを超えるため安定60未達として残す。

## 次の受入と残務

V1の固定mesh burstは公開C#→GPU状態更新→HDR描画→共有Presentまで確認した。次はV2の継続Emitter／event／slot再利用、pause／step／resetと冷復元政策の拡張。境界設定の広域GPU検査・最大capacity／overdraw、実Liveでの構造Reload、NativeAOT／SDK／他Target、LLM制作pilotは追加確認とする。

R30／A12は限定V1の初回実装。一般Emitter、billboard、煙のalpha／sort／soft particle、collision、ribbon、大量粒子のcompaction／indirect、GPU checkpoint、透明Motion／Temporal、fluid／Volumeは後続。海Sceneとの併用は既存24Pass／4History予算と費用を評価してから行う。旧OpaqueのJSON／hash、既存Catalog overviewの32,768bytes上限、所有・候補交換を維持する。
