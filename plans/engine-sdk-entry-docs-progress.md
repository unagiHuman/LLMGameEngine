# SDK の入口と作例一覧

## 区切り1

QUICKSTART から試行、GPU2、標準部品・作例、診断検索へ辿れるようにする。`docs/examples-by-purpose.md` に配布される各作例の用途・型・画質上の制約と、既存の影、トーン、文字、Shader 式、水面の対応範囲を示す。連続して動く方向光の影は既成の自動更新を持たず、新しい候補と整合確認が必要。

現行公開 SDK の `getting-started.md` は既存検査の byte 上限を超えていた。視覚部品と試行／配布の詳細を別ページへ移し、元の見出しと移動先へのリンクを残す。検査値や検索の契約は変更しない。指定コマンド・SDK 出力・文書検査の結果と未確認は共通 root の `artifacts/engine-sdk-entry-docs/stage1/report.md` を参照。engine への merge・push・SDK 公開はこの区切りでは行わない。

## 区切り1b

変更前の公開 SDK でも文書容量超過と、独立した旧 SDK 比較の `UiCanvas` 署名不一致を再現。前回の候補 SDK での formal 準備失敗は、追加1回では再現せず、子 process は終了0・stderr空。変更前も同じ固定 .NET を指定した準備は終了0。前回失敗の内部原因は未確定。比較条件・180秒制限・検査本体は変更せず、比較契約の検討案と各 run の条件・失敗原本を共通 root の `artifacts/engine-sdk-entry-docs/stage1b/report.md` に記録。engine への merge・push・SDK 公開は行わない。

## 区切り1c

診断索引を35から68コードに拡張し、水・開発host・Cook・GPU2・配布等の優先診断に原因と対処を追加。機械的候補5,112中の未登録5,047は到達性未確定であり、残件として保持。template の範囲、描画性能と配布 checklist を案内し、文書の診断検索例を実 SDK で検査。隔離 SDK の検索・代表実行は成功した一方、既存検査の旧 SDK 比較と formal 準備は失敗し、失敗原本を維持。条件・範囲・実行結果は共通 root の `artifacts/engine-sdk-entry-docs/stage1c/report.md` を参照。engine への merge・push・SDK 公開は行わない。

R4 で最終検証高速化との統合に伴い、明示 cache 予算と SDK 検査共有の説明を入口の詳細頁にまとめ、2つの診断を索引に追加。統合・公開結果は共通 root の `artifacts/engine-round2-integration/R4/report.md` を参照。
