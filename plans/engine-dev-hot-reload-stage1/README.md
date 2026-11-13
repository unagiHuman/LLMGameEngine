# DevelopmentDelta の CPU fixture

これは Reload Alpha を一般化する開発用部品の単独検証で、game-skeleton の統合検証ではない。先に `Engine.Reload.CoreClr` を固定 .NET 10.0.401、`-r win-x64 -p:EnableGameDevelopment=true -p:EnableSkeletonHotReload=true`、locked restore で Debug Build する。その worktree を `DevRoot` に渡し、この project を locked restore／Debug Build し、生成した `DeltaProbe.dll` を `DOTNET_MODIFIABLE_ASSEMBLIES=debug` で起動する。dotnet の first-run・証明書抑制環境変数を設定し、GPU／重い Build・一括検査の共有 lock と記録条件を守る。

compile error と型変更の分類、same-instance の method delta と連続更新、stale／別 owner の拒否、独立した20 ALC の回収を検査する。別 owner を用いた例外後の旧値保持と続行、候補の型・依存拒否、共有 contract、状態コピー、候補 ALC の回収も模擬値で確認する。fixture は Physics、実入力、window、renderer、実 Present、skeleton の Save／Load、NativeAOT や配布を実行しない。
