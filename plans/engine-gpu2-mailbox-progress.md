# GPU2・Mailbox と表示更新に合わせた frame 上限

基点 `19ce7771c36493aa972990b541c6d0ec693d9e09`。window の monitor を Win32 で取得し、更新頻度に合わせて入力および GPU frame slot を待つ前に waitable timer で待つ部品を追加した。高精度 timer が使えない場合は通常 timer、更新頻度が読めない場合は診断を出して 60 Hz を使う。monitor が変わると再取得し、1 frame を超える遅れでは期限を今に合わせ直す。busy-wait は使わない。

新規 skeleton に `--present fifo|mailbox|immediate` と `--fps-cap display|off|数値` を追加し、`--gpu1`／`--gpu2` も受け付ける。指定した未対応 mode は診断付きで拒否し、実際の mode を起動記録と統計へ出す。SDK 例、説明、API／診断の探索入口を追加した。既存ゲームは変更していない。

GPU2／Mailbox／display を既定にはしない。VRDemo 不在の tidal-cove 3組で、基点 GPU1／FIFO の p95 28.70〜30.63 ms に対して候補は42.13〜42.59 msとなり、既定化条件を満たさなかった。入力受付から present-wait 完了の平均は候補33.83〜33.95 ms、基点48.01〜48.32 msで、p95 frame は双方3。template と開発 session は GPU1／FIFO・上限 off の既定を維持する。

実行の条件・各 run・画像・資源・SDK 公開の証拠は共通 root の `artifacts/engine-gpu2-mailbox/report.md` を参照。present-wait 完了は実際の input-to-photon ではない。全 frame 60 FPS、全 monitor 構成、実機での Mailbox 非対応は受理していない。

CoreCLR／NativeAOT smoke、HUD 4条件・camera 40 frame、潮・skeleton の既定画像 hash、resize・最小化・monitor 移動・OUT_OF_DATE注入、旧状態保持・drain・資源回収、開発 session の同一PID更新と失敗保持、`eng/verify-game-skeleton.ps1` を確認。既存 NativeAOT 補助スクリプトの別の不具合と失敗原本は専用報告に記録。
