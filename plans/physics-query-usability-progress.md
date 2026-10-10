# Queryの使いやすさ

2026-10-07の依頼で[公開C#・使用例](../spec/physics-query-usability-v1.md)を追加した。W43／A11のQuery制作入口を対象にし、既存v7の幾何・保存・数値profileを維持する。

## 実装

World.Queries、immutable Sphere／Box／Capsule／FromBody形状、Fix64距離／fraction、All／Try最近傍／Any／Check／SpanへのWriteを追加。Solid／IncludingTriggers／ExcludingのFilter工場を用意する。全Queryを完了してから選択またはbufferへのprefixを書き、容量不足はTotalCount／WrittenCount／Overflowへ明示する。内部配列割当は残り、NonAllocやearly-exit性能を約束しない。

EntityPhysicsQueriesは7種類の所有Sessionと実Sceneを持つSample／生成SDK9から現在physics／ECS pairへ直接照会する。UUID／完全handle／Collider ID／観測Tickを結果へ付け、Sourceの完全寿命を検査する。保持facadeはController・Gameの候補採用後も現在ownerへ追従し、Query用Save／Load fork、pendingの適用・消費、Query履歴保存を追加しない。旧固定presentation mirrorを実ECSとして扱わず、IsSameLifetimeと古いhitの幾何有効性を区別する。Inspectへ契約・単位・collector・形状・制限を公開し、SampleとSDK templateを同期した。

## 確認

- Windows CoreCLR numeric／Session／Game 54項目passed、PID15484。解析Ray距離／法線／Fractionと同距離ID tie、normalized方向、empty、mutual Layer／Mask・Trigger・Source／disabled pair、bufferのprefix／全count／overflow／tail／失敗保持、旧Query結果とWorld bytes一致、insideゼロ長Rayを確認。
- Sphere／回転Box／Capsule半中心線、FromBodyのID／mass／motion／response独立・Compound child保持、入力拒否、限定Castの旧近接帯／最近傍／有無／buffer保持、有限Mesh triangleとPlaneを確認。既存v7判定を再実装せず同じ結果を得る。
- UUID／完全handle／Body・Plane・Mesh対応、stale／raw Source拒否、pending削除の未適用、Step後current owner、Collider IDとUUID再利用時の旧token拒否、保存再開一致、8種類の制作profileの保持facade追従・fullsave不変、Inspect、旧固定mirror拒否、busy中late失敗の旧Game保持を確認。
- 生成source SDK9の独立consumer 6項目passed、PID64756。SampleのPHYCGM28 exact復元、typed ray owner、pending input／Save保持、Execute後latest owner、stale source拒否、Inspectを確認。専用consumer sourceを短い証拠へ残す。
- Sample／Session／Physics・生成器／生成SDK／consumerの対象CoreCLR Buildは警告0・エラー0。初回は検証fixtureが公開read-only IsKinematicへ代入してBuild失敗したため、公開CreateKinematicBody factoryを使うfixtureへ修正。製品判定・閾値は変えていない。依存更新なし、private cached restore、NuGet Auditはofflineで実行せず、依存lockを変更していない。
対象のCPU結果と生成SDK確認は今回の新しい `artifacts/query-usability` へ保存する。必要な経路が通過した時点で停止し、描画を変えていないためGPU確認、NativeAOT全repeat、全旧matrix、CIや正式出荷受入は追加しない。

再現入口は `eng/verify-physics-query-usability.ps1 -ProgramPath <built Samples.PhysicsController.dll> -OutputDirectory <new>`。生成SDKには同じ公開C# APIを使う短いprivate CPU consumerを用意し、Sample保存のexact復元・current owner・pending input保持・stale source拒否・Inspectを確認する。

今回の私有Build／生成SDK／dotnet home／重複ログを550files・103,011,278bytes（98.24MiB）削除した。短い証拠6files・45,825bytesとsummaryだけ保持し、共有.tools／NuGet供給と過去の証拠は保持した。証拠はartifacts/query-usability/evidence、簡易記録はsummary.json。

最終のSample／SDK template Source13pairとREADMEはbytes一致、PowerShell helperのParser errors=0、diff checkも通過。対象確認後の変更は文書・改行と証拠整理だけで、追加Build／同じ検証のrepeatは行っていない。

## 後続

任意長／回転Cast、NonAlloc collector・早期打切り、大規模性能、専用Query操作UI／CLI、旧numeric mirrorを超える実ECS接続、他Runtime／Targetの認証は別工程。既存Solver／CCDの一般品質や出荷段階の全受入を、この便利API追加で完了とはしない。
