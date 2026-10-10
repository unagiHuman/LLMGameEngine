# 2026-10-09 セッション統合記録

rootの既存変更と各セッションの確定成果を、私有Gitの3-way統合でrepository rootへ取り込んだ。取り込みは831file（通常828＋`.agents`内3）、削除0。取り込み時のHEAD `cdba8f3`、branch `codex/learning-walk-experiment`、indexは変更せず、他worktreeも変更していない。[取り込み台帳](../artifacts/session-integration-20261009/applied.json)を参照。

|取り込み元|確定範囲|
|---|---|
|main `31339b7`|Build／SDKを含む確定成果|
|RenderThread `7f7a914`|Material Hash・Main採用・Present・背景Reloadまでの確定成果|
|Physics `080d3b6`|数千Body計画の工程4、明示容量・ECS・FIFO・保存まで|
|VFX `c2beb2a`|Windows CoreCLR／HDR Forward／GPU1の限定V1|

物理checkoutで進行中の生成・削除burst改善と未コミット変更は除外した。工程4の元結果は1,000個128Tick／途中再開、4,000個構築・Load＋64生成削除の範囲であり、削除／再生成の構造費用とSleep／Island・制作接続の残務を保持する。[物理進捗](physics-large-world-progress.md)と[VFX限定V1の制約](vfx-gpu-particles-progress.md)は統合完了と区別する。

rootのCloud／Air 10.69と見た目調整を保持した。沿岸mistは消散係数`.0015/m`、近クリップ面から20m以内0、20〜60mをsmoothstep、60m以遠full。既存の物理大気、密度LUT、Cloud構成は維持する。[近景を保つ空気遠近法](coastal-air-performance-progress.md#近景を保つ空気遠近法への調整)の距離調整前の性能値を、新設定や統合後のFPSとして扱わない。

統合時に、Blendに対応するMaterial Hash memo、GPU2経路での固定sampler metadata共有、Reload準備でmanifestに含まれる全9fileのコピー、背景Reloadでの明示Target Profile選択を修正した。実GPUで発見したShadow完了記録の上書きも、Material／Lightingのframe固有receiptへ修正した。target／map／frame／content hash／完了serialの検査と、同frameのShadow重複排除・native barrierは維持する。

公開C#のShader／Pass／Resource／Historyを基礎にし、既存24 ColorPass／4 History／32 native Pass／IR 4,096 nodes／Graph 96 resources・48 passes／numeric 256MiB／owned保存512KiBの上限を維持した。個別セッションの元結果は、そのSource／Product条件の記録として保持する。

## 今回の確認状況

- Live／Console／CLI／Physics CostProbe／PipelineProbeのCoreCLR 5build成功、警告0・エラー0。[Build記録](../artifacts/session-integration-20261009/build/results.json)。
- Live completion待機25確認passed。[原本](../artifacts/session-integration-20261009/completion-wait-v1/report.json)。
- Reload準備26確認passed。[原本](../artifacts/session-integration-20261009/reload-preparation-v1/report.json)。
- Material Hash API29、固定sampler metadata API15、水面＋Catalog API95確認passed。Catalog実32,717bytes、既存32,768bytes上限内。[Hash](../artifacts/session-integration-20261009/render-material-hash-api-probe-v1.json)／[metadata](../artifacts/session-integration-20261009/immutable-sampler-metadata-api-v1.json)／[水面・Catalog](../artifacts/session-integration-20261009/water-api-probe-v1.json)。
- VFX CPU／Cook／GPU33確認passed。同じowner・Material IDのAdditive→Opaque→Additiveを追加確認し、元のAdditive HDR完全一致と回収を確認。[原本](../artifacts/session-integration-20261009/vfx-gpu-v1/report.json)。
- Shadow修正後のGPU1代表41確認passed。Surface／追加出力／Layerの独立PCF比較、owned cold、公開DrawGBuffer、投影値更新、拒否旧版保持と3 ownerの回収を確認。[原本](../artifacts/session-integration-20261009/material-shadow-v1/report.json)。
- 海SceneのGPU2／4 History／背景Reload20確認passed。FixedTime0で293 shared Present、1920×1080 producer→1440×810表示、通常画像転送0。無効C#の旧Revision・Capture保持→正常編集→同Sourceの強制Reloadを確認。背景準備中も旧Sceneが135／78frame進行し、3 producer計2,307／2,307、consumer49／49、NT27／27、ALC0で終了した。[確認](../artifacts/session-integration-20261009/coastal-reload-v2/summary.json)／[実行原本](../artifacts/session-integration-20261009/coastal-reload-v2/live/live.json)。初回のShadow完了記録上書きによる[失敗原本](../artifacts/session-integration-20261009/coastal-reload-v1/summary.json)も保持する。
- 最終Live ProductのVFX共有表示はGPU1／2 History／12 Present、通常画像転送0、producer191／191・consumer25／25・NT9／9・ALC0で終了した。[原本](../artifacts/session-integration-20261009/vfx-shared-v2/live.json)。33確認のVFX ProductはShadow修正前で、Material Hash修正は同じ。Shadow修正後の確認と混同しない。
- 取り込み計画831file、保存済みsource計2,392fileを照合し、予定外の変更0、protected skill3fileの適用、rootのHEAD／branch／index保持を確認。[source台帳](../artifacts/session-integration-20261009/source-final.json)。統合後の手修正は同台帳のpostApplyChangesへ記録した。[最終Source・Product・確認一覧](../artifacts/session-integration-20261009/completion.json)。

上記は今回の統合後の確認であり、元セッションのCPU／GPU検査件数や性能値とは分ける。今回の範囲は作業ツリーへの取り込みと代表確認で、Git commit／pushは行っていない。NativeAOT／SDK再生成／他Target、全旧回帰・数千Bodyの再計測、一般画質、安定60FPS／64Hzの認証は今回行っていない。

取り込み前の状態は[before.json](../artifacts/session-integration-20261009/before.json)、[source snapshot](../artifacts/session-integration-20261009/snapshot.json)、[backup](../artifacts/session-integration-20261009/backup/)へ保存した。私有Git、mergeログ、解消文書、適用計画と検証原本は[artifacts/session-integration-20261009](../artifacts/session-integration-20261009/)に保持する。他セッションの「このチャット」／checkout指示は当該セッション履歴であり、現在の作業場所はrepository rootとする。
