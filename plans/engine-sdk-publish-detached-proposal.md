# detached worktreeからのSDK公開（実装済み）

2026-10-26。rootで提示された提案を `eng/publish-engine-sdk.ps1` に実装した。[公開契約](../spec/engine-sdk-publication-v1.md)と[確認報告](engine-infra-lock-publish-progress.md)を参照する。

- `git fetch origin engine` 後の `HEAD = origin/engine` を条件にdetached公開を許可する。不一致でもworktreeを自動更新しない。
- `engine` 以外の名前付きブランチと、detachedでの `-AllowUnpushed` を拒否する。
- Build前後の追跡変更・lock検査と、コピー先の `--verify-binary-sdk` を維持する。
- 公開記録の `branch` は `engine`、`commit` は実HEAD、`builtIn` は実Build先。公開worktreeは残す。
- 公開制御の確認は一時storeを使い、本番 `current.json` を変更しない。
