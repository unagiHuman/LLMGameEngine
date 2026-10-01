# ADR 0007: 限定Host StateでWindows Reload Alphaを進める

2026-10-01。W21〜W28ユーザー依頼の範囲で採用する。既存course/W20 prefix checkpoint/Frame契約を保持し、新しい限定Gameplay Hostを追加する。HostのFieldId付きraw DTOと処理Moduleを分離し、CoreCLRは実method delta/collectible ALC、NativeAOTは実rebuild/restartで扱う。一般ECS Layout/Snapshot、任意C#変更、可視操作体験、他Targetは後続認証が必要。

基準は[W21〜W28事前受入](../spec/w21-w28-windows-acceptance.md)と実装前に保存した[100cycle fixture](../tests/reload/alpha-v1.json)。壊れたcandidateで稼働State/資源を保持し、code branchとepochを記録する。GPU資源回収は実Fenceに基づき、型別allocation計測の範囲を限定する。性能目標を結果に合わせて緩めない。
