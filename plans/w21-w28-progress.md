# W21〜W28 Windows Reload Alphaの進捗

更新日: 2026-10-01。ユーザーの「W21〜W28まで進めてください」に従い、Windows x64で実装・試験中。W20保存Source `bae20ca`を基点に[試験前受入](../spec/w21-w28-windows-acceptance.md)・[100cycle fixture](../tests/reload/alpha-v1.json)・[Presentation oracle](../tests/reload/presentation-v1.json)を実装前に凍結した。限定HostのFieldId付きraw DTOを処理Moduleから分離する。旧course/W20 prefix checkpointとは別契約であり、一般World Snapshotとは呼ばない。

事前凍結コピー: `artifacts/windows-foundation/w28-preimplementation-20261001-095846-099/`。受入SHA `36a6a7f7a2155c0ccac3c4d995d4fb0beef6a255a8bc268407ab4f8a8ba69378`、CPU fixture SHA `78274f52234dac0930187c7079ebb514a6b8164e87187c96c5cc97ce6f207f11`、Presentation SHA `4f87a899407c97e178b9395515728c7a70cc2472c749641f0ece9bd6f803d09f`。

## 実装と検証

|週|対象|現在の状態|
|---|---|---|
|W21|Data transaction / Undo|新Hostでqueue→Tick境界candidate→全交換。数値/理由/旧新値/revision/拒否を保存。受入確認中|
|W22|Mesh / Texture / Shader|新GPU rendererと実Fence回収、種類別counter/native handle、失敗時保持。CPU build/validate成功、実GPU受入は確認中|
|W23|CoreCLR method|100実ApplyUpdateとcompile/shape分類の事前試験成功。正式runは未確定|
|W24|Code / State所有|Hostのraw DTOとstateless固定ABI処理に分離。所有/停止点の監査中|
|W25|collectible ALC|通常回収/外部delegate保持失敗を実測、実Runnerへの復元を統合中|
|W26|FieldId / Schema移行|rename/add/remove/reset/失敗の候補領域検証。Moduleとの一括受入を確認中|
|W27|CoreCLR / NativeAOT再起動|2つのcompile-time処理版を実build/publish、100別process/Snapshot/input/branchの検証を統合中|
|W28|G4連続更新|各Runtime CPU100cycle、GPU各資源100交換、固定失敗25/50/75、latency/resource/全State監査を統合中|

## 事前試験の記録

- `w28-shaders-20261001-100543-840`: 固定Slangで新旧11種を独立2回compile、全22 SPIR-V bytes一致。invalid sourceは実compiler failure/no output。
- `w28-lane-a-20261001-101451-935`: CoreCLR100methodの機能215検査成功、final position raw `1503238553600`。ALC負対照の実時間2012.69msは凍結最大2000msを超えたため、このrunを最終受入としない。新実装は保守的なGC試行上限と既定2000msの早い方で停止する。
- `w28-assets-gpu-preflight-20261001-101835-324`: root harnessの入力パス誤りでGPU構築前に拒否。失敗report保持。
- `w28-assets-gpu-preflight-20261001-101914-942`: 全100行のhashは正しかったが、implementationのState size上限16kが100branchの19,298bytesに不足してGPU構築前に拒否。旧契約や凍結基準は変えず、新Host契約に沿うUTF8 65,536bytes上限へ修正。
- `w28-assets-build-20261001-102109-824`: 最新CPU build警告0/error0、CPU validate8検査成功。GPUは未実行。

失敗runと旧W20/frozen証拠は保持する。再現用の空き容量確保は過去fresh cloneのSDK/NuGet cacheのNTFS圧縮のみで、実体bytesとSource/証拠は維持した。操作logは `w28-cache-compression-20261001-101141-770/`。

## 判定と残作業

正式な`eng/verify.ps1 -Gpu`、保存Sourceのfresh clone、同Sourceのhosted CPU CI、独立Source/State/全PNG/保存物監査はこれから実行する。これらの結果を得るまでW28のWindows受入を完了扱いしない。

Data200ms/Asset2000ms/対応Code5000ms/再起動15000msのp95目標は維持する。NativeAOTの100再起動は事前buildした2版を交互に使用し、100回のBuildと称さない。一般ECS Layout/World Snapshot、任意C#編集、watcher/可視操作、他Targetは未認証。W20のlog負荷≤5%とG2の実LLM/token/人間時間は未達/未測定を引き継ぐ。W29以降は今回の実行範囲に含めない。
