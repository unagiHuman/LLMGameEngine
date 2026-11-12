# 既定 skeleton のプロセス交換：区切り 1b

2026-11-12。`codex/skeleton-reload`／`artifacts/worktrees/engine-iteration` の `914566d` から実装し、実装と検証スクリプトを `3f8b112` にコミットした。engine への merge、push、公開 SDK の更新は行っていない。

## 実装

既定 `game-skeleton` の `dev-game.ps1` は、C# 編集を Debug CoreCLR の増分 Build にかけ、成功時に旧 process を一時停止して `GameShell.Save` を取得する。候補 process で `Load`、最初の同期 Present、固定 tick 用の offscreen capture を確認してから候補を再開し、旧 process を終了・回収する。Build／Load／描画が失敗した場合は候補を処分し、旧 process を再開する。候補準備中に source が変化した場合も旧側を残し `GAME_DEV_INPUT_CHANGED` を返す。終了コードが異常な退役と session 終了は診断する。assembly の hot swap は使っていない。

引継ぎは `GameShell.Save` に含まれる Tick、Rules.State、previous／pending Input、Physics に限定する。GPU History、temporal、Present 状態は捨てる。既存 Save の検査は byte 形式の互換を検証するが、同じ byte の意味の互換は保証しない。Load 拒否時は理由付き `GAME_DEV_STATE_INCOMPATIBLE` と明示 `reset` 操作を示し、初期状態への暗黙の切替はしない。交換の一時停止中に到着した入力は queue しない。GPU 結果を Simulation に戻さない。

固定 SDK Shader だけを使う skeleton はゲーム所有 Cook を行わない。Shader／Material authoring や外部 render plan の検出時は `GAME_DEV_AUTHORING_UNSUPPORTED` で browser-surface を案内する。検出は保守的な source-token 判定で、コメントや無関係な識別子も拒否し得る。標準 `Program.cs`／`GameShell.cs`（Physics toggle を除く）や Build 設定を変更した場合は、ファイル名付き `GAME_DEV_REBUILD_REQUIRED` で明示 Build／再起動を求める。

session 開始時は既存 `invoke-verified-sdk.ps1` の payload read lock と全量 hash 検査を使い、後続 Build は nonce と receipt を照合する。lock を確保できない場合や inventory が変わった場合は全量検査へ戻る。単独の開発 Build も全量検査する。開発製品は release receipt を作らない。Release／NativeAOT の Build 設定、Shader iteration の拒否、既存の予算と baseline は変更していない。開発 host の起動引数は Debug に限定した。

新規ゲームの README／AGENTS、SDK QUICKSTART と目的別入口に開発方法と状態の契約を記載した。

## 主要確認

- 公開 SDK `20261112-032343-9cdd7c6` を基に、変更した scripts／template を内容 hash 付き manifest に反映した隔離 fixture を作成した。fixture は未公開・合成物であり、正式 export の代替として扱わない。GPU 使用・fixture の作成時はいずれも共通 lock を所有した。
- 新規 skeleton の C# を 2 回編集し、Step と HUD の両方を変更。2 回とも画面 capture が前の画像と異なり、候補の初回 Present と旧 process の正常終了後に結果が返った。新 Build の StateData 初期値を 99 に変更しても、旧状態の値 1 と tick 0 が移った。
- 同じ固定 tick の既定画像は通常 Release Build、交換前、交換後で SHA-256 `0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a` に一致した。比較 capture は画面用 1920×1080 renderer とは別の 256×256 offscreen renderer を使い、終了後の live／割当 0 を検査した。
- compile 失敗、Save の未知 field による Load 拒否、初回描画での例外を各々発生させ、旧 process の生存と次の正常変更への復帰を確認。明示 reset も成功。模擬 host の CPU 試験では候補起動中の入力変更と最終 process 異常終了も拒否した。
- 実 GPU で 20 回連続交換。各候補の renderer は live **79**・割当 **81,990,560 byte** で一定。旧 process は毎回終了コード 0、検査した退役ログ 28 件は renderer 90/90、presenter 21/21、NT handle 9/9。最終 host の正常終了も確認した。
- `-Physics` 版で tick 10 の Save／Load を伴う交換が成功し、前後画像は同一 SHA-256 `2ef2298f8563b9b72e8d90f8acc0b7975c46919f65046fd3dda08aa67f3c6a28`。旧 renderer／presenter／handle も回収。通常 Release の既定／Physics 各々でも `eng/verify-game-skeleton.ps1` が生成・Build・CPU 保存復元／拒否・実 GPU 12 Present・capture に成功した。
- 既存 browser-surface の Shader 変更は `mode=reload`、`applied=true`、旧世代 `retired=1`。SDK session の read lock と receipt 一致、SDK に新規 file が現れた際の `SDK_BINARY_FILE_INVENTORY` 拒否と旧 process 保持・復帰を確認。Shader／Material 入力の明示拒否と生成 AGENTS の manifest hash も確認。
- 開発製品の receipt 不在と、Release Build 後に source を変えた場合はいずれも `GAME_RUN_PRODUCT_STALE` で起動前に拒否。browser の ShaderIteration 必須と NativeAOT における iteration 拒否、Debug／Release の host 引数の境界も確認した。NativeAOT 製品そのものの再 Build は未実施。
- 正式な `eng/engine.ps1 sdk build` を GPU lock 下で private 出力へ実行し成功。SDK manifest の source revision は `3f8b1121aec2f7f51d0aba8deaf49c409baf447a`、manifest SHA-256 は `90dc0d5184ee879835462ec84d3f905d3e26d2a4f6a1325331a00d4585e91431`。`dev-skeleton.ps1` の同梱と hash を確認。その SDK から作った新規ゲームで開発 Build・CPU 保存復元と、表示の変わる C# 編集 2 回の実 GPU 交換が成功した。各旧 process は終了コード 0。公開 SDK には書いていない。

