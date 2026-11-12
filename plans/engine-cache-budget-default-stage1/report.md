# Shader cache 既定 file 上限：区切り1

2026-11-12。`codex/build-failure-hints` の `2e8356f` から `codex/cache-budget-default` を作成し、実装 `0cd3003` を検証した。作業前の `codex/skeleton-reload` worktree は未コミット変更なし。engine への merge、push、SDK 公開は行っていない。

## 変更

明示の C# cache 予算も flow の `-ShaderCacheFileBytes` もない場合、各製品の読込み・書込み時に `ShaderProductLimits.For` と同じ製品予算を使い、33,554,432 byte と entry 上限で制限する。旧形式は 1,048,576 byte。cooker は複数の予算を持つ製品を同時に扱うため、構築時ではなく製品単位で選ぶ。明示 C# 予算は flow 予算より優先し、どちらも既定より優先する。公開 API の追加はない。`ShaderCookCacheBudget.Compatibility`、メモリ／disk の総量・件数、既存の容量超過動作と通知は変更していない。

既存の cache 領域と総量を共有し、read 時にも要求された製品の file 上限を検査する。cache manifest の長さ・全ファイル hash、製品の IR・生成 source・ABI・要求一致も維持する。予算の違う製品を無検証で流用しない。SDK の fast-edit 文書と `AUTHORING_PERSISTENT_CACHE_FILE_LIMIT` の診断索引を更新した。

## 確認

- CPU 小例：旧形式 1,048,576、DeviceBudget 2,097,152、および指定製品予算 1,200,000 を確認。明示 C# 予算 1,048,576 が優先し、不正な予算は `AUTHORING_CACHE_BUDGET_POLICY` で拒否。1,177,884 byte の合成ファイルを既定の製品上限で保存・読戻しし、より小さい上限と改ざん hash の各読込みを拒否した。上限超過の通知は process ごとに1回。
- 33,554,433 byte の合成ファイルは 33,554,432 byte の cache 上限で保存を見送り、通知を1回だけ出した。ただし現行 `ShaderGraphBuilder` の有効な `InputBudgetBytes` は最大 2,097,152 byte で、32 MiB 超の有効な製品を通常 API から作れない。そのため、32 MiB 超の**実製品の Cook 成功**は未確認。合成 cache 操作を Cook 成功とは扱わない。
- B-1 は元の 17 C# ファイルを専用 `games/rp-b1-cache` に写し、元との hash 一致を確認後、コピーだけに cache 統計表示を追加した。作業用 SDK へ bind し、初回・無変更2回目・C# FOV 0.95→0.951・明示 `-ShaderCacheFileBytes 2097152` を各新規出力で確認。初回は 14 miss／14 write、無変更と C# 変更後は各14 persistent hit・compiler 起動0・上限超過0。`post.comp.spv` は 1,177,884 byte、SHA-256 `648c05c1b26bdac3b344b5c02b3ec212757b11bee05822ce0be48d9bfa001972` で既定 cache に実在。4回の製品 SHA-256 はすべて `358cc131fe1c40b59e64da787e57b9aa03beff62f555ca37347b3229361d2b85`。
- B のゲーム計測値：初回 Cook 46.328秒、無変更2回目 4.194秒、C# 変更後 4.221秒、明示2 MiB の新規 cache 初回 44.099秒。対応する CPU、lock、並行 Build の観測は下表の親 run と同じ。各1回で統計的な速度保証ではない。Build はそれぞれ 13.985／3.484／4.192／2.341秒。
- tidal-cove 16 frame は指定 SHA-256 `d66bb2fad2d688008248d3f673b8d79d7db9184abb561bd257377b4a26dec053`、終了状態 closed、cleanup failure なし。新規 skeleton の 256×256 offscreen 画像は `0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a`。両方とも基準と一致。
- `eng/verify-build-failure-hints.ps1` の candidate CPU 検証、および作業用 SDK の `eng/verify-build-failure-hints-frontend.ps1` が成功。後者は compiler エラーの保持、候補案、修正後の正常 Build を確認。SDK `find-api.ps1 -Code AUTHORING_PERSISTENT_CACHE_FILE_LIMIT` も新しい案内を返した。
- `eng/verify-engine-limits-phase1c.ps1 -Runtime CoreCLR` は 1c 29 条件・1ab 42 条件が成功。`-Gpu` は指定しておらず、これを全 GPU 受入や全資源回収の確認としない。Shader Cook を含むため共有 GPU lock 下で実行した。
- 作業用 SDK の sourceRevision は `0cd3003fb91557cbb6f3e706c88744c882611b4d`、manifest SHA-256 は `e773074a2e267b7f5ed4eacbf43f2ce9e5ec8e2093f3eb168ec138823054a290`。公開 SDK ではない。

