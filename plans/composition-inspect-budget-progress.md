# Composition Inspect 予算化（2026-10-31）

実装・主要確認。基点 `origin/engine` `4395764fb8cae9159f3e19e70c135aa862b5ae6f`。統合・push・SDK公開の結果は共通 root の `artifacts/composition-inspect-budget-publication.md` を参照。

DeviceBudget の Inspect 予算は既定 1 MiB、明示 1 byte〜16 MiB。旧 preset は 65,536 byte。全文 schema と字下げ／compact の順序を維持し、上限超過に実際・上限・出所を付ける。要約・Pass／Resource 個別の C#／PipelineProbe 入口は [契約](../spec/render-target-composition-v1.md)。Live の通常・背景候補は GPU 作成前に Inspect を検査する。

## 受け手の調査

| 経路 | 調査結果 |
| --- | --- |
| Live delta | `LiveDeltaPlanStructure.Composition` は文字列として保持。独立の文字数上限は見つからず、生成時に Inspect 予算を適用。 |
| Live Reload | 同期・背景の両候補で先に検査。予算超過は候補拒否。Session request 65,536 byte と Shader component inspector 2 MiB は別の文書であり全文を含まない。 |
| Color Plan 保存 | 全文 Inspect でなく宣言を保存。既存 1 MiB 上限は維持し `COLOR_PLAN_JSON_SIZE` に byte と出所を付けた。 |
| DPV／CLI | DPV7 は呼出側が archive 読込予算を明示。旧 DPV の 512 KiB、DPV7 の保存・展開・file・作業枠は独立して維持。CLI は Color Plan または明示読込予算付き DPV7 を受け付ける。 |
| Console の reply／receipt | Inspect は renderer observation に入り得る。親 4 MiB と 65,536 byte の予約を維持し、超過は `DEV_PIPELINE_REPLY_BUDGET`。checkpoint／wire の枠も変更しない。Inspect 予算はこれらの親予算を保証しない。 |

## 今回の確認

- Windows CoreCLR の PipelineProbe／Live Build は警告・エラー 0。
- 境界 fixture は 311,885 byte の全文・要約・Pass／Resource 詳細、保存復元と 65,536 byte の明示予算超過診断、16 MiB 超の宣言拒否を確認。旧件数内の同一作者宣言は DeviceBudget で 85,950 byte として受理し、旧 preset は compact 66,060 byte を `TARGET_INSPECT_BOUNDS` で拒否。Identity は既存仕様どおり resource profile を含むため異なる。
- Live は 167,551 byte／207 Pass で成功 Reload、65,536 byte 指定の候補拒否、旧 revision・画素、History frame と終了時資源回収を確認。候補は GPU 作成前に拒否され、実際は 109,787 byte。失敗した fixture の初回 run は保存。
- 旧 Standard／Light の Inspect JSON は基点と各 byte 一致。Target Composition と Compute Reuse の代表 PNG も基点と同 byte。実行時は gpu.lock を保持し、報告された GPU 資源を回収。
- CoreCLR：第1段階 A・B、C、D（API 83／Live 12）、第2段階 a 46／b 58 条件は成功。C の今回の入口は CPU のみ。

共通 root の `artifacts/composition-inspect-*` にログ・各 run を保存。NativeAOT、他 Target、上記以外の全回帰、性能認証は未確認。統合後確認・SDK公開は専用報告に記録する。