## 計測

各変更は単回。正式 export の SDK での 2 回は **C# ファイル書込み開始から**、候補の Present・capture・旧 process 退役後の応答までを測り、画面反映までの上界を含む。隔離 fixture の 2 回は書込み直後の update 指示から測った。15 秒の目安には各回とも到達し、理想の 10 秒には到達していない。CPU は OS 全体のサンプル最小〜最大（%）。GPU lock の「自」は当該計測の所有、「他」は他 process の所有。表の「別 Build」「B-1 関連」「integration」は該当 process の command line のサンプルで観測したかを示す。「なし」は観測されなかったことを表し、不在の証明ではない。B-1 関連は実行以外の関連コマンドを含み、GPU の同時使用を意味しない。

| 計測 | 秒 | CPU % | lock | 別 Build | B-1 関連 | integration |
| --- | ---: | --- | --- | --- | --- | --- |
| 正式 export SDK：C# 書込み 1 → 応答 | 11.699 | 30.72–48.73 | 自 | **観測あり** | 観測なし | **観測あり** |
| 正式 export SDK：C# 書込み 2 → 応答 | 11.959 | 26.56–41.03 | 自 | **観測あり** | 観測なし | **観測あり** |
| 隔離 fixture：C# 変更 1 → 応答 | 13.527 | 22.41–35.08 | 自 | 観測なし | 観測なし | 観測なし |
| 隔離 fixture：C# 変更 2 → 応答 | 12.877 | 9.21–26.43 | 自 | 観測なし | 観測なし | 観測なし |
| 失敗・復帰・20 回交換を含む全体 | 419.222 | 9.21–49.42 | 自 | 観測なし | 観測あり | 観測なし |
| Physics 生成後の起動・交換 | 36.565 | 9.82–33.62 | 自 | 観測なし | 観測あり | 観測なし |
| browser 初期 Build＋Shader Reload | 48.001 | 8.55–39.49 | 自 | 観測なし | 観測なし | 観測なし |
| Release の既定・Physics 基準全体 | 60.443 | 12.90–33.06 | 自 | 観測なし | 観測なし | 観測なし |
| 単独の開発 Build、全量 SDK 検査 | 10.560 | 20.54–35.40 | 他 | 観測なし | 観測あり | 観測なし |
| session 中の開発 Build、receipt 照合 | 4.969 | 19.09–36.63 | 他 | 観測なし | 観測あり | 観測なし |
| 開発製品・変更済み source の起動拒否 | 2.118 | 16.23–32.47 | 自 | 観測なし | 観測なし | 観測なし |
| private SDK export | 732.560 | 0.00–100.00 | 自 | 観測あり | 観測なし | 観測あり |
| private SDK からゲーム生成 | 6.922 | 89.23–98.57 | 他 | 観測あり | 観測なし | 観測あり |

Build の内訳、連続交換の各回を含む全 120 件の計測・CPU・lock・並行 process 判定は `timing-summary.json`、内訳は `timing-segments.json`、サンプルと原本は各 `*-load.jsonl`／`*.log`。120 件すべてに CPU と lock のサンプルがあり、13 件に別 Build の重なりを観測として記録した。サンプリング間隔より短い重なりは見逃し得る。初期の手動 compile が出力した 11.06 秒と、最初の SDK session 初期化が出力した lock 0.186 秒・検査 4.060 秒には CPU／lock／並行 Build のサンプルがなく、これらの条件は**未記録**。速度比較には使わず、その後は計装して再測定した。

検出器の初期集計には、この session 自身の Codex 起動引数（ユーザー指示を含む）と、B-1 の最終メッセージ待ちだけの observer が混入した。該当 process を除外し、実 Build の process または Build script の `-File` 入口を使って全件再集計した。先に他 worktree の process も観測されたと伝えた説明は誤りだった。

## 残り・境界

Shader／Material の skeleton 上の authoring Reload、assembly hot swap、B 独自 host は区切り 1b の対象外。NativeAOT 配布、ZIP、長期性能・全環境は今回の実機受入範囲ではない。計測値は単回のローカル条件であり、常時 15 秒以下や画質全体を保証しない。
