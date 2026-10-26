# 作業指示書：エンジン上限の見直し 第1段階 A・B（GPU 能力と予算／固定の制作枠を予算へ）

2026-10-25 作成（Claude）。実行は Codex（reasoning effort high）。設計は [engine-limits-unity-parity.md](engine-limits-unity-parity.md) の 7 章「段階案」第1段階 A・B。ユーザー指示：「第1段階の A（GPU 能力と予算）と B（Graph・Pass・History・Buffer・Native・nodes の固定枠を予算へ）を実装する作業指示書を書いて進めて。」

## ブランチと作業場所

- エンジンの変更は `engine` ブランチへ集約する運用。`engine`（現在 `1292d4c`）から短命ブランチ `codex/engine-limits-phase1ab` を作り、**新しい worktree** `artifacts/worktrees/engine-limits` で作業する。
- 既存の `artifacts/worktrees/engine`（別セッションの未追跡ファイルあり）と、repository root（`codex/tidal-foam-texture`）は変更しない。
- 作業の終わりに、短命ブランチへ commit する（1〜数 commit）。**`engine` への merge、push、SDK の公開はしない**（結果を見てユーザーが判断する）。
- commit message は日本語。末尾に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>` を入れる。

## 実装する範囲

### A：GPU の能力と予算

設計書 3 章「現行 device 検査との差」と 7 章の A 行に従う。

- 選択した device の実際の limits を取得して公開する能力表を作る：stage 別の descriptor 上限（`maxPerStageDescriptor*`、`maxDescriptorSet*`、`maxPerStageResources`、`maxBoundDescriptorSets`）、uniform／storage buffer の range、push constant、画像の最大寸法、workgroup、memory heap の size と budget（`VK_EXT_memory_budget` が使える場合）。
- 実機の事実（取得値）、実装経路の対応、対象 Target のオフライン宣言を区別する。宣言で実機の値を上書きしない。
- メモリ予算：アプリが明示する byte 予算を基本とする。既定値は、互換の preset（現行 64MiB）と、実メモリに応じて保守的に決める自動 preset の 2 つを用意する。自動 preset の割合は、代表シーンでの確認前に確定しない（暫定値とその理由を記録する）。旧 owner と新候補の重複、in-flight、upload を含めて見積もる。予算を超えた候補は拒否し、旧 owner を保持する。
- `InspectResourceBudget` などで、論理 payload、実際の native 確保、host staging、候補の重複を別の項目として表示する。予算の重複加算をしない。

### B：固定の制作枠を予算へ移す

設計書 4.1 と 7 章の B 行に従う。

- Graph の資源 128／Pass 64、作者の Pass／Buffer 32、History 6（共通作者 4）、combined 64、Shader の Native 32／nodes 4096 を、**件数の固定枠から外す**。件数は Inspect と警告に表示する目安にし、受理は A のメモリ予算・入力予算・device limit で判定する。
- Shader ごとの資源 8 は、最終 ABI（自動で追加される binding を含む）の stage 別 descriptor 数を、実 device の limit で判定する方式にする。
- 旧 preset（Standard／Extended など）の挙動は互換として残す：旧 preset を明示した場合は、これまでどおりの件数で拒否する。新しい preset（例：`DeviceBudget`）で新方式を使う。既定をどちらにするかは、影響を調べたうえで提案し、今回は**既定を変えない**（新 preset の明示で使う）。
- 設計書 5.1 の依存を必ず直す：
  - `V/ComputeReuseGpu.cs` の 32bit 再利用 mask（index 0 と 32 が衝突する）。可変長の bitset か、skip 状態全体の比較に置き換える。
  - `V/RenderPipeline.cs` の `stackalloc`（大きな Graph で stack が尽きる）。件数が多いときは pool などへ切り替え、サイズの積算は checked にする。
  - Graph compiler の計算量（`FirstOrDefault` の繰り返しなど）。今回は件数が数百程度で問題にならないことを確認し、必要なら隣接表などに整理する。
  - descriptor pool の量の積算と uint への cast を検査する。
- JSON・schema：件数の上限を JSON の読み込みでも検査している箇所を、新 preset では予算で判定するようにする。旧 schema の読み込み・意味・hash は維持する。新しい規模の宣言は新しい schema／capability として明記し、旧版の decoder では明示的に拒否されるようにする。
- 構造の安全（所有者、資源の寿命、read-before-write、循環、型・色空間、finite、ID と世代、byte 長・hash・schema）は維持する。

### 今回はしないこと（C 以降）

- Shader 容量 1MiB、DPV／TPB の保存容量、cache の上限（第1段階 C）。
- Live／SDK／Catalog への反映、SDK の公開（第1段階 D）。Catalog の文書が新しい値と矛盾する箇所は、一覧にして報告するだけでよい。
- Material／Scene の規模（第2段階）。

## 確認（代表に絞る）

- 対象 project の Build（警告・エラー数）。NativeAOT に直接影響する変更（source generation など）をした場合だけ、該当の NativeAOT 経路を確認する。
- 境界の fixture（CPU で可能なものは CPU、GPU が必要なものは最小の GPU 実行）：
  - 新 preset で、資源 129、Pass 65、作者 Pass／Buffer 33、History 7、Native 33、nodes 4097 の Graph／Shader が受理され、実際に GPU で実行できること（最小の構成でよい）。
  - 旧 preset では、これまでどおり同じ件数で拒否されること。
  - 再利用 mask：33 件以上で、異なる skip の組み合わせが別のものとして扱われること。
  - メモリ予算：予算を超えた候補が拒否され、旧 owner と History が保持され、GPU 資源が回収されること。
  - device limit：Intel（GPU0）と RTX（GPU1）で取得値が設計書 3 章の表と一致すること。stage 別 descriptor の判定が、実 device の値を使っていること（offline 宣言で実値を偽装しても、実 device の検査が効くこと）。
- 既存の代表シーンの非退行：既存の Sample（例：`eng/verify-render-target-composition.ps1` など、設計書 5.4 の表から関係するもの 2〜3 個）を旧 preset のまま実行し、結果（画像・数値）が変わらないこと。全旧 suite は不要。
- 海の代表：`codex/tidal-foam-texture` の Tidal Cove（白波 v1 で 129 資源になり拒否された構成。`plans/breaker-whitewater-texture-progress.md` の brk1 相当）を、新 preset で受理できるかを、可能なら確認する。engine worktree に該当の Source がない場合は、artifacts の候補コピーを使う。難しければ未確認として記録する。

## 成果物

- `plans/engine-limits-phase1ab-progress.md`（日本語）：実装した内容（API、preset、変更した file）、互換の扱い、確認の結果、未確認事項、第1段階 C・D への申し送り、`engine` への merge の判断に必要な情報（変更の規模、リスク）。
- 公開 API の契約の文書：`spec/render-device-budget-v1.md`（日本語）。
- AGENTS.md（短命ブランチ側）の先頭に 3〜5 行の要約。
- 最終報告（last-message）：worktree と branch、commit hash、変更の要約、確認の結果、未確認事項、merge の判断材料。
