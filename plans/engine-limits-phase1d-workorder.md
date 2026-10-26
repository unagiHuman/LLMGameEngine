# 作業指示書：エンジン上限の見直し 第1段階 D（Live・Console・Catalog・SDK への反映）

2026-10-26 作成（Claude）。実行は Codex（reasoning effort high）。設計は [engine-limits-unity-parity.md](engine-limits-unity-parity.md) 7 章の D 行。前工程は第1段階 A・B（`plans/engine-limits-phase1ab-progress.md`）と C（`plans/engine-limits-phase1c-progress.md`）。どちらも engine へ merge 済み（C は直前に merge）。

## ブランチと作業場所

- merge 済みの最新 `engine` から短命ブランチ `codex/engine-limits-phase1d` を作る。作業場所は `artifacts/worktrees/engine-limits`（clean を確認してからブランチを切り替える）。
- サンドボックスのユーザーは `.git` を読めないため、git コマンドは権限を切り替えて `-c safe.directory=*` を付けて実行する。
- 終わりに短命ブランチへ commit する。engine への merge・push・SDK 公開はしない（結果を見てユーザーが判断する）。commit message は日本語、末尾に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。

## 実装する範囲（D）

目的：ゲーム側の制作者（人間と LLM）が、公開 SDK と Live／Console から、新方式（`DeviceBudget` と明示の予算）を使えるようにする。

1. **Live／Console**：
   - Live の Module／Pipeline の作者 C# から `DeviceBudget` の preset と、明示の byte 予算（入力予算・native 予算）を指定できるようにし、Live の候補交換・Reload・保存（DPV7／TPB3）へ接続する。C で「旧 Console 入口は予算が未接続」と診断されている箇所を接続する。
   - 予算超過・device limit 超過の診断を、Live の画面（I キーの診断など既存の表示）と CLI に、必要量と予算の値を含めて出す。
   - 予算を超えた候補は拒否し、旧 Scene／History／GPU 所有を保持する（既存の契約）。
2. **Catalog**（`RenderingAuthoringCatalog.cs`）：
   - 旧 preset の値（nodes4096／Native32／sampledResources8／images8／extended24／96／histories4／authorPasses16／24 など）が「旧 preset の値」であることを明記する。
   - `DeviceBudget` の項目（予算の種類、device limits の取得 API、診断）を追加する。
   - ColorPlanSchemaVersion（Catalog は 30、reader は 36）の食い違いを正す。
   - Catalog 全体のサイズ検査（32KiB の期待値、`catalog-version-bounded` で既存の失敗あり）は、許容値を緩めずに、内容の整理で収める。収まらない場合は原因と案を報告して止める。
3. **SDK**：
   - SDK generator／template に、`DeviceBudget` を使う最小の公開例（ゲーム側の C# だけで、既存 128 資源を超える構成、または 1MiB を超える Shader を予算で通す小さな例）を入れる。
   - 公開 const を使っているゲームのために、新しい capabilities／budget の取得 API を公開し、旧 const は互換として残す。
4. **Web／WebGPU**：今回は新方式に対応させない。WebGPU の経路で `DeviceBudget` を指定した場合は、具体的な診断で拒否する（Vulkan の値を流用しない）。
5. **既定値**：既定は旧 preset のまま変えない。既定を新方式へ切り替える案は、判断材料（影響、リスク）として進捗に書くだけにする。

## 確認（代表に絞る）

- 対象 project の Build（警告・エラー数）。NativeAOT・source generation に影響する変更をした場合は該当経路。
- Live：作者 C# で `DeviceBudget` を指定した小さな構成（128 資源超、または 1MiB 超の Shader）を Live で表示し、Reload（成功・予算超過での拒否と旧版保持）、保存と別 process での復元ができること。
- Console：旧入口の未接続診断が解消し、新方式の構成を開けること。旧 preset の構成も従来どおり開けること。
- SDK：Source なし・空 cache から SDK の公開例を生成・Build・実行できること（`eng/verify-*` の既存の SDK 経路を 1 つ）。
- Catalog：サイズ検査と schema の整合。
- 既存の非退行：第1段階 A・B・C の確認入口を CoreCLR で短く 1 回ずつ。
- 海の代表（可能なら）：129 資源で拒否された白波 v1 の構成（`artifacts/breaker-whitewater-texture-20261025/candidate-brk1`）を、Live から `DeviceBudget` 指定で開けること。画質の確認ではない。

## 成果物

- `plans/engine-limits-phase1d-progress.md`（日本語）：実装内容、公開 API と例、確認の結果、未確認事項、既定を切り替えるかの判断材料、merge の判断材料。
- `spec/render-device-budget-v1.md`（または v2）に Live／SDK／Catalog の節を追記する。
- AGENTS.md（短命ブランチ側）の該当要約を更新する。
- 最終報告（last-message）：branch、commit hash、変更の要約、確認の結果、未確認事項、merge の判断材料。
