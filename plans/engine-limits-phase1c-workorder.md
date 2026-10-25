# 作業指示書：エンジン上限の見直し 第1段階 C（Shader 容量・保存・cache の上限を予算へ）

2026-10-26 作成（Claude）。実行は Codex（reasoning effort high）。設計は [engine-limits-unity-parity.md](engine-limits-unity-parity.md) の 5.3 章と 7 章の C 行。前工程は第1段階 A・B（`plans/engine-limits-phase1ab-progress.md`、`spec/render-device-budget-v1.md`。engine へ merge 済み）。ユーザー指示：「マージした後で、次の作業を進めて」。

## ブランチと作業場所

- merge 済みの `engine` から短命ブランチ `codex/engine-limits-phase1c` を作る。作業場所は既存の worktree `artifacts/worktrees/engine-limits`（clean であることを確認してから、新しいブランチへ切り替える）。
- 終わりに短命ブランチへ commit する。engine への merge・push・SDK 公開は今回はしない（結果を見てユーザーが判断する）。commit message は日本語、末尾に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。

## 実装する範囲（C）

設計書 7 章の C 行に従う。対象は `V/SpirvAsset.cs`、`PostShaderPackage.cs`、`MaterialShaderPackage.cs`、`RenderGBufferPackage.cs`、`RenderGBufferLightingPackage.cs`、各 `Development*Closure`、`StaticProbePipelineAsset.cs`、`ShaderCookPersistentCache.cs`、`ShaderDevelopmentCooker.cs`、`PipelineSpirvPacking.cs`、CLI の読込入口など。

- **Shader の生成物 1 file 1MiB**（SPIR-V／IR／生成 Source など）：`DeviceBudget` を明示した場合は、固定の 1MiB ではなく、A で作った入力予算（明示 byte 予算）で判定する。旧 preset ではこれまでどおり 1MiB で拒否する。`PipelineSpirvPacking` の pack／unpack 時の追加確保も予算に含める。
- **保存（DPV／TPB）の容量**：保存 512KiB／展開 8MiB、closure の slot 24／8 などの連鎖する上限を、新しい envelope（新しい magic／version、または明示した予算つきの形式）で扱えるようにする。
  - 旧ファイル（DPV1〜6、TPB1／2、SPB、SPV）は、新版でこれまでどおり読めること。意味と hash を維持する。
  - 新しい形式は、旧版の reader で確実に（具体的な診断で）拒否されること。旧 writer を暗黙に拡張しない。
  - 割当の前に、乗算 overflow、stream の残量、展開後の総 byte、path、enum、hash を検査する。圧縮爆弾、途中で切れたファイル、余分な byte を拒否する。
- **cache**：Shader Cook の永続 cache と driver の pipeline cache の key に、予算の profile／ABI／compiler を含める。大きな製品の cache の扱い（容量の上限、退役）を予算化する。
- **Development checkpoint／wire**：新しい大きな closure を入れたときの、親の保存（base64／JSON の膨張）を見積もり、親の上限だけを無条件に増やさない。必要なら明示した予算で扱う。
- 第1段階 A・B で入れた `DeviceBudget` の preset と schema の考え方に揃える。既定は変えない（新方式は明示 opt-in）。

## 確認（代表に絞る）

- 対象 project の Build（警告・エラー数）。NativeAOT に直接影響する変更をした場合は、該当の NativeAOT 経路を確認する。
- 境界の fixture：
  - 1MiB を超える有効な Shader 製品（例：roller v3 の Geometry0 相当、または合成した 1.2MiB 程度の Shader）が、新方式で Cook・保存・再読込・GPU 実行まで通ること。旧 preset では拒否されること。
  - 25 番目以降の Shader、展開 8MiB 超の closure が、新形式で保存・別 process で復元できること。
  - 旧 DPV／TPB ファイル（既存の fixture や過去の保存物）が新版で読め、結果が一致すること。
  - 新形式を旧版の reader で読むと、具体的な診断で拒否されること。
  - 圧縮爆弾、途中で切れたファイル、余分な byte、length の破損を拒否すること。
  - 予算超過で旧 owner が保持され、GPU 資源が回収されること。
- 既存の代表の非退行：第1段階 A・B の `eng/verify-engine-limits-phase1ab.ps1`（CoreCLR、短く）と、保存に関係する既存の代表確認を 1〜2 個（例：`eng/verify-development-color-pipeline.ps1` など、設計書 5.4 の表から）。全旧 suite は不要。
- 可能なら、roller v3 の候補（`artifacts/breaker-roller-20261025/` の最終候補。Shader 1,037,420 byte）を新方式で Cook し、1MiB に余裕がなくても通ることを確認する（画質の確認ではない）。

## 成果物

- `plans/engine-limits-phase1c-progress.md`（日本語）：実装内容、新しい保存形式の契約、互換の扱い、確認の結果、未確認事項、第1段階 D への申し送り、merge の判断材料。
- `spec/render-device-budget-v1.md` に保存・cache の節を追記する（または v2 として別ファイル）。
- AGENTS.md（短命ブランチ側）の先頭の要約を更新する。
- 最終報告（last-message）：branch、commit hash、変更の要約、確認の結果、未確認事項、merge の判断材料。
