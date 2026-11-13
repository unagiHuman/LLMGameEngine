# 開発中の C#／Shader 差し替え：区切り1途中

## 2026-11-14：区切り3の計測と途中経過

区切り1は主要経路確認済みとして受入済み。段3短縮は作業中。新規ゲーム3回の旧最終 Present→新最初の Present は 7.78／8.00／8.46 秒で、候補 process 起動から managed 入口まで約5.0〜5.7秒。開発用 pipeline cache の保存・再読込と既定画像一致、同一 process の window resize と範囲外拒否を確認した。旧生成 host の正確な組合せを保持し、異世代混在や編集済みは拒否する。隔離 SDK は計測・cache の commit `0d48cd7` で出力し新規ゲームを確認、resize commit `0c8c88a` はその SDK に含まない。

常駐 MSBuild、restore の安全な省略、旧画面を維持した候補準備と process 間の入力引継ぎ、指定された最終5回の測定は未完了。現行の同一 process presenter は別 process の HWND を拒否し、共有 presenter の接続交換も producer PID の一致を要求する。これらを緩めず process 所有・入力・失敗時保持を満たす境界が必要。条件・原値・失敗原本は共通 root の `artifacts/engine-dev-hot-reload/stage3/report.md`。engine への merge・push・SDK 公開なし。

独立 fixture では、可視旧 process の実行中に別 process の非表示 window・renderer・presenter を準備できた（候補準備 1.03 秒）。旧 Present の観測は5→100だが準備後の0.5秒も含み、準備中だけの増加は未分離。小さな試験プログラムの値であり、実ゲームの切替・入力・失敗時保持・性能受入ではない。

`codex/dev-hot-reload` で三段の設計と、Reload Alpha の方法を用いた開発用 method delta の準備・適用部品を検討した。単独 CPU fixture で実 delta・compile error・構造変更・warning の拒否／fallback、5回の連続更新、20個の独立 ALC の回収を確認した。既定 skeleton への接続ではない。既存 skeleton の process 交換は5回測定し、条件と値は共通 root の `artifacts/engine-dev-hot-reload/stage1/report.md` に残す。

**当時の未完了。** `dev-game.ps1` と skeleton への接続、同一 process の候補交換と安全な状態／入力の移送、失敗時保持、実 Present の段1・2測定、実 GPU／メモリの20回検証、隔離 SDK・NativeAOT 製品の確認は未実施。shader の compile／交換部品は並行する別系統が担当し、この作業では変更していない。engine への merge・push・SDK 公開なし。

## 2026-11-14 続行

公開 SDK 生成ゲームへ作業中 template を反映して `dev-game.ps1` から起動し、既定 rules の HUD 文字列は段1 delta、単純な `StateData` の型・field は段2 ALC 交換を実 Present まで確認した。入力 queue 後の5回は段1 120.87〜282.32 ms、段2 204.02〜350.54 ms。旧段3は 14.46〜14.84秒で、時刻取得方法と CPU 条件に差がある。先行測定も保持した。物理ありの Tick・`Value=37`・physics hash と、交換中に注入した2回の押下／解放の順序、compile・型・Load・候補描画の失敗時保持を実ゲームで確認した。共有違反による最初の host 終了も原本を保持し、要求・応答を再試行する修正を確認した。

同一 process の対応は厳しい安全範囲に限る。入力 bool を条件にした単純な数値 `Step` は段1で扱え、実ゲームで2回の入力により state が37→39になった。任意の呼出しを含む `Step`、一般 method・signature・追加 source は段3であり、一般 C# の hot reload を完成扱いにしない。既定画像 hash と CoreCLR Release の開発部品不在は確認したが、GPU History の内容、修正済み隔離 SDK から標準生成した実ゲームで既定画像一致、段1・2を各5回測定した（段1 179.54〜253.87 ms、段2 194.40〜259.03 ms）。SDK の物理付き生成ゲームでも状態・注入入力・compile／Load／描画準備失敗の旧版保持を、別の既定ゲームで型不一致注入を確認した。同じ隔離 SDK の別ゲームで NativeAOT 製品の self-test と開発部品・Roslyn の代表的な非混入を確認した。20回交換では候補を含む40個の ALC は追加 GC 後に全回収され、GPU 資源79個・81,990,560 bytesは一定だった。直後の最初の GC では1個が残り、managed／private memory の増加も記録しているため長期安定性の証明ではない。作業は `codex/dev-hot-reload`、詳細・全測定・失敗原本は共通 root の `artifacts/engine-dev-hot-reload/stage1/report.md`。engine への merge・push・SDK 公開なし。

## 2026-11-14：一般 logic・復元・メモリ調査

`codex/dev-hot-reload` で method body の呼出し、内部 method／signature、state field、class→struct、新 source／type の代表を同一 process で確認。段2は候補 Load と frame 準備まで旧 shell を保ち、段1は適用直前の checkpoint と最後の成功 source から別 ALC に復元する。適用直後と初回 Present 後の managed 例外で復元を確認。file・network などの外部副作用は戻さず JSON に明示する。物理・注入入力の確認は r2 SDK、最終 r3 SDK の標準生成は実測・20交換・例・NativeAOT を確認した。

最終 r3 SDK の保存→Present は段1 83.7878〜235.5203 ms、段2 86.0253〜169.6593 ms、各5回。先行 r2 SDK と旧 r4・段3の値は置き換えず共通 root の `artifacts/engine-dev-hot-reload/stage1/report.md` に併記。最終 SDK の20回は最後 ALC 0/20、GPU 79資源／81,990,560 bytes一定、managed は2回目16,403,488・20回目16,403,048 bytesで途中上下した。初回 GC は1個残り、次回以降0。長期安定を証明しない。弱参照を数える `ConcurrentQueue` 列挙による segment 増加を heap root で特定し、64件上限を保つ lock 付き queue に変更。固定 tree と weak tree の再利用を併用した。

**区切り1は未達。** lambda の連続 delta は発行後に CLR アクセス違反で process が終了したため、lambda／method group／local function／await／yield を含む body は段2へ送る。Roslyn が発行できる全 body の段1対応と CLR 終了からの同一 process 復元は未達。host の必須入口、既存 unsafe 制限、通常製品の `GameRules.StateData` 型名も境界として残る。GPU History の内容・他 Target・長期安定も未検証。旧失敗と全測定・CPU／process／lock は同報告に保持。engine への merge、push、SDK 公開なし。
