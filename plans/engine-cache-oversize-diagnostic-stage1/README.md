# 区切り1の Cook fixture

`Fixture.csproj` は隔離 SDK の `EngineSdk` と、B-1 の許可されたコピーから CoreCLR で Build した `CoastalAssembly` を MSBuild property で受け取る。実行時の引数は SDK root、新しい出力 directory、`synthetic`／`direct`／`real` の mode。GPU 排他を保持し、全 dotnet process に作業指示の環境変数を設定する。

1,177,884 byte の旧 R4 模擬 file を通常の authoring 結果へ注入して warning の4項目・既存の process 単位の重複抑止を検査する。direct と実 Cook はそれぞれ独立 process で行う。実 Cook は B の変更していない DeviceBudget composition を使用し、自動選択の予算と区別するため明示の compatibility 1 MiB で超過を試す。別 cache・明示 2 MiB で Cook し、メモリを明示解放した2回目の validated disk hit を確かめる。模擬 file の注入と実際に compiler が作る製品を区別する。実行条件・測定値・未確認は共通 root の `artifacts/engine-cache-oversize-diagnostic/stage1/report.md` を参照する。
