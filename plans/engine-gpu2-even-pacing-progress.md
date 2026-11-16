# GPU2 の frame 間隔調査

2026-11-16、基点 `00b3fa529865d1a89ca77c0490b8a892a12866fa` から調査。Live と別 process consumer の経路では、GPU fence 完了後も consumer 応答を含む Live の既存2件上限が次の frame を待たせる。基点の代表 run では producer fence 観測から render-thread 受付解放まで平均0.180 ms、consumer 応答読取までは17.763 ms。QueuePresent 自体が表示周期で止まるだけという仮説や、実際に Mailbox・3画像で計測された固まりを FIFO への暗黙代替だけで説明する仮説は支持されない。同一 process の代表 B／skeleton と軽い開発 session では同様の恒常的な固まりを観測しなかった。

Live の `--present`／`--fps-cap` を consumer に伝えて実際の swapchain と照合し、不一致を診断する。NativeAOT 補助スクリプトの .NET 版は XML の要素から正確に取得し、元の厳密な版検査を維持する。

GPU と共有画像を分けた事前コピー試作は既存の draw＋未完了 presentation 上限2を維持した場合、consumer 応答と次の受付の依存が残った。30秒の3組で GPU2／Mailbox／display は2 run が p95 37.48／38.42 ms、異常間隔97.93／95.78%となり、対応 GPU1 基点の26.33／29.92 msを超えた。上限を3にした試作は指示に不適合で、唯一の120秒 run もその試作だったため合格証拠にしない。frame 間隔の根本修正は未達であり、既定は GPU1／FIFO／off を維持する。

上限2試作の既存 render-thread GPU 検査47項目は成功したが、これは速度や応答依存の未解決を覆さない。NativeAOT の厳密な版検査、CoreCLR／NativeAOT、画像、旧状態保持、資源回収の代表確認を実施。各条件・失敗原本・試作・統合公開の結果は共通 root の `artifacts/engine-gpu2-even-pacing/report.md` を参照。未採用の実験 branch と未追跡ファイルは保持する。
