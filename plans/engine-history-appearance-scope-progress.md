# History appearance 初期化の範囲

2026-11-01。通常 Uniform の変更が共有 History 全体を初期化し、無関係な数値状態まで消える問題に対し、既定 Shared の契約を保持し、作者が History ごとに `PreserveAppearance` を選べるようにした。原因の pass／Uniform・material・light・shadow を Inspect とログに表示し、同じ原因が30 frame継続した場合に対応方法を警告する。選択時は schema 37、既定は従来形式。WebGPU は選択を明示拒否する。

CoreCLR Release build は警告・エラー0。実 GPU の最小再現47件、Temporal 50件、雲33件、泡・FFT 159件、非同期ガード22件、対象構成35件、非同期API 5件を確認。既定 Plan 3点と代表画像3点は基点と同 byte。既知の4失敗と統合・SDK・海の結果は共通 root の `artifacts/engine-history-scope/report.md` を参照。WebGPUの実ブラウザ、NativeAOT、性能と正式受入は未確認。
