# 開発中の C#／Shader 差し替え

## 2026-11-14：区切り3の追加確認と残課題

候補 process を非表示で準備する間は旧画面を描画し、Save・Load・入力 queue 移送・最初の Present の後に旧 process を退役する。常駐 MSBuild、read-lock／receipt を維持する restore 再利用、Vulkan pipeline cache、同一 process の window サイズ・present mode・描画解像度を接続した。物理 state、旧／候補への入力、compile／Load 失敗時の旧版保持、前面 focus、指定画像 hash を代表確認。一般の異常終了時に OS が保持する全入力の復旧は未検証。

生成 host の入力変換・集約・edge 構築を限定領域から段2交換し、純 managed で対応 asset の NuGet package は SDK 固定 feed またはゲーム同梱 archive から検証済み closure を段2追加する。既存 NativeAOT lock がある場合も旧 version／hash と locked restore を検証して更新する。最終隔離 SDK `isolated-sdk-stage3-final-r1` の新規ゲームで既定画像、段1・2・3、物理 state と package 追加、通常 CoreCLR／NativeAOT 製品、開発部品非混入、別 session 再起動時の NativeAOT lock 不変を確認。native／RID固有・build／analyzer asset、package 削除や共有依存の異版は未対応。

固定 Tick 0・HUD 編集・GPU lock の最終5回は保存→Present後 receipt 13.274／12.744／13.021／12.911／12.926秒、旧最終→新最初 Present 0.309／0.277／0.269／0.276／0.310秒。区切り1の旧段3 14.773／14.668／14.484／14.459／14.841秒と先行系列は報告に併記。画面停止0.5秒は全回以内、全体5〜8秒は全回未達。候補の host trace では CoreCLR DLL 読込み後の runtime／Main JIT 等と開発 owner 準備が長く、QuickJitForLoops 試行は短縮しなかったため不採用。

任意の `Program.cs`／`GameShell.cs` の非 device 部分は全体を移していない。入力 map の readonly 所有・held／edge 移送と、固定 host 内 state／Save の安定契約・取消不能な CLR 更新の扱いが未整備で、指定領域外は厳密な一致検査で拒否する。全 device・長時間・画質は未受理。詳細、各時刻・CPU／上位 process／lock、失敗原本は共通 root の `artifacts/engine-dev-hot-reload/stage3/report.md`。engine への merge・push・SDK 公開なし。以下の各節は記録時点の状態。
## 2026-11-14：区切り3の並行準備と計測

段3候補を旧画面の描画中に非表示で準備し、状態・入力を移してから切り替える。常駐 MSBuild、lock／receipt を維持する session 限定 restore 再利用、Vulkan pipeline cache と、window サイズ・present mode・描画解像度の同一 process 変更を追加した。実ゲームで物理 state と旧・候補への4回の入力、compile／Load 失敗時の旧版保持、前面 focus、既定画像 hash 一致を確認。描画解像度の候補試描画・採用・旧資源回収と範囲外拒否も隔離 SDK の新規ゲームで確認した。通常 Release／NativeAOT 製品への開発部品追加はしない。

固定 Tick 0・既定 scene・HUD 編集・GPU lock で段3を明示した5回の保存→Present後 receipt は 14.496／14.308／14.086／13.990／13.839 秒、旧最終→新最初の Present は0.375／0.264／0.249／0.280／0.295秒。旧段3の14.773／14.668／14.484／14.459／14.841秒と同じ表に原値を保持し、先行の別5回も残した。停止0.5秒以内だが全体5〜8秒は未達。候補 process 開始後の runtime／JIT と開発 owner の初期化が主な残時間であり、warm host の entry assembly／command line の意味の差を解決できず採用していない。

`Program.cs`／`GameShell.cs` の非 device 部分と managed NuGet package の追加は、固定 host／build 入力の一致検査により依然拒否され、段2化できていない。固定 feed 内の package と非 device コメントを使った負例でも拒否を確認した。検査を維持した契約分離・依存 closure／ALC 解決が必要。全異常時の OS 入力復旧、全 device・長時間・画質は未検証。詳細と原本は共通 root の `artifacts/engine-dev-hot-reload/stage3/report.md`。engine への merge・push・SDK 公開なし。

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
