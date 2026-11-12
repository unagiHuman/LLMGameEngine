# LLM 向け API 発見性：区切り 2

2026-11-13。`codex/api-discovery` の区切り 1 `701e4ff` から続行。実装は `25d567b`。engine への merge、push、SDK 公開は行わない。

## named 影の方向

[調査メモ](shadow-investigation.md)。既存の値 setter は射影・sampling・cascade split などを変更できるが、方向は layout に含まれる。map の数・寸法・filter を変えない方向変更が画像再確保を物理的に必要とすることは示されていない。一方、shadow と lighting の方向一致、および cloud medium や独自 uniform の依存を現在の単独 setter では一度に変更できない。判定を緩めると整合性または旧状態保持を壊すため、方向の values-only 実装と毎 frame の新作例は未完成。光・影・明示依存値の一括候補、事前検証、GPU byte rollback と owner／revision／History の保持を次に検討する。方向変更の GPU 時間・確保数は測っていない。direct Forward の区切り1作例は、named shadow の values-only 更新の証拠ではない。

## 検索

従来の完全な `api-index.json` を残し、同じ source metadata から型別の lookup、member lookup と 256 分割の全行を追加生成する。type または code に該当する型だけの shard を読み、member のみの検索は signature 索引で対象型を絞る。未分割 SDK では従来の索引を読む。型内順序・重複行を含めて保持し、内容削除や出力上限の緩和はしていない。shard は追加容量が必要。

既存 private SDK を使う検索の単回比較。各行は PowerShell 子 process の実時間と 250 ms 間隔で観測した peak working set。基準と分割試作は別時刻で、CPU 負荷は異なる。GPU lock は両 run とも保持、他の Build は監視上未観測。各 run の CPU と lock の詳細は後表および JSON を参照する。

| 検索 | 元 秒／peak MB | 分割試作 秒／peak MB |
| --- | ---: | ---: |
| `-Type Engine.Rendering.ForwardCamera` | 15.67／2,857 | 0.85／110 |
| `-Code RENDER_SHADOW_VALUES_LAYOUT` | 13.24／2,857 | 1.07／147 |
| `-Type camera` | 14.54／2,857 | 2.42／170 |
| `-Member Capture` | 15.10／2,848 | 6.64／365 |

同じ元索引から作った試作では、上記 4 検索の JSON が元と一致し、全 432,100 行、1,984 型、36 guide、310 template path を完全照合した。試作の追加索引は 179,298,591 byte／258 file で、旧 212,320,260 byte の JSON を保持する。別時刻の単回測定であり、全 query／host の速度保証ではない。

## 診断と作例

出力記録に含まれた既存未登録候補を tool-result または評価記録の診断抜粋ごとに数え、上位から 23 code を source と照合して登録した。[出現一覧](../../../../engine-llm-api-discovery/stage2/code-mentions.json) は単なる出現回数であり、文書出力や重複を含むため独立したエラー件数ではない。抽出可能な固定文字列に限り、動的 code や記録にない出力の網羅を主張しない。

入力 camera と scene 内物体の移動は既存 `scene-camera` template を案内する。屋外例は sky・fog・明示 exposure・ACES tone map の接続を示す。予備 GPU capture の絵は単純な地面と箱であり、良好な屋外画質、自然な近遠景や 60 FPS の受理ではない。

記録上の出現候補は 136 種。今回は上位 23 種を登録し、出現候補 113 種と、出力に現れなかったものを含む作者向け静的未登録候補 5,264 種を残した。`GAME_RUN_KEYS` と `HOST_LAB_SAVE` が各 38、`GAME_RUN_DOTNET` 37、`GAME_RUN_BINDING` 35、`GAME_RUN_PROFILE` 34、`HOST_GAME_TICK` 33。登録した全 code は次のとおり。

`GAME_RUN_KEYS`, `HOST_LAB_SAVE`, `GAME_RUN_DOTNET`, `GAME_RUN_BINDING`, `GAME_RUN_PROFILE`, `HOST_GAME_TICK`, `HOST_GAME_CLOCKS`, `MOUSE_LOOK_DID_NOT_ROTATE`, `ORDINARY_IMAGE_TRANSFER`, `OFFSCREEN_RESOURCES_RETAINED`, `OUTPUT_EXISTS`, `RESOURCE_RETAINED`, `SCENE_GAME_CHECK`, `BAD_RESTORE_ACCEPTED`, `FAILED_RESTORE_MUTATED`, `GAME_RUN_PRODUCT`, `API_FIND_EMPTY`, `STATE_EXAMPLE_RESOURCES_RETAINED`, `F10_EXIT_NOT_BOUND`, `GAME_RUN_OUTPUT`, `GAME_RUN_NAME`, `INSTANCE_INVALID`, `SCENE_BUILDER_OBJECT_ID`。

## 隔離 SDK と確認

