# 既定 skeleton の Reload：区切り 1 中間報告

2026-11-12。**区切り 1 は未完了。** `codex/skeleton-reload` を `origin/engine` の `9cdd7c6` から作成した。切替前の `codex/release-verify-speed` に未 commit の変更はなかった。SDK は公開済み `20261112-032343-9cdd7c6` を使用した。

今回の本体変更は、`dev-game.ps1` に `GAME_DEV_SKELETON_UNSUPPORTED` を追加したことだけである。通常の skeleton と `-Physics` の両方に、Reload／状態引継ぎ host が未対応であることと Build・再起動の方法を明示する。入口文書も現状に合わせた。既定 skeleton の Shader／Material／Scene Reload、C# の高速な反映は**実装していない**。既定 skeleton で dev を先に勧める文書にも変更していない。画面への反映 15 秒以下も未達・未測定である。

## 確認

- 公開 SDK の新規 skeleton と `-Physics` の各々で `eng/verify-game-skeleton.ps1` を実行し、生成、CoreCLR Build、保存／復元、不正な保存候補の拒否、実 GPU 12 Present、offscreen capture が成功。双方とも renderer 90/90、presenter 21/21、NT handle 9/9 を回収した。これは Reload の失敗試験ではない。
- 通常 skeleton の既定 offscreen PPM の SHA-256 は `0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a` で、指定基準に一致した。Reload 後との画像比較は未実施。
- 変更後の source 版 `dev-game.ps1` を生成済み通常／Physics ゲームに与え、両方が具体的な診断を返し session を作らないことを確認。browser-surface の host 不在診断が変わらないことも確認した。`diagnostics.log` に結果を保存した。
- 別に、基点の公開 SDK で生成した browser-surface の実 host に Shader 編集を与え、`mode=reload`、`applied=true`、旧世代 `retired=1` を確認した。これは変更後の SDK を export した試験ではなく、既存経路の基準確認である。
- 生成ゲームの `--self-test` は成功。Release／NativeAOT／ZIP の入口や既存の stale／iteration 拒否は変更していない。今回 NativeAOT と配布は実行していない。

## 単回の計測

下表の CPU は OS 全体のサンプル最小〜最大（%）。lock の「他」は他 process の所有、「自」はこの計測の所有、「無」は不存在。別 Build／replay は process の command line を間欠サンプルして観測したもの。観測なしは不在の証明ではなく、replay の process が残っていてもその瞬間の処理内容までは断定しない。Build の重なりには今回の別計測も含む。詳細の UTC、サンプル、判定と内訳は `timing-summary.json`、`timing-segments.json`、各 `*-load.jsonl`、生ログを参照。全値が単回であり、単独負荷時との速度差とは解釈できない。

| 測定 | 秒 | CPU % | lock | 別 Build 観測 | B-1 replay 観測 |
| --- | ---: | --- | --- | --- | --- |
| skeleton 生成 | 4.159 | 15.95–30.06 | 他 | 有 | 有 |
| skeleton 基準全体（2 構成） | 64.894 | 5.93–35.72 | 自 | 有 | 有 |
| skeleton 通常 Build | 19.606 | 9.63–43.68 | 他→無 | 有 | 有 |
| skeleton CPU self-test | 0.143 | 21.96 | 無 | 観測なし | 有 |
| browser 生成 | 4.073 | 12.47–29.57 | 他 | 観測なし | 有 |
| コンパイラ分離 | 14.840 | 7.32–25.11 | 他 | 観測なし | 有 |
| compiler server 1 回目 | 14.790 | 11.06–32.90 | 他 | 有 | 有 |
| compiler server 2 回目 | 9.599 | 16.92–36.82 | 他 | 有 | 有 |
| browser 初期 Build と Shader Reload 全体 | 46.820 | 6.11–48.29 | 自 | 有 | 有 |

コンパイラ比較は生成 skeleton の C# にコメントを 1 行ずつ追加し、同じ既存 obj と復元結果を用いて直接 `dotnet build --no-restore` した。前者は `UseSharedCompilation=false -nr:false`、後二者は `true -nr:true`。各回 `SDK_BINARY_FULL_VERIFICATION` を実施し成功したが、生成物には product receipt がなく、配布用ではない。これはコメント編集から Build 完了までの実験であり、ロジック変更から画面までの測定ではない。server の温まり、別 Build、CPU 負荷が異なるため効果の確定には反復比較が要る。

## 設計上の未解決と次の作業

1. skeleton は `GameRules.Describe` が Simulation 状態から任意の Forward Scene を作り、既定の cooked material package を使う。browser-surface の deferred host／candidate をそのまま移すと描画と状態の契約が変わる。Forward の旧 fragment Reload は既定の cooked material package には使えない。既定画像とゲーム所有の Scene を保つ候補準備・描画成功後の交換と安全な退役を設計・実装する。
2. `GameShell.Save/Load` は Tick、Rules.State、previous／pending Input、Physics を含み、候補の検証後に採用するが、任意の変更後 C# 間で状態の意味が互換とまでは保証しない。再起動／assembly 交換を使うなら、引継ぐ状態、捨てる GPU History、schema／意味の互換性、不互換時の明示診断を先に決め、旧 host を維持したまま候補の Build・復元・描画を検証する。
3. Cook wrapper の全省略は未実装。`SurfaceRecipe.cs`／`SceneDemo.cs` の hash だけでは authoring 実行時の外部入力や SDK／ツール等の依存を網羅できない。入力閉包が証明できる狭い場合だけ内容 hash と受理済み生成物の hash を照合し、その他は Cook する。既存の時刻・サイズ receipt だけを内容同一性の証拠にしない。
4. SDK session 内の全量検査 1 回化は未実装。既存 `invoke-verified-sdk.ps1` の read lock と nonce 付き receipt は検討材料だが、`build-game.ps1` は現在独自に full verification を行う。session 全体でロックを保持し、追加・削除や lock 取得失敗に安全に対処することを検証する必要がある。
5. compiler server／増分 Build は上の単回実験のみ。現行の分離設定から製品・dev の設定を変更していない。Hot swap は未実装で、必要な状態契約・失敗時保持も未検証。

未実施：既定 skeleton の Shader／Material／Scene／C# 各 2 回の変更→画面計測、不正 compile／Material／Shader からの旧世代保持と復帰、約 20 回の Reload と資源安定、Reload 後と通常 Build の固定 tick 画像比較。これらを成功扱いにはできない。新 SDK の export、engine への merge、push、公開は行っていない。
