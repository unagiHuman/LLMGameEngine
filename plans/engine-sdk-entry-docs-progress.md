# SDK の入口と作例一覧

## 区切り1

QUICKSTART から試行、GPU2、標準部品・作例、診断検索へ辿れるようにする。`docs/examples-by-purpose.md` に配布される各作例の用途・型・画質上の制約と、既存の影、トーン、文字、Shader 式、水面の対応範囲を示す。連続して動く方向光の影は既成の自動更新を持たず、新しい候補と整合確認が必要。

現行公開 SDK の `getting-started.md` は既存検査の byte 上限を超えていた。視覚部品と試行／配布の詳細を別ページへ移し、元の見出しと移動先へのリンクを残す。検査値や検索の契約は変更しない。指定コマンド・SDK 出力・文書検査の結果と未確認は共通 root の `artifacts/engine-sdk-entry-docs/stage1/report.md` を参照。engine への merge・push・SDK 公開はこの区切りでは行わない。
