# LLM 向け API・診断の発見性：区切り1

2026-11-13。未コミット変更のない `codex/cache-budget-default` から、`origin/engine` `c0946044e95d4a37866fd2fba604102cd099ddb3` を基点に `codex/api-discovery` を作成。実装 commit `a47a283` を隔離 SDK に export し、後に棚卸しの JavaScript 対象と検証スクリプトを補った。engine への merge、push、SDK 公開は行っていない。

## 診断棚卸しと索引

[codes.json](codes.json) は診断候補ごとに source path・行、分類理由、登録状態を持つ。C# の例外／診断 constructor の固定第1引数、明示 severity の target-typed 診断、近傍に例外返却宣言がある target-typed 例外、SDK PowerShell の直接 throw／出力、JavaScript の `Error` 等の固定先頭コードを収集した。SDK script／template と、SDK 内 DLL・tool に含まれる project の候補は作者が遭遇しうるものとして保守的に扱い、SDK に存在する JS と byte が一致する source も含めた。その他の source project はこの SDK の配布対象にない理由を記し内部に分類。複数箇所にある場合は作者候補を優先する。DLL 名は生成 SDK の全 `Engine.*.dll` と照合し、32件の JS source 対応は全 SHA-256 で照合した。

| 固定文字列の分類 | 索引登録済み | 未登録 |
|---|---:|---:|
| 作者が遭遇しうる候補 | 83 | 5,287 |
| 今回の SDK 配布対象外の内部候補 | 1 | 1,396 |

今回は未登録だった22コードを登録し、原因・修正候補・実在する公開型・作例または頁を結び付けた。主に camera／光と影、文字、Material、Scene の境界を対象とする。追加コードは全て収集 source と照合し、配布 DLL の公開 metadata に型があり、案内先が SDK に存在することを確認。API や診断を新設したものではない。

`eng/api-discovery-existing-unindexed.json` に既存5,287候補、別一覧に既存の静的抽出で出所を解決できない索引15コードを明示。`node eng/api-discovery-inventory.cjs verify` は新しい未登録候補、新しい出所未解決の索引、不要になった許可を拒否する。実在する `ACCEPTED_BAD_ATLAS` と JS の `RELOAD_ORIGIN` をそれぞれ許可一覧から除く負例は、対象を示して失敗した。既存許可と失敗原本はこの stage に残した。既存の `eng/verify-sdk-entry-doc-codes.ps1` にもこの棚卸し検査を接続し、接続後の再実行が成功した。

**限界：** これは構文と SDK payload に基づく保守的な静的候補一覧で、公開呼出からの到達可能性を全件証明した分類ではない。動的に合成する code、非 literal、複数行や別の出力構文は漏れ得る。非 literal 例外 constructor の候補548箇所も記録したが全動的経路の数ではない。検査が拒否できる「新規」は上記の抽出構文に合うものに限る。既存15件の出所未解決一覧は code が存在しないという意味ではない。一般的な全診断の完全索引ではない。

## B-1 の操作と作例

[transcript-usage.json](transcript-usage.json) は2本の transcript の tool-use 入力を機械集計し、各 call の file・行・tool ID を保持する。検索／編集／修復を指す表現と話題を非排他的に数えたため、1 call は複数項目へ入り、長い source や shell 文字列の偶然の一致も含む。作業の独立件数や成功回数ではない。

| 話題 | 検索を示す call | 編集を示す call | 修復を示す call |
|---|---:|---:|---:|
| Shader／式 | 107 | 74 | 49 |
| 光／影 | 59 | 73 | 30 |
| Scene／物体 | 55 | 69 | 31 |
| Camera／入力 | 44 | 50 | 26 |
| 文字／HUD | 25 | 40 | 15 |
| Tone／露出 | 9 | 27 | 6 |

正確な file path に対する `Write`／`Edit` だけの補助集計では、`ShaderScript.cs`、`UiLayout.cs`、`UiOverlay.cs` の直接書込みが各1回。shell 経由の書込みは含まない。[transcript-precise.json](transcript-precise.json) の出力文字列では `ShaderBuildResult` の CS1061 を含む結果1件、`SHADER_NATIVE_EXPRESSION` 2件などを確認したが、資料表示や同じ失敗の再表示を含み得るので失敗件数としない。B の設計文書でも式コンパイラの自作を確認した。既存の shader-expression、small-text、tonemap、coastal-water、state-checkpoint の各例を重複して作らず、次の光・影に絞った。

[作例](C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/engine-iteration/eng/binary-sdk/examples/moving-forward-shadow/README.md) は生成した `scene-window` game に写せる `Program.cs`。direct Forward の `ForwardCamera.Create` で光方向と投影を同時に更新し、`RenderSceneFrame.WithCamera` で候補を作って2画像を capture する。named `RenderDirectionalShadow` は方向変更で layout が変わることを別途検査し、values-only 更新でなく完全候補の構築・検証が必要と説明する。named shadow の連続更新や一般 backend の完成を主張しない。