- 隔離 SDK は source revision `25d567b58d1d28cb28ca1725b9faed7feae86820`、`binary-sdk.json` SHA-256 `ef9f4c8c974d7a4e1138623c68de340e318df821ef15b2d354c125ecd9345a50`。通常の SDK publish 先ではない。
- 生成 SDK の旧 JSON は 212,326,341 byte。追加検索索引は 179,611,186 byte／258 file。完全索引と分割の全 432,100 行、1,984 型、49 guide、310 template path と member 索引を照合した。
- 分割版と同じ SDK の完全 JSON による fallback を、型＋member、該当なし、正規表現、member、template、code の 6 条件で比較し、JSON と終了 code が一致。従来の完全索引は残す。未一致時の候補・上限も変えていない。
- 静的診断 coverage、SDK の32 JavaScript source 対応、SDK DLL 分類、許可一覧から `ACCEPTED_BAD_ATLAS` を外した負例、追加23 code の source・型・案内先が成功。`eng/verify-sdk-entry-doc-codes.ps1` は21診断・12型を通過。QUICKSTART 4,863／6,144 byte、getting-started 15,498／16,558 byte。
- 生成 SDK の屋外例は生成 game の Build、CPU scene／camera 検査、GPU Cook・capture、dispose 後 live／allocation 0 が成功。[画像](../../../../engine-llm-api-discovery/stage2/outdoor.png) は予備確認と同じ PPM SHA-256 `afee8be6533e34d9c531935747704bb6f6ea0c4a615592d479e6368dd38479ab`。造形は地面と箱の最小例であり、見栄えの良い屋外の画質としては未達・未受理。camera と移動物体は既存 template の案内を更新した。
- direct Forward の既存影作例は生成 game の Build・GPU capture・dispose 後回収が成功。色 RGBA SHA-256 は before `bfc5eebea74c919f683a54db058091a5d80069dd1d3500360595ebe7faf53f34`、after `b33def402d0a46e024fffedaba7eca6626b2e863606fed6bffe4a05718808282` で区切り1と一致。named shadow の方向変更機能を検証したわけではない。
- 新規 skeleton の既定画像は `0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a`、tidal-cove は `d66bb2fad2d688008248d3f673b8d79d7db9184abb561bd257377b4a26dec053` と一致。tidal は16 frame、status closed、cleanupFailure null。

## 実行条件

すべての GPU 操作、Shader Cook、SDK export、重い Build と一括確認は共有 `gpu.lock` の自分の token を保持し、他 owner には30秒間隔で待機した。dotnet の3環境変数を指定。git と git を呼ぶ script は昇格して `-c safe.directory=*` を使用。並行 worktree・指定禁止先と公開 SDK へ書き込まず、Windows・証明書・電源設定を変更していない。

実行時間は親の監視処理による実時間で、約3秒の終了検出誤差を含む。CPU は全 CPU 負荷の開始前／実行中標本、GPU lock は全 run で自分が保持、他 Build は下記のすべてで監視上未観測（短い重複の否定にはならない）。wait は他 owner の lock 待ち。各時系列と owner は同名 `*-result.json` に保持する。

| run | 秒 | CPU 開始前／実行中 % | lock 待ち秒 | 他 Build |
| --- | ---: | --- | ---: | --- |
| 初回基準検索（peak 取得失敗） | 56.8 | 45.3／21.5–75.8 | 0.0 | 未観測 |
| 基準検索・peak 再計測 | 59.6 | 35.5／33.3–51.2 | 0.0 | 未観測 |
| code 出現集計 | 3.4 | 31.4／41.7 | 0.0 | 未観測 |
| 64 shard 試作・比較 | 43.1 | 35.5／34.0–49.8 | 30.1 | 未観測 |
| 64 shard 検索計測 | 39.8 | 39.6／35.8–56.3 | 120.1 | 未観測 |
| 256 shard 試作・比較 | 17.0 | 25.1／23.6–40.8 | 0.0 | 未観測 |
| 256 shard 検索計測 | 13.7 | 18.6／17.4–23.8 | 0.0 | 未観測 |
| 屋外例の旧 SDK 予備確認 | 151.0 | 18.1／15.5–79.9 | 0.0 | 未観測 |
| 全行照合・coverage・生成器 Build | 46.7 | 30.0／0.0–99.6 | 90.1 | 未観測 |
| 隔離 SDK export | 649.4 | 32.7／23.1–100.0 | 660.4 | 未観測 |
| 新 SDK 一括確認 | 299.6 | 39.5／18.9–77.1 | 0.0 | 未観測 |

初期 64 shard 試作は member 検索が 28.81 秒・peak 2,426 MB と元の 15.10 秒より遅くなったため採用せず、signature lookup と 256 shard に変更した。最初の基準計測は子 process 終了後に peak を取得しようとして null だったため、原本を残して再計測した。

一括確認の内訳は同じ lock／同じ親 CPU 監視の標本で、実時間、各区間の CPU 範囲は SDK 検査 46.3 秒／30.5–48.7%、検索互換 118.2 秒／29.3–44.8%、屋外例 33.8 秒／31.6–43.6%、影例 26.1 秒／19.2–38.4%、skeleton 26.4 秒／18.9–29.2%、tidal 46.4 秒／22.2–77.1%。各終了 code は 0。

tidal の比較は既存の `artifacts/tidal-cove-runtime/20261107-015646-ac8107c` と `artifacts/engine-frame-overlap/stage1/source/tidal-cove` を読み取り、今回 branch の Live host を新しい出力へ build して実行した。生成 SDK game の検証とは別の経路である。対象外の worktree と元の runtime/source は更新していない。

完成 SDK での追加単回計測も、同じ4検索が成功した。基準行と同じ process 実時間・250 ms 間隔 peak working set の条件で、型 1.09 秒／139 MB、code 1.33 秒／149 MB、自由語 2.92 秒／177 MB、member 8.21 秒／372 MB。新旧は別時刻・異なる CPU 負荷であり、一般的な速度保証ではない。この run の全体は 16.8 秒、CPU 開始前 36.4%／実行中 41.8–55.5%、GPU lock は自分が保持、他 Build は未観測、他 owner の lock 待ち 630.7 秒。実際の出力は `actual-*.json`、条件は `actual-find-result.json`。136種類の code 出現ランキングは区切り1の候補一覧から再生成し、記録と一致した。
