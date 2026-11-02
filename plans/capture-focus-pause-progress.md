# 固定step撮影とフォーカス（2026-11-02）

`ENGINE_SHOWCASE_CONTINUE_UNFOCUSED=1` はフォーカス喪失による自動pauseだけを抑止する明示指定。既定の自動pause、Space／Sessionの手動pause、フォーカス喪失時の入力解除は維持する。Live reportに指定値、フォーカス喪失回数、pauseにより時計を進めなかったframe数を記録する。固定step撮影はpause frameが0であることを検査する。

CoreCLR buildは警告・エラー0。focus policyのCPU確認、Session UI43・比較23・Session generation44・completion25・report11・camera41条件が成功。実GPUの予備撮影ではフォーカス喪失通知1回、pause 0 frame、旧SDKのBreaker 170/170 frameとbyte一致。代表GPU stage中央値は調査基点39.169ms／変更版39.673ms（各170 frame、同じ候補・camera、前者はfocus制御とtraceを含むため厳密な性能認証ではない）。既知のsampling／History／Temporal／VFXの4失敗は同じ基点 `2b1a9f1` と失敗名・診断が一致（元の例外stackのworktree pathは異なる）。詳細・原本は `artifacts/engine-render-thread-race/report.md`。

以前の不一致はウィンドウのフォーカス喪失によるpauseで説明でき、48 frame目からの差と140 frame目の画像も再現した。描画threadの競合は再現していないが、存在しないことを証明したわけではない。統合後の5回・production5比較、SDK公開と砂候補の採用は個別報告を参照。