## 実行条件と時間

GPU を開く処理・Shader Cook・SDK export は共通 `gpu.lock` を保持し、他者の lock は30秒ごとに待ち削除しなかった。dotnet の全 process に `DOTNET_NOLOGO=1`、`DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`、`DOTNET_GENERATE_ASPNET_CERTIFICATE=false` を設定。git と git を呼ぶ SDK export は昇格し `-c safe.directory=*` を使用。Windows・証明書・電源設定は変更していない。

時間は GPU lock 取得後の子処理全体を約3秒周期で監視した値で、終了検出のずれを含む。CPU は総負荷の開始直前と実行中の標本範囲。別 Build は対象 worktree の Build／publish／compiler 実行を標本で観測した場合に限る。未観測は重複がなかった証明ではない。各結果・待機 owner・標本は本報告と同じ directory の `*-result.json` とログにある。

| run | 秒 | CPU 開始／中 % | GPU lock | 別 Build | lock 待ち秒 |
|---|---:|---|---|---|---:|
| SDK export | 668.56 | 8.0／11.5–97.9 | 自分が保持 | 未観測 | 330.1 |
| B 初回 | 68.48 | 12.2／11.2–33.0 | 自分が保持 | 未観測 | 780.5 |
| B 無変更2回目 | 16.94 | 4.8／12.1–26.9 | 自分が保持 | 未観測 | 0.0 |
| B C# 変更後 | 16.96 | 10.1／20.2–33.7 | 自分が保持 | 未観測 | 90.1 |
| B 明示2 MiB | 54.70 | 11.7／15.9–29.8 | 自分が保持 | 未観測 | 0.0 |
| tidal | 64.36 | 20.2／16.3–39.8 | 自分が保持 | 未観測 | 0.0 |
| skeleton | 27.29 | 10.6／17.0–25.0 | 自分が保持 | 未観測 | 0.0 |
| 予算検証 | 81.26 | 15.5／12.6–97.9 | 自分が保持 | 未観測 | 0.0 |

SDK export と B 初回の元 `otherBuildObserved=true` は、旧 detector が worktree path 中の `publish` に反応し、常駐 `VBCSCompiler` を Build と誤分類したもの。記録された process command を再判定した訂正 JSON を保存し、後続 run の detector も修正した。標本から外れた短い Build は分からない。

GPU を使わない事前 Build でも時間と条件を保持する。初回 Vulkan Build は 46.30秒、CPU 開始値は権限不足で欠測、途中31%、lock は統合側、別 Build は不明。海 host の最初の Build は未 restore で0.36秒失敗（CPU 開始20／終了15%、lock 統合側）、次の runtime 未指定 locked restore は拒否された。win-x64 の locked restore 後の Build は24.24秒成功（CPU 開始49／終了5%、lock 統合側、別 Build 不明）。CPU fixture の最初の Build は fixture の反射警告で2.31秒失敗（開始96%、終了欠測、lock 統合側）、fixture 限定の注釈を追加後に0.84秒成功（開始9／終了9%）、32 MiB 合成検証の Build は0.87秒（開始10／終了17%）、無効予算追加後は0.89秒（開始17／終了21%、自分の SDK export と同時、lock 自分）。各中間 CPU 値は未採取。SDK frontend の期待された失敗 Build は4.14秒、修正後 Build は13.29秒、検証全体の CPU 開始71／終了0%、lock は統合側、別 Build の重複は標本不足で不明。初回欠測を補った値として扱わない。

## 範囲

Stage 1 の実装と主要経路を確認した。NativeAOT ゲーム、全 target、長期性能、自然な画質と全 frame 60 FPS は今回の受入範囲ではない。32 MiB 超の有効な製品の Cook 確認は、将来製品入力予算が拡張された時の残件。
