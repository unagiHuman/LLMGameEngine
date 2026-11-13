# 標準の配布前検証：区切り1の調査

基点は `origin/engine` `1788f3f`、作業は `codex/release-verify-standard`。`cmp-B-1` の source と scripts は読み取りだけ。

| B-1 の確認 | 標準化の範囲 | ゲーム固有に残すこと |
|---|---|---|
| 21ファイルの一覧・hash | 全製品の相対 path・内容と hash の照合 | 作者が指定した個別の必須素材の意味 |
| 10視点の撮影・出力寸法 | 宣言した起動引数と撮影結果の存在・形式 | 視点の妥当性、撮影時刻・引数の個別意味、見た目の合否 |
| stats 30秒、平均・p95 | 実測と結果の形式・失敗の検出 | 性能目標と、長期安定60 FPSの受理 |
| fatal・Vulkan・device lost・Shader error | log の失敗分類 | ゲームの意味的な警告、許可の妥当性 |
| 出力の保存・実行終了 | process／renderer の明示資源回収証拠がある host の検査 | 独自 host の内部 owner・資源の回収証拠を出す接続 |
| ZIP の全 file・hash・展開後撮影 | 全 file の照合、宣言された代表視点の再撮影と比較 | 6視点／水面通過・UI の意味の個別検査 |
| 20,886 frame の波・乾燥・泡・光・横断 audit | 置き換えない | B 固有の値・閾値・意味を全て維持 |
| UI 9項目と引数の負例 | 指定可能な入力 script の実行 | ボタン・状態遷移・数値の検査と対応する期待値 |

現行 `verify-game.ps1` は release Shader guard の前後で full adapter を呼び、`package-game.ps1` は receipt の kind／boolean／status／絶対製品 path を検査したうえで、full adapter の再実行、製品の Shader guard、package adapter、ZIP の Shader guard を行う。既存の adapter 経路は維持する。NativeAOT 製品は同じ source から作っても別 bytes になり得るため、検証前・後・ZIP 作成後で完全な製品 identity を再照合する必要がある。

既定 skeleton は `--capture` と実機 window の解放検査を持つが、所要秒数の frame 統計を提供しない。B の `--stats` は平均・p95 を出すが、custom host の `finally` は presenter と renderer を `Dispose` するだけで、個別 owner の live・allocation・handle の結果を machine-readable に報告しない。宣言と wrapper だけで未報告の資源回収を成功と判定しない。製品 hash のみで画像品質・ゲーム進行・長期 FPS を認証しない。

今回の標準経路では、明示的に有効化した process 終了時の証拠で `ForwardRenderer` と `ForwardWindowPresenter` の生成・解放、handle、device idle と device 破棄を検査する。証拠がない場合も失敗する。これは当該 process の対象 owner の証拠であり、別 process や第三者の全資源の証明ではない。B の C# を変更せず、この engine 側の証拠を使用する。