変更版 SDK の生成ゲームは Build・実 GPU capture が成功。before／after の color 配列と shadow map は変化し、renderer の live／allocation は0。代表画像は [before](shadow-before.png)／[after](shadow-after.png)。raw RGBA SHA-256 は `bfc5eebea74c919f683a54db058091a5d80069dd1d3500360595ebe7faf53f34`／`b33def402d0a46e024fffedaba7eca6626b2e863606fed6bffe4a05718808282`。目視でも影が移動するが、画質・時間品質や全 frame 60 FPS の受理ではない。`find-api.ps1 -Type Engine.Rendering.ForwardCamera` の結果と `docs/examples-by-purpose.md` から作例へ辿れる。

## 検証

- `eng/verify-sdk-entry-doc-codes.ps1`：21診断と12公開型を通過。追加22コードは別途、実際の source・公開型 metadata・案内先を確認。`find-api.ps1` の type と `RENDER_SHADOW_PROJECTION_DIRECTION`／`TEXT_FONT_FAMILY_NOT_FOUND`／`MATERIAL_UNIFORM_TYPE` 検索も成功。
- 既存の文書上限に対し、SDK QUICKSTART は 4,863/6,144 byte、getting-started は 15,498/16,558 byte。上限と検査を緩めていない。SDK `docs/api-index.json` は 212,320,260 byte、Markdown 索引は 4,160,103 byte であり、検索には大きな入力を読み込む。既存の別 private SDK の JSON も 212,316,555 byte で、比較対象の source revision が異なるため今回の変更だけによる差とは断定できない。索引規模と検索時間の改善は今後の課題。
- 新規 skeleton の基準画像 SHA-256 `0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a`、tidal-cove 16 frame の SHA-256 `d66bb2fad2d688008248d3f673b8d79d7db9184abb561bd257377b4a26dec053` はともに指定値と一致。tidal は closed、cleanup failure なし。
- private SDK の sourceRevision `a47a28357ec6bb308a9979c81fd928f407c84693`、manifest SHA-256 `e63b8af969fb8a2d2a743616fdf545608ecb3279748fa5a9a3a25d8d2fca3e6c`。JavaScript 棚卸しの補強は SDK export 後の検査 tooling の変更で、SDK payload・公開 API を変更していない。SDK 内の作例が Build／capture され、生成物と source の対応を確認した。

## 実行条件

GPU を開く処理、Shader Cook、SDK export、重い Build と一括検証では共通 `gpu.lock` を保持し、別 owner がいれば30秒間隔で待った。他者の lock は削除していない。すべての dotnet process に `DOTNET_NOLOGO=1`、`DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`、`DOTNET_GENERATE_ASPNET_CERTIFICATE=false` を指定。git と git を呼ぶ export は昇格し `-c safe.directory=*` を使用。Windows・証明書・電源設定、並行 worktree と公開 SDK は変更していない。

時間は lock 取得後の処理全体を約3秒周期で監視し、終了検出のずれを含む。CPU は開始直前と実行中の全体負荷標本。並行 Build の未観測は短時間の重複を否定しない。内側の Build 時間も同じ親 run の lock と CPU 条件を適用する。

| run | 秒 | CPU 開始／実行中 % | GPU lock | 他 Build | 待機秒 |
|---|---:|---|---|---|---:|
| 旧 private SDK での作例予備確認 | 152.3 | 24.6／20.5–99.5 | 自分が保持 | 未観測 | 30.0 |
| private SDK export | 757.9 | 34.0／21.9–100.0 | 自分が保持 | 未観測 | 60.1 |
| SDK・診断・文書の一括検証 | 393.2 | 20.6／11.9–36.4 | 自分が保持 | 未観測 | 150.1 |
| 新 SDK の作例 | 181.3 | 21.7／14.8–32.6 | 自分が保持 | 未観測 | 150.2 |
| 新規 skeleton | 27.3 | 23.2／18.6–27.8 | 自分が保持 | 未観測 | 720.4 |
| tidal-cove | 64.2 | 16.9／24.3–96.7 | 自分が保持 | 未観測 | 210.2 |
| JS を含む棚卸し再検証 | 6.9 | 45.5／41.3–46.2 | 自分が保持 | 未観測 | 60.1 |
| 診断検証入口の接続後再実行 | 414.1 | 26.1／14.2–84.3 | 自分が保持 | 未観測 | 0.0 |

各 `*-result.json` に CPU 標本・待機 owner・process を保持。初回の棚卸しと単一の API 検索は軽量な読み取りとして行い、上表の一括検証とは区別する。実 LLM による制作の成功率、操作数や時間の改善は測っていない。公開、他 target、自然な画質、継続的な 60 FPS は対象外。
