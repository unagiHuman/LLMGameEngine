# artifacts 容量棚卸し — 2026-10-25

対象: `C:\Users\tiger\UnityProj\LLMGameEngine\artifacts`。取得 10/25/2026 11:50:15。読み取りのみ、削除・移動・属性変更なし。.NET DirectoryInfoの列挙を1回行い、直下と1段下の各フォルダについて全子孫の論理byte・file数・最終更新UTCを集計した。走査とGit index取得は 111.157 秒（うちGit 1.926 秒）。

**合計 325776545210 byte / 303.403 GiB、1624740 files、Git管理 59316 files。** 直下行のみとroot直下fileを足した値で、深さ2の行を重複加算しない。論理容量のためhardlink・圧縮・実ディスク使用量とは異なる。実行中の他作業やこの棚卸し自身の出力もあるため、瞬間的な整合snapshotとは扱わない。

Git管理はroot・登録された配下worktree・独立clone 2件の各index（tracked path、実ファイル存在）を合算した。フォルダ単位では管理file数を括弧で示す。種別はpath・拡張子からの候補で、JSON/PNGの内容や録画の保存要否を確定しない。reparse pointは追跡せず 40 件、読み取りエラー 0 件。独立cloneの追加入力照合は 5.26 秒。全件・例外は artifacts/engine-followup/artifacts-inventory.json。

## 容量上位50（深さ1・2、親子は重複範囲）

| path（artifacts相対） | 深さ | byte | GiB | files | 最終更新 UTC | Git管理 (files) | 種別 |
|---|---:|---:|---:|---:|---|---|---|
| `worktrees` | 1 | 36549121970 | 34.039 | 219606 | 2026-10-25T02:48:22.6935527Z | 混在 (50890) | worktree／独立clone（source・SDK・Build・cache・証拠を含む） |
| `windows-foundation` | 1 | 35777685498 | 33.321 | 265279 | 2026-10-21T04:07:36.7966678Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `webgpu-generic-local` | 1 | 34114726459 | 31.772 | 180543 | 2026-10-23T02:39:52.2262907Z | 混在 (4043) | worktree／独立clone（source・SDK・Build・cache・証拠を含む） |
| `webgpu-generic-local/source` | 2 | 34114726459 | 31.772 | 180543 | 2026-10-23T02:39:52.2262907Z | 混在 (4043) | worktree／独立clone（source・SDK・Build・cache・証拠を含む） |
| `worktrees/venison-butchery` | 2 | 16476632295 | 15.345 | 50110 | 2026-10-23T14:53:33.9439885Z | 混在 (4736) | worktree／独立clone（source・SDK・Build・cache・証拠を含む） |
| `development-console` | 1 | 12006988229 | 11.182 | 150183 | 2026-10-21T04:07:14.8161602Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-nature-grass-quality-v3-20261025` | 1 | 9592657363 | 8.934 | 33707 | 2026-10-24T19:31:11.8356024Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-nature-tree-quality-20261025` | 1 | 8288202122 | 7.719 | 27521 | 2026-10-25T02:03:35.5362635Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-nature-grass-performance-20261025` | 1 | 6690256883 | 6.231 | 29308 | 2026-10-25T00:00:52.8099216Z | 非管理 (0) | Build出力・obj・bin／cache／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-nature-grass-quality-20261024` | 1 | 6303829296 | 5.871 | 23605 | 2026-10-24T14:56:44.6291578Z | 非管理 (0) | Build出力・obj・bin／cache／録画 GIF・ndjson／証拠 JSON・PNG |
| `windows-foundation/clean-20261001-212812-796` | 2 | 6058177086 | 5.642 | 21309 | 2026-10-21T04:07:29.0077643Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `physics-ecs-dev` | 1 | 5636450868 | 5.249 | 6023 | 2026-10-21T04:07:48.6535467Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `physics-joints` | 1 | 5173609556 | 4.818 | 7168 | 2026-10-21T04:07:48.6665779Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `instant-game-nature-grass-quality-v2-20261025` | 1 | 5114547804 | 4.763 | 16877 | 2026-10-24T17:04:51.4937032Z | 非管理 (0) | Build出力・obj・bin／cache／録画 GIF・ndjson／証拠 JSON・PNG |
| `worktrees/lantern-trail-gpu-view` | 2 | 4954852700 | 4.615 | 21900 | 2026-10-18T04:32:04.7387960Z | 混在 (4091) | worktree／独立clone（source・SDK・Build・cache・証拠を含む） |
| `worktrees/build-speed` | 2 | 4817557722 | 4.487 | 49141 | 2026-10-21T04:07:48.4250011Z | 混在 (3939) | worktree／独立clone（source・SDK・Build・cache・証拠を含む） |
| `physics` | 1 | 4682693662 | 4.361 | 9032 | 2026-10-04T12:29:28.5086380Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `worktrees/engine` | 2 | 4272031290 | 3.979 | 31174 | 2026-10-25T02:48:22.6935527Z | 混在 (6507) | worktree／独立clone（source・SDK・Build・cache・証拠を含む） |
| `windows-foundation/clean-20261001-232711-252` | 2 | 4098798332 | 3.817 | 18913 | 2026-10-21T04:07:30.5752954Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `instant-game-nature-grass-quality-v4-20261025` | 1 | 4055766270 | 3.777 | 12086 | 2026-10-24T20:17:55.0997517Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `shoreline-quality-20261012` | 1 | 4043597327 | 3.766 | 18026 | 2026-10-22T02:37:35.4308445Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-nature-tree-quality-v2-20261025` | 1 | 3936223046 | 3.666 | 11389 | 2026-10-25T02:49:18.9435907Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `physics-mutable-dev` | 1 | 3178440489 | 2.96 | 5657 | 2026-10-21T04:07:47.9835392Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `controller-snapshot-v2` | 1 | 3046153064 | 2.837 | 6811 | 2026-10-21T04:07:48.5120439Z | 非管理 (0) | Build出力・obj・bin／cache／証拠 JSON・PNG |
| `controller-snapshot-v2/artifacts` | 2 | 3036664644 | 2.828 | 5766 | 2026-10-21T04:07:48.5120439Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `worktrees/render-thread` | 2 | 2788971486 | 2.597 | 10167 | 2026-10-21T04:07:48.4115781Z | 混在 (1757) | worktree／独立clone（source・SDK・Build・cache・証拠を含む） |
| `gpu-game-view` | 1 | 2660612795 | 2.478 | 4487 | 2026-10-21T04:07:15.2405001Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `render-performance` | 1 | 2586964111 | 2.409 | 6417 | 2026-10-21T04:07:20.0045436Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `physics-lab` | 1 | 2454376557 | 2.286 | 5553 | 2026-10-21T03:27:10.7748819Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `physics-authoring-development` | 1 | 2405004501 | 2.24 | 4431 | 2026-10-21T04:07:47.4198043Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `engine-adopted-integration-20261015` | 1 | 2301178592 | 2.143 | 5496 | 2026-10-23T20:38:36.2388015Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `worktrees/webgpu` | 2 | 2281700060 | 2.125 | 28758 | 2026-10-21T04:07:48.5828501Z | 混在 (3717) | worktree／独立clone（source・SDK・Build・cache・証拠を含む） |
| `physics-ecs-dev/parallel-v6` | 2 | 2214458493 | 2.062 | 1956 | 2026-10-21T03:13:25.5181119Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `instant-game-g5-sdk-20261020` | 1 | 2110125624 | 1.965 | 10570 | 2026-10-20T10:28:47.8127534Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG／SDK 製品 |
| `windows-foundation/p6-dev-independent-20261001-160611` | 2 | 2082565406 | 1.94 | 1555 | 2026-10-21T04:07:35.4258270Z | 非管理 (0) | 証拠 JSON・PNG |
| `physics-joints/integration-v4` | 2 | 2064149560 | 1.922 | 3382 | 2026-10-21T04:07:48.4182022Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `instant-game-reload-20261021` | 1 | 2011382256 | 1.873 | 5967 | 2026-10-21T08:48:21.2809420Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-lod-crossfade-20261022` | 1 | 2006480401 | 1.869 | 5713 | 2026-10-22T15:57:38.7971650Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-g6-sdk-20261020` | 1 | 1997681305 | 1.86 | 10312 | 2026-10-20T15:16:02.2793017Z | 非管理 (0) | 証拠 JSON・PNG／SDK 製品 |
| `instant-game-alpha-lights-20261022` | 1 | 1971742265 | 1.836 | 5639 | 2026-10-22T10:19:27.8996549Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-shadow-follow-20261022` | 1 | 1955292785 | 1.821 | 5209 | 2026-10-22T12:06:47.1643818Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-gameplay-sdk-20261019` | 1 | 1950477452 | 1.817 | 10030 | 2026-10-18T23:51:50.6204311Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG／SDK 製品 |
| `instant-game-alpha-cascades-20261022` | 1 | 1942407311 | 1.809 | 5307 | 2026-10-22T11:08:29.2417524Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-lod-hysteresis-20261022` | 1 | 1924574017 | 1.792 | 5163 | 2026-10-22T14:18:05.6682298Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-shadow-bias-20261022` | 1 | 1924358742 | 1.792 | 5100 | 2026-10-22T13:20:46.9978482Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-alpha-bindings-20261022` | 1 | 1921990618 | 1.79 | 5023 | 2026-10-22T09:00:30.8247333Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-light-lod-20261021` | 1 | 1910224957 | 1.779 | 5467 | 2026-10-21T10:14:48.2051312Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-alpha-radiance-20261022` | 1 | 1890878521 | 1.761 | 4934 | 2026-10-22T07:33:51.2972597Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-deferred-alpha-20261021` | 1 | 1890585881 | 1.761 | 4891 | 2026-10-21T16:02:50.1114938Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-transparency-20261021` | 1 | 1876614342 | 1.748 | 4977 | 2026-10-21T12:07:04.1788012Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |

## 直下フォルダ全件（合計照合用）

| path（artifacts相対） | 深さ | byte | GiB | files | 最終更新 UTC | Git管理 (files) | 種別 |
|---|---:|---:|---:|---:|---|---|---|
| `worktrees` | 1 | 36549121970 | 34.039 | 219606 | 2026-10-25T02:48:22.6935527Z | 混在 (50890) | worktree／独立clone（source・SDK・Build・cache・証拠を含む） |
| `windows-foundation` | 1 | 35777685498 | 33.321 | 265279 | 2026-10-21T04:07:36.7966678Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `webgpu-generic-local` | 1 | 34114726459 | 31.772 | 180543 | 2026-10-23T02:39:52.2262907Z | 混在 (4043) | worktree／独立clone（source・SDK・Build・cache・証拠を含む） |
| `development-console` | 1 | 12006988229 | 11.182 | 150183 | 2026-10-21T04:07:14.8161602Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-nature-grass-quality-v3-20261025` | 1 | 9592657363 | 8.934 | 33707 | 2026-10-24T19:31:11.8356024Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-nature-tree-quality-20261025` | 1 | 8288202122 | 7.719 | 27521 | 2026-10-25T02:03:35.5362635Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-nature-grass-performance-20261025` | 1 | 6690256883 | 6.231 | 29308 | 2026-10-25T00:00:52.8099216Z | 非管理 (0) | Build出力・obj・bin／cache／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-nature-grass-quality-20261024` | 1 | 6303829296 | 5.871 | 23605 | 2026-10-24T14:56:44.6291578Z | 非管理 (0) | Build出力・obj・bin／cache／録画 GIF・ndjson／証拠 JSON・PNG |
| `physics-ecs-dev` | 1 | 5636450868 | 5.249 | 6023 | 2026-10-21T04:07:48.6535467Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `physics-joints` | 1 | 5173609556 | 4.818 | 7168 | 2026-10-21T04:07:48.6665779Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `instant-game-nature-grass-quality-v2-20261025` | 1 | 5114547804 | 4.763 | 16877 | 2026-10-24T17:04:51.4937032Z | 非管理 (0) | Build出力・obj・bin／cache／録画 GIF・ndjson／証拠 JSON・PNG |
| `physics` | 1 | 4682693662 | 4.361 | 9032 | 2026-10-04T12:29:28.5086380Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `instant-game-nature-grass-quality-v4-20261025` | 1 | 4055766270 | 3.777 | 12086 | 2026-10-24T20:17:55.0997517Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `shoreline-quality-20261012` | 1 | 4043597327 | 3.766 | 18026 | 2026-10-22T02:37:35.4308445Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-nature-tree-quality-v2-20261025` | 1 | 3936223046 | 3.666 | 11389 | 2026-10-25T02:49:18.9435907Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `physics-mutable-dev` | 1 | 3178440489 | 2.96 | 5657 | 2026-10-21T04:07:47.9835392Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `controller-snapshot-v2` | 1 | 3046153064 | 2.837 | 6811 | 2026-10-21T04:07:48.5120439Z | 非管理 (0) | Build出力・obj・bin／cache／証拠 JSON・PNG |
| `gpu-game-view` | 1 | 2660612795 | 2.478 | 4487 | 2026-10-21T04:07:15.2405001Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `render-performance` | 1 | 2586964111 | 2.409 | 6417 | 2026-10-21T04:07:20.0045436Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `physics-lab` | 1 | 2454376557 | 2.286 | 5553 | 2026-10-21T03:27:10.7748819Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `physics-authoring-development` | 1 | 2405004501 | 2.24 | 4431 | 2026-10-21T04:07:47.4198043Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `engine-adopted-integration-20261015` | 1 | 2301178592 | 2.143 | 5496 | 2026-10-23T20:38:36.2388015Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-g5-sdk-20261020` | 1 | 2110125624 | 1.965 | 10570 | 2026-10-20T10:28:47.8127534Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG／SDK 製品 |
| `instant-game-reload-20261021` | 1 | 2011382256 | 1.873 | 5967 | 2026-10-21T08:48:21.2809420Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-lod-crossfade-20261022` | 1 | 2006480401 | 1.869 | 5713 | 2026-10-22T15:57:38.7971650Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-g6-sdk-20261020` | 1 | 1997681305 | 1.86 | 10312 | 2026-10-20T15:16:02.2793017Z | 非管理 (0) | 証拠 JSON・PNG／SDK 製品 |
| `instant-game-alpha-lights-20261022` | 1 | 1971742265 | 1.836 | 5639 | 2026-10-22T10:19:27.8996549Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-shadow-follow-20261022` | 1 | 1955292785 | 1.821 | 5209 | 2026-10-22T12:06:47.1643818Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-gameplay-sdk-20261019` | 1 | 1950477452 | 1.817 | 10030 | 2026-10-18T23:51:50.6204311Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG／SDK 製品 |
| `instant-game-alpha-cascades-20261022` | 1 | 1942407311 | 1.809 | 5307 | 2026-10-22T11:08:29.2417524Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-lod-hysteresis-20261022` | 1 | 1924574017 | 1.792 | 5163 | 2026-10-22T14:18:05.6682298Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-shadow-bias-20261022` | 1 | 1924358742 | 1.792 | 5100 | 2026-10-22T13:20:46.9978482Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-alpha-bindings-20261022` | 1 | 1921990618 | 1.79 | 5023 | 2026-10-22T09:00:30.8247333Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-light-lod-20261021` | 1 | 1910224957 | 1.779 | 5467 | 2026-10-21T10:14:48.2051312Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-alpha-radiance-20261022` | 1 | 1890878521 | 1.761 | 4934 | 2026-10-22T07:33:51.2972597Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-deferred-alpha-20261021` | 1 | 1890585881 | 1.761 | 4891 | 2026-10-21T16:02:50.1114938Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-transparency-20261021` | 1 | 1876614342 | 1.748 | 4977 | 2026-10-21T12:07:04.1788012Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-alpha-linear-20261021` | 1 | 1867800767 | 1.74 | 4629 | 2026-10-21T13:04:54.3485015Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `deferred-console` | 1 | 1651709256 | 1.538 | 2581 | 2026-10-21T04:07:14.4231736Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `spatiotemporal-screen` | 1 | 1545010604 | 1.439 | 3141 | 2026-10-21T04:07:21.4537808Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `cascaded-shadow` | 1 | 1543386294 | 1.437 | 2986 | 2026-10-21T04:07:11.7346962Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-web-surface-20261021` | 1 | 1501192898 | 1.398 | 5699 | 2026-10-21T04:00:05.0372313Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-ssgi-mesh-probe-20261023` | 1 | 1400415607 | 1.304 | 8556 | 2026-10-23T14:53:44.9476910Z | 非管理 (0) | Build出力・obj・bin／cache／録画 GIF・ndjson／証拠 JSON・PNG |
| `development-pipeline` | 1 | 1388552639 | 1.293 | 2607 | 2026-10-21T04:07:15.0140416Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-ssgi-offscreen-20261023` | 1 | 1284160768 | 1.196 | 5063 | 2026-10-23T10:19:14.0479147Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `sunset-ocean-20261018` | 1 | 1278526879 | 1.191 | 1474 | 2026-10-18T09:38:25.5315346Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `development-history` | 1 | 1262885661 | 1.176 | 3405 | 2026-10-21T04:07:14.9246498Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `probe-visibility-development` | 1 | 1236329014 | 1.151 | 2537 | 2026-10-21T04:07:19.8918545Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-ssgi-interval-20261023` | 1 | 1197313325 | 1.115 | 4920 | 2026-10-23T06:19:15.8623140Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-ssgi-motion-20261023` | 1 | 1177712051 | 1.097 | 4635 | 2026-10-23T01:48:20.4762076Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-interaction-sdk-20261019` | 1 | 1172254825 | 1.092 | 5367 | 2026-10-18T19:24:24.7381314Z | 非管理 (0) | 証拠 JSON・PNG／SDK 製品 |
| `instant-game-ssgi-temporal-20261023` | 1 | 1154277107 | 1.075 | 4705 | 2026-10-22T23:36:36.2155900Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-ssgi-mesh-importance-20261024` | 1 | 1150210422 | 1.071 | 4765 | 2026-10-23T22:34:30.7176506Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-window-sdk-20261019` | 1 | 1143246114 | 1.065 | 5233 | 2026-10-18T17:37:56.9363570Z | 非管理 (0) | 証拠 JSON・PNG／SDK 製品 |
| `instant-game-ssgi-importance-20261023` | 1 | 1140478315 | 1.062 | 5076 | 2026-10-23T12:39:58.1771522Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-ssgi-screen-20261024` | 1 | 1129188697 | 1.052 | 4488 | 2026-10-23T23:48:47.0846811Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `tidal-foam-eulerian-20261015` | 1 | 1124244435 | 1.047 | 6292 | 2026-10-22T20:38:34.5170178Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-ssgi-hiz-20261023` | 1 | 1117281842 | 1.041 | 4425 | 2026-10-23T02:38:05.1350854Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-ssgi-traversal-20261023` | 1 | 1112822240 | 1.036 | 4453 | 2026-10-23T03:57:59.5588178Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-nature-terrain-20261024` | 1 | 1110799167 | 1.035 | 4185 | 2026-10-24T02:03:15.7470762Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-ssgi-interval-web-20261023` | 1 | 1079466330 | 1.005 | 4265 | 2026-10-23T07:33:55.1596262Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-nature-vegetation-20261024` | 1 | 1075817976 | 1.002 | 4718 | 2026-10-24T04:57:50.3785910Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `instant-game-ssgi-20261023` | 1 | 1074988731 | 1.001 | 4267 | 2026-10-22T18:36:58.0630084Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-nature-gpu-grass-indirect-20261024` | 1 | 1068642633 | 0.995 | 4261 | 2026-10-24T10:33:06.7313714Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-nature-gpu-grass-20261024` | 1 | 1051093956 | 0.979 | 4084 | 2026-10-24T09:10:47.0370505Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-nature-vegetation-transition-20261024` | 1 | 1048333758 | 0.976 | 4055 | 2026-10-24T06:44:43.7259146Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `binary-sdk-export` | 1 | 1027238147 | 0.957 | 11991 | 2026-10-25T01:01:10.0182245Z | 非管理 (0) | SDK 製品／生成途中 |
| `probe-console-authoring` | 1 | 931701221 | 0.868 | 1688 | 2026-10-21T04:07:19.8259608Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `probe-pipeline-development` | 1 | 904034137 | 0.842 | 2080 | 2026-10-21T04:07:19.8536323Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `render-target-composition` | 1 | 856297437 | 0.797 | 1826 | 2026-10-21T04:07:20.0622852Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `deferred-performance-followup` | 1 | 849858208 | 0.791 | 1225 | 2026-10-21T04:07:14.4310356Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `vfx-campfire` | 1 | 837030793 | 0.78 | 10651 | 2026-10-21T04:07:23.1092408Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `render-pipeline` | 1 | 834046515 | 0.777 | 1855 | 2026-10-21T04:07:20.0261516Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `render-view` | 1 | 794774772 | 0.74 | 1814 | 2026-10-21T04:07:20.1047111Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-g4-sdk-20261020` | 1 | 792356832 | 0.738 | 3817 | 2026-10-20T07:47:46.5027254Z | 非管理 (0) | 証拠 JSON・PNG／SDK 製品 |
| `tidal-foam-shape-flow-20261015` | 1 | 761532675 | 0.709 | 5917 | 2026-10-21T04:07:22.9832023Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `development-automatic-gi` | 1 | 734915951 | 0.684 | 1166 | 2026-10-21T04:07:14.4591116Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `tidal-foam-porosity-20261015` | 1 | 728014210 | 0.678 | 4397 | 2026-10-22T20:38:35.2205279Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `physics-game` | 1 | 718728180 | 0.669 | 1388 | 2026-10-21T03:27:11.0510736Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `instant-game-web-scene-20261021` | 1 | 709600417 | 0.661 | 5058 | 2026-10-21T02:26:18.0944217Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG／SDK 製品 |
| `instant-game-sdk-20261019` | 1 | 709532750 | 0.661 | 2881 | 2026-10-18T16:43:39.9685286Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG／SDK 製品 |
| `material-surface` | 1 | 703806479 | 0.655 | 2918 | 2026-10-21T04:07:15.7275507Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-text-sdk-20261019` | 1 | 696579874 | 0.649 | 3026 | 2026-10-18T21:09:08.6784815Z | 非管理 (0) | cache／証拠 JSON・PNG／SDK 製品 |
| `render-60fps-priority` | 1 | 692322146 | 0.645 | 1725 | 2026-10-21T03:25:27.3013312Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `general-passes` | 1 | 660419385 | 0.615 | 2690 | 2026-10-21T04:07:15.1552678Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `pipeline-memory` | 1 | 659043390 | 0.614 | 1093 | 2026-10-21T04:07:19.7948015Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `controller-load-snapshot-v1` | 1 | 653466324 | 0.609 | 1944 | 2026-10-21T04:07:48.3940373Z | 非管理 (0) | Build出力・obj・bin／cache／証拠 JSON・PNG |
| `instant-game-web-sdk-20261021` | 1 | 648391819 | 0.604 | 4256 | 2026-10-21T00:59:41.0737401Z | 非管理 (0) | 証拠 JSON・PNG／SDK 製品 |
| `live-60fps` | 1 | 637065060 | 0.593 | 934 | 2026-10-21T04:07:15.4273453Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `atmosphere-followup` | 1 | 631855366 | 0.588 | 1864 | 2026-10-21T04:07:11.7175645Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-audio-sdk-20261019` | 1 | 629879500 | 0.587 | 3102 | 2026-10-18T21:49:12.1137645Z | 非管理 (0) | cache／証拠 JSON・PNG／SDK 製品 |
| `graphics-showcase-main` | 1 | 625143492 | 0.582 | 6718 | 2026-10-21T04:07:43.3033807Z | 混在 (1335) | worktree／独立clone（source・SDK・Build・cache・証拠を含む） |
| `physics-controller-development` | 1 | 619550060 | 0.577 | 1256 | 2026-10-21T04:07:47.2400260Z | 非管理 (0) | 証拠 JSON・PNG |
| `development-color-pipeline` | 1 | 618413841 | 0.576 | 1222 | 2026-10-21T04:07:14.4967809Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `water-1080p` | 1 | 602732718 | 0.561 | 2077 | 2026-10-21T04:07:23.3847152Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-host-sdk-20261021` | 1 | 601980979 | 0.561 | 3565 | 2026-10-20T22:24:10.0454316Z | 非管理 (0) | 証拠 JSON・PNG／SDK 製品 |
| `directional-shadow` | 1 | 593474495 | 0.553 | 1812 | 2026-10-21T04:07:15.0418432Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-waterline-volume` | 1 | 544383784 | 0.507 | 1482 | 2026-10-21T04:07:16.8281717Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `foam-motion-console` | 1 | 515318749 | 0.48 | 1357 | 2026-10-21T04:07:15.1166469Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `deferred-performance` | 1 | 513215279 | 0.478 | 678 | 2026-10-21T04:07:14.4390728Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-quality-stability` | 1 | 507376282 | 0.473 | 4629 | 2026-10-21T04:07:16.2715201Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `material-programs` | 1 | 498915375 | 0.465 | 1766 | 2026-10-21T04:07:15.6783495Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-web-host-20261021` | 1 | 497132280 | 0.463 | 1340 | 2026-10-21T00:06:34.2372298Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `gi-frame-budget` | 1 | 494773384 | 0.461 | 1301 | 2026-10-21T04:07:15.1752141Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `dynamic-probe-console` | 1 | 490723623 | 0.457 | 1138 | 2026-10-21T04:07:15.0463527Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `tidal-shore-foam-integration-20261015` | 1 | 477696841 | 0.445 | 6134 | 2026-10-22T20:38:35.6000989Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `resident-probe-capture` | 1 | 453230611 | 0.422 | 772 | 2026-10-21T04:07:20.1288051Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `water-foam-fft` | 1 | 447297841 | 0.417 | 2911 | 2026-10-21T04:07:23.3897326Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-near-field` | 1 | 407686176 | 0.38 | 4303 | 2026-10-21T04:07:16.2075625Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `forward-caustics` | 1 | 404901236 | 0.377 | 4911 | 2026-10-21T03:27:22.6216146Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `shore-foam-detail-perf-20261015` | 1 | 397310536 | 0.37 | 776 | 2026-10-22T02:37:34.8236997Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-time-glare` | 1 | 388653668 | 0.362 | 3220 | 2026-10-21T04:07:16.6757259Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `render-foundation-api-20261016` | 1 | 386482828 | 0.36 | 2179 | 2026-10-21T20:37:37.5587060Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `instant-game-g7-host-20261021` | 1 | 378158325 | 0.352 | 752 | 2026-10-20T15:57:04.5858035Z | 非管理 (0) | 証拠 JSON・PNG |
| `instant-game-g6-dialogue-20261020` | 1 | 375165527 | 0.349 | 618 | 2026-10-20T14:17:14.9012883Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `render-packed-guide` | 1 | 371915423 | 0.346 | 2744 | 2026-10-21T03:27:39.6531333Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-skeletal-20261020` | 1 | 351817420 | 0.328 | 637 | 2026-10-20T09:04:07.4568706Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-picking-20261019` | 1 | 342747006 | 0.319 | 509 | 2026-10-18T18:26:41.7847984Z | 非管理 (0) | 証拠 JSON・PNG |
| `main-integration` | 1 | 341986422 | 0.318 | 609 | 2026-10-21T04:07:48.4458971Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `instant-game-tilemap-20261020` | 1 | 341714550 | 0.318 | 583 | 2026-10-20T07:14:38.1209208Z | 非管理 (0) | 証拠 JSON・PNG |
| `render-resources` | 1 | 341292278 | 0.318 | 2655 | 2026-10-21T03:26:22.6024410Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `live-reload-latency-20261012` | 1 | 338535911 | 0.315 | 3396 | 2026-10-21T04:07:15.4293373Z | 非管理 (0) | 証拠 JSON・PNG |
| `physics-authoring` | 1 | 338036666 | 0.315 | 1099 | 2026-10-21T04:07:48.3049508Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `ocean-followthrough` | 1 | 337365072 | 0.314 | 1699 | 2026-10-21T04:07:16.1601196Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-widgets-20261019` | 1 | 337330235 | 0.314 | 420 | 2026-10-18T20:34:26.9962600Z | 非管理 (0) | 証拠 JSON・PNG |
| `instant-game-g6-combat-20261020` | 1 | 336102301 | 0.313 | 517 | 2026-10-20T11:23:51.3506783Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `render-transient-followup` | 1 | 332705359 | 0.31 | 1326 | 2026-10-21T03:27:01.0848582Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `vfx-v3-quality` | 1 | 326346069 | 0.304 | 7343 | 2026-10-21T04:07:23.3385896Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `lantern-trail-delivery-20261017` | 1 | 324526359 | 0.302 | 1953 | 2026-10-21T03:27:39.4928676Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-g6-spawn-20261020` | 1 | 309015872 | 0.288 | 457 | 2026-10-20T11:56:47.9902443Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `screen-capacity1080` | 1 | 304637180 | 0.284 | 1816 | 2026-10-21T03:26:37.2270958Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `render-authoring` | 1 | 301289722 | 0.281 | 1299 | 2026-10-21T03:22:33.4860314Z | 非管理 (0) | 証拠 JSON・PNG |
| `vfx-volume-flow` | 1 | 300660343 | 0.28 | 3684 | 2026-10-21T04:07:23.3643035Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-physics2d-20261019` | 1 | 286532266 | 0.267 | 665 | 2026-10-19T01:33:40.4906052Z | 非管理 (0) | 証拠 JSON・PNG |
| `instant-game-g6-navigation-20261020` | 1 | 284776909 | 0.265 | 500 | 2026-10-20T10:53:49.2062632Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-window-20261019` | 1 | 276092343 | 0.257 | 254 | 2026-10-18T17:09:40.7284636Z | 非管理 (0) | 証拠 JSON・PNG |
| `water-time-and-optics` | 1 | 274902869 | 0.256 | 1551 | 2026-10-21T04:07:23.4057746Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `deferred-guides` | 1 | 273297167 | 0.255 | 2336 | 2026-10-21T03:25:32.0868303Z | 非管理 (0) | 証拠 JSON・PNG |
| `tidal-foam-body-morphology-20261015` | 1 | 269809053 | 0.251 | 2244 | 2026-10-22T20:38:34.0167865Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-events-20261019` | 1 | 268368812 | 0.25 | 351 | 2026-10-18T22:15:41.7773368Z | 非管理 (0) | 証拠 JSON・PNG |
| `instant-game-text-20261019` | 1 | 266360026 | 0.248 | 461 | 2026-10-18T20:10:53.5545178Z | 非管理 (0) | 証拠 JSON・PNG |
| `instant-game-sprite-20261019` | 1 | 265048747 | 0.247 | 497 | 2026-10-19T00:52:47.1991026Z | 非管理 (0) | 証拠 JSON・PNG |
| `ocean-cloud-edge-quality` | 1 | 262198350 | 0.244 | 2146 | 2026-10-21T04:07:15.8147001Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `shore-foam-rebuild-20261014` | 1 | 260396248 | 0.243 | 983 | 2026-10-22T02:37:35.1953230Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `llm-authoring-review-20261017` | 1 | 260004804 | 0.242 | 4028 | 2026-10-24T14:37:38.5814285Z | 非管理 (0) | Build出力・obj・bin／cache／録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `live-authoring-session-20261012` | 1 | 259630996 | 0.242 | 1478 | 2026-10-21T03:26:44.9320066Z | 非管理 (0) | 証拠 JSON・PNG |
| `tidal-foam-outline-optics-20261015` | 1 | 256598695 | 0.239 | 3872 | 2026-10-22T20:38:35.0078994Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `vfx-fire-foundation` | 1 | 255529081 | 0.238 | 5067 | 2026-10-21T04:07:23.1172979Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-surface-consistency` | 1 | 251679337 | 0.234 | 2442 | 2026-10-21T03:26:44.8775560Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `vfx-temporal-direct` | 1 | 246574518 | 0.23 | 5851 | 2026-10-21T04:07:23.3144172Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-geometry-detail` | 1 | 239576945 | 0.223 | 2939 | 2026-10-21T04:07:16.1631237Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `live-session-ui-20261012` | 1 | 239074928 | 0.223 | 372 | 2026-10-21T03:22:27.0251555Z | 非管理 (0) | 証拠 JSON・PNG |
| `ocean-foam-submersion` | 1 | 234640969 | 0.219 | 2280 | 2026-10-21T04:07:16.0811128Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-surf-packet` | 1 | 233212011 | 0.217 | 1052 | 2026-10-21T04:07:16.6413448Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-flow-20261019` | 1 | 229499721 | 0.214 | 282 | 2026-10-18T22:59:58.4975500Z | 非管理 (0) | 証拠 JSON・PNG |
| `static-probe-quality` | 1 | 227981492 | 0.212 | 1905 | 2026-10-21T03:27:21.3937673Z | 非管理 (0) | 証拠 JSON・PNG |
| `ocean-foam-relief` | 1 | 224873349 | 0.209 | 1089 | 2026-10-21T04:07:16.0590461Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-reference-production` | 1 | 224750905 | 0.209 | 2191 | 2026-10-21T04:07:16.3916661Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `w3` | 1 | 222626027 | 0.207 | 499 | 2026-10-21T01:20:39.4787155Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `live-cpu-authoring-20261012` | 1 | 222384352 | 0.207 | 1950 | 2026-10-21T03:26:37.1920966Z | 非管理 (0) | 証拠 JSON・PNG |
| `probe-depth-parallax` | 1 | 222122407 | 0.207 | 1064 | 2026-10-21T03:27:39.8541655Z | 非管理 (0) | 証拠 JSON・PNG |
| `gpu-frame-profile` | 1 | 218750133 | 0.204 | 368 | 2026-10-21T04:07:15.1797245Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-foam-motion` | 1 | 208123422 | 0.194 | 2458 | 2026-10-21T04:07:16.0250060Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-surf-foam-finish` | 1 | 204202705 | 0.19 | 1052 | 2026-10-21T04:07:16.5457778Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `vfx-campfire-reference` | 1 | 202842554 | 0.189 | 4432 | 2026-10-21T04:07:23.0895254Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-water-lighting` | 1 | 200714180 | 0.187 | 2157 | 2026-10-21T04:07:16.6914986Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-kit-20261019` | 1 | 199636074 | 0.186 | 252 | 2026-10-18T22:41:25.2041938Z | 非管理 (0) | 証拠 JSON・PNG |
| `instant-game-tween-20261019` | 1 | 199584444 | 0.186 | 316 | 2026-10-19T00:26:55.0372568Z | 非管理 (0) | 証拠 JSON・PNG |
| `screen-space-quality` | 1 | 194354132 | 0.181 | 2784 | 2026-10-21T03:27:11.1025893Z | 非管理 (0) | 証拠 JSON・PNG |
| `deferred-lighting` | 1 | 187985574 | 0.175 | 872 | 2026-10-21T03:27:41.3007587Z | 非管理 (0) | 証拠 JSON・PNG |
| `screen-effects` | 1 | 183244039 | 0.171 | 1374 | 2026-10-21T03:26:35.4755083Z | 非管理 (0) | 証拠 JSON・PNG |
| `material-lighting` | 1 | 181279915 | 0.169 | 1360 | 2026-10-21T01:20:37.5086922Z | 非管理 (0) | 証拠 JSON・PNG |
| `showcase-free-camera` | 1 | 181090061 | 0.169 | 1377 | 2026-10-21T03:27:10.8543904Z | 非管理 (0) | 証拠 JSON・PNG |
| `instant-game-g6-inventory-20261020` | 1 | 179406309 | 0.167 | 316 | 2026-10-20T12:43:21.1528584Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-lod` | 1 | 178468126 | 0.166 | 1482 | 2026-10-21T04:07:16.1878958Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `temporal-screen-effects` | 1 | 177602255 | 0.165 | 1272 | 2026-10-21T03:27:42.2845899Z | 非管理 (0) | 証拠 JSON・PNG |
| `shore-foam-quality-20261015` | 1 | 172372752 | 0.161 | 356 | 2026-10-22T02:37:34.9292973Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `shallow-water-sharing` | 1 | 171949822 | 0.16 | 1957 | 2026-10-21T01:20:38.7732627Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `physics-next` | 1 | 171373191 | 0.16 | 3992 | 2026-10-21T04:07:48.4372429Z | 混在 (2883) | worktree／独立clone（source・SDK・Build・cache・証拠を含む） |
| `cloud-volume-quality` | 1 | 170639701 | 0.159 | 740 | 2026-10-21T03:27:24.9380924Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-foam-appearance` | 1 | 169874481 | 0.158 | 760 | 2026-10-21T04:07:15.9487316Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-whitewater-refinement` | 1 | 169473337 | 0.158 | 1738 | 2026-10-21T04:07:16.8398435Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `probe-colour-and-placement` | 1 | 165609543 | 0.154 | 1339 | 2026-10-21T03:27:39.8016531Z | 非管理 (0) | 証拠 JSON・PNG |
| `ocean-foam-tail-shape` | 1 | 164041715 | 0.153 | 345 | 2026-10-21T04:07:16.1105553Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `render-shadow-probe` | 1 | 163138129 | 0.152 | 1220 | 2026-10-21T03:27:39.6681332Z | 非管理 (0) | 証拠 JSON・PNG |
| `ocean-continuous-crest` | 1 | 162793825 | 0.152 | 499 | 2026-10-21T04:07:15.8786990Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `probe-reflection-quality` | 1 | 161980120 | 0.151 | 1295 | 2026-10-21T03:12:31.2189331Z | 非管理 (0) | 証拠 JSON・PNG |
| `static-probe-visibility` | 1 | 156770142 | 0.146 | 1366 | 2026-10-21T03:27:39.5599968Z | 非管理 (0) | 証拠 JSON・PNG |
| `instant-game-camera-20261019` | 1 | 156672022 | 0.146 | 261 | 2026-10-19T00:12:51.2746050Z | 非管理 (0) | 証拠 JSON・PNG |
| `instant-game-animation-state-20261020` | 1 | 155336142 | 0.145 | 279 | 2026-10-20T09:39:25.9133503Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `deferred-pipeline` | 1 | 154162361 | 0.144 | 912 | 2026-10-21T03:24:34.6265042Z | 非管理 (0) | 証拠 JSON・PNG |
| `ocean-foam-strands` | 1 | 154119387 | 0.144 | 600 | 2026-10-21T04:07:16.0746095Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `lantern-trail-reuse-20261017` | 1 | 153242828 | 0.143 | 865 | 2026-10-18T09:38:30.0160864Z | 混在 (165) | worktree／独立clone（source・SDK・Build・cache・証拠を含む） |
| `vfx-magic-flight` | 1 | 151298264 | 0.141 | 2862 | 2026-10-21T04:07:23.2863945Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-g1-20261018` | 1 | 149915122 | 0.14 | 476 | 2026-10-18T14:53:37.1973984Z | 非管理 (0) | 証拠 JSON・PNG |
| `shader-sampling` | 1 | 148896999 | 0.139 | 1932 | 2026-10-21T03:27:09.4536022Z | 非管理 (0) | 証拠 JSON・PNG |
| `ocean-surface-temporal` | 1 | 148757829 | 0.139 | 2342 | 2026-10-21T03:25:06.3495502Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-solar-glint-quality` | 1 | 148544162 | 0.138 | 726 | 2026-10-21T04:07:16.4918023Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-foam-cohort` | 1 | 146895497 | 0.137 | 657 | 2026-10-21T04:07:15.9899616Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `session-integration-20261009` | 1 | 146122024 | 0.136 | 3369 | 2026-10-21T03:27:24.7413791Z | 非管理 (0) | 証拠 JSON・PNG／SDK 製品 |
| `vfx-hit-samples` | 1 | 145321939 | 0.135 | 4763 | 2026-10-21T04:07:23.2726386Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-audio-20261019` | 1 | 145051201 | 0.135 | 221 | 2026-10-18T21:32:15.9716448Z | 非管理 (0) | cache／証拠 JSON・PNG |
| `instant-game-animation-mixer-20261020` | 1 | 144583283 | 0.135 | 268 | 2026-10-20T09:20:47.8424883Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `vfx-v3` | 1 | 142844753 | 0.133 | 1973 | 2026-10-21T04:07:23.3542275Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `probe-shared-capture` | 1 | 140270835 | 0.131 | 1393 | 2026-10-21T03:27:39.8721642Z | 非管理 (0) | 証拠 JSON・PNG |
| `ocean-surface-components-20261012` | 1 | 139809675 | 0.13 | 657 | 2026-10-21T03:26:44.8300141Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `coastal-runup` | 1 | 138348606 | 0.129 | 459 | 2026-10-21T04:07:11.7519110Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `lantern-trail-gpu-view-20261017` | 1 | 137908659 | 0.128 | 1090 | 2026-10-21T03:26:59.8821195Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-crest-lighting` | 1 | 136645811 | 0.127 | 1277 | 2026-10-21T04:07:15.9086711Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-resource-components-20261012` | 1 | 134931601 | 0.126 | 207 | 2026-10-21T03:26:48.0257690Z | 非管理 (0) | 証拠 JSON・PNG |
| `reflection-hit-skip` | 1 | 133683083 | 0.125 | 1379 | 2026-10-21T01:20:38.4862002Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-wave-bands` | 1 | 131275884 | 0.122 | 1665 | 2026-10-09T11:12:01.1562792Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-input-replay-20261019` | 1 | 131168688 | 0.122 | 342 | 2026-10-18T18:51:36.3604913Z | 非管理 (0) | 証拠 JSON・PNG |
| `build-speed` | 1 | 131058604 | 0.122 | 233 | 2026-10-21T03:12:58.1614953Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `lightning-lab` | 1 | 130640059 | 0.122 | 2893 | 2026-10-21T04:07:15.3970074Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `shallow-water-appearance` | 1 | 130266212 | 0.121 | 1648 | 2026-10-21T01:20:38.7192547Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `foam-material-transport` | 1 | 128662957 | 0.12 | 1814 | 2026-10-21T03:25:06.2066184Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `live-color-shader-replacement-20261012` | 1 | 127949364 | 0.119 | 1121 | 2026-10-21T03:17:44.3729947Z | 非管理 (0) | 証拠 JSON・PNG |
| `screen-probe-hybrid` | 1 | 127911777 | 0.119 | 886 | 2026-10-21T03:22:37.1336150Z | 非管理 (0) | 証拠 JSON・PNG |
| `static-probe-scene-tuning` | 1 | 127591195 | 0.119 | 809 | 2026-10-21T03:12:52.2671745Z | 非管理 (0) | 証拠 JSON・PNG |
| `projected-ray-depth` | 1 | 125447609 | 0.117 | 945 | 2026-10-21T01:20:38.4716817Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-breaking-crest` | 1 | 124048257 | 0.116 | 744 | 2026-10-21T04:07:15.7636280Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `shadow-interpolation` | 1 | 122825389 | 0.114 | 638 | 2026-10-21T03:26:46.5099796Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-lod-filter` | 1 | 121640247 | 0.113 | 1102 | 2026-10-21T04:07:16.1683271Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-priority` | 1 | 121311721 | 0.113 | 2367 | 2026-10-21T03:26:58.4153942Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `tidal-quality` | 1 | 120968390 | 0.113 | 702 | 2026-10-21T04:07:23.0083217Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `render-composition` | 1 | 119715751 | 0.111 | 396 | 2026-10-21T03:22:59.3899882Z | 非管理 (0) | 証拠 JSON・PNG |
| `static-probe-asset` | 1 | 119566159 | 0.111 | 542 | 2026-10-21T03:27:39.5399959Z | 非管理 (0) | 証拠 JSON・PNG |
| `render-shadow-projection` | 1 | 119523013 | 0.111 | 632 | 2026-10-21T03:27:39.6871334Z | 非管理 (0) | 証拠 JSON・PNG |
| `visible-sun` | 1 | 117179626 | 0.109 | 491 | 2026-10-21T04:07:23.3683280Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `gpu-conditional` | 1 | 116876097 | 0.109 | 1111 | 2026-10-21T01:20:37.3469151Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-waterline-edge` | 1 | 116481118 | 0.108 | 233 | 2026-10-21T04:07:16.7425200Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-flipbook-20261019` | 1 | 114900638 | 0.107 | 233 | 2026-10-19T01:08:29.8359578Z | 非管理 (0) | 証拠 JSON・PNG |
| `foam-material-deformation` | 1 | 113860774 | 0.106 | 1399 | 2026-10-21T03:20:33.7818744Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-whitewater-shore` | 1 | 113858157 | 0.106 | 292 | 2026-10-21T04:07:16.8729193Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `rendering-expansion` | 1 | 113566990 | 0.106 | 538 | 2026-10-21T03:27:16.4902012Z | 非管理 (0) | 証拠 JSON・PNG |
| `ocean-quality-q1` | 1 | 111124709 | 0.103 | 475 | 2026-10-21T04:07:16.2280749Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `diagnostics` | 1 | 110858495 | 0.103 | 359 | 2026-10-21T03:27:24.6817713Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-crest-breakup` | 1 | 107082406 | 0.1 | 261 | 2026-10-21T04:07:15.9006432Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `surface-data` | 1 | 105927934 | 0.099 | 1341 | 2026-10-21T03:26:47.2677565Z | 非管理 (0) | 証拠 JSON・PNG |
| `line-renderer` | 1 | 105345181 | 0.098 | 2020 | 2026-10-21T04:07:15.4060356Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `deferred-gbuffer` | 1 | 105149981 | 0.098 | 567 | 2026-10-21T03:26:33.3397856Z | 非管理 (0) | 証拠 JSON・PNG |
| `project-cli` | 1 | 101668738 | 0.095 | 480 | 2026-10-21T03:27:41.2817553Z | 非管理 (0) | 証拠 JSON・PNG |
| `physics-mutable-controller` | 1 | 99559550 | 0.093 | 391 | 2026-10-19T10:23:10.1540777Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `instant-game-sampler-20261019` | 1 | 98345944 | 0.092 | 274 | 2026-10-18T16:00:35.8986006Z | 非管理 (0) | 証拠 JSON・PNG |
| `ocean-foam-micro-clusters` | 1 | 97193366 | 0.091 | 199 | 2026-10-21T04:07:16.0180601Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `static-specular-probe` | 1 | 97023706 | 0.09 | 358 | 2026-10-21T03:27:39.9594800Z | 非管理 (0) | 証拠 JSON・PNG |
| `volume-fog` | 1 | 96265637 | 0.09 | 361 | 2026-10-21T03:27:39.9744798Z | 非管理 (0) | 証拠 JSON・PNG |
| `tidal-foam-temporal-quality-20261015` | 1 | 94191715 | 0.088 | 964 | 2026-10-22T20:38:35.2983290Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `ocean-shore-wash` | 1 | 90142015 | 0.084 | 287 | 2026-10-21T04:07:16.4717639Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `water-surface` | 1 | 89667404 | 0.084 | 831 | 2026-10-21T03:27:26.7594104Z | 非管理 (0) | 証拠 JSON・PNG |
| `ocean-cloud-reconstruction` | 1 | 88893529 | 0.083 | 678 | 2026-10-21T04:07:15.8255235Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-foam-source-rim` | 1 | 87034289 | 0.081 | 318 | 2026-10-21T04:07:16.0711041Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `live-structural-iteration-20261012` | 1 | 84999968 | 0.079 | 828 | 2026-10-21T03:17:44.2267759Z | 非管理 (0) | 証拠 JSON・PNG |
| `vfx-lightning-commit` | 1 | 84307929 | 0.079 | 2520 | 2026-10-21T03:12:26.8165040Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `shader-authoring` | 1 | 83879882 | 0.078 | 344 | 2026-10-21T01:20:38.6607288Z | 非管理 (0) | 証拠 JSON・PNG |
| `temporal-rendering` | 1 | 83711072 | 0.078 | 650 | 2026-10-21T03:27:42.3025961Z | 非管理 (0) | 証拠 JSON・PNG |
| `physics-mutable-development` | 1 | 83420739 | 0.078 | 246 | 2026-10-21T03:13:26.0593871Z | 非管理 (0) | 証拠 JSON・PNG |
| `physical-atmosphere` | 1 | 81355169 | 0.076 | 1264 | 2026-10-21T04:07:16.8764266Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `static-diffuse-probe` | 1 | 80757299 | 0.075 | 262 | 2026-10-21T01:20:39.0681000Z | 非管理 (0) | 証拠 JSON・PNG |
| `foam-detail-q3` | 1 | 79267837 | 0.074 | 244 | 2026-10-21T04:07:15.1086320Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-clear-day` | 1 | 78601239 | 0.073 | 892 | 2026-10-21T04:07:15.7755627Z | 非管理 (0) | 証拠 JSON・PNG |
| `vfx-fire-quality` | 1 | 77936855 | 0.073 | 2202 | 2026-10-21T04:07:23.1698983Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `coast-material-fields` | 1 | 75893639 | 0.071 | 821 | 2026-10-21T03:27:24.9780941Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `w1` | 1 | 72756404 | 0.068 | 126 | 2026-10-01T00:24:44.3871343Z | 非管理 (0) | 証拠 JSON・PNG |
| `live-cook-dependency-20261012` | 1 | 72215911 | 0.067 | 785 | 2026-10-21T03:20:25.1507313Z | 非管理 (0) | 証拠 JSON・PNG |
| `ocean-shore-layer-quality` | 1 | 71789610 | 0.067 | 673 | 2026-10-21T04:07:16.4292002Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `instant-game-g1-20261019` | 1 | 68410753 | 0.064 | 212 | 2026-10-18T15:22:56.3730662Z | 非管理 (0) | 証拠 JSON・PNG |
| `surface-lighting-residuals` | 1 | 68221581 | 0.064 | 514 | 2026-10-21T03:27:39.3543528Z | 非管理 (0) | 証拠 JSON・PNG |
| `render-history` | 1 | 67661211 | 0.063 | 712 | 2026-10-21T03:25:35.4762978Z | 非管理 (0) | 証拠 JSON・PNG |
| `screen-reflection-quality` | 1 | 65062203 | 0.061 | 723 | 2026-10-21T03:27:39.3683521Z | 非管理 (0) | 証拠 JSON・PNG |
| `dynamic-probe-update` | 1 | 64959228 | 0.06 | 376 | 2026-10-21T03:26:18.0842443Z | 非管理 (0) | 証拠 JSON・PNG |
| `tidal-cove` | 1 | 62836180 | 0.059 | 490 | 2026-10-21T03:20:25.4958146Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `llm-collect-game-20261017` | 1 | 62174107 | 0.058 | 1094 | 2026-10-21T03:27:39.4568637Z | 非管理 (0) | 証拠 JSON・PNG |
| `atmosphere-volume-performance` | 1 | 61555215 | 0.057 | 1202 | 2026-10-07T06:13:13.4200228Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-component-library-20261012` | 1 | 61287623 | 0.057 | 87 | 2026-10-21T03:27:21.7033366Z | 非管理 (0) | 証拠 JSON・PNG |
| `w2` | 1 | 59599895 | 0.056 | 76 | 2026-10-01T01:06:17.0266569Z | 非管理 (0) | 証拠 JSON・PNG |
| `vfx-slash-lab` | 1 | 59502549 | 0.055 | 694 | 2026-10-21T04:07:23.3044109Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `vfx-commit` | 1 | 59331732 | 0.055 | 2472 | 2026-10-21T03:12:26.0995057Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG／SDK 製品 |
| `physics-mutable` | 1 | 57863116 | 0.054 | 135 | 2026-10-21T04:07:48.6635728Z | 非管理 (0) | 証拠 JSON・PNG |
| `ocean-foam-edge-time` | 1 | 57520178 | 0.054 | 166 | 2026-10-21T04:07:16.0050416Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `compute-ocean` | 1 | 57097332 | 0.053 | 489 | 2026-10-21T03:27:26.6859041Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `screen-reflection-temporal` | 1 | 54962430 | 0.051 | 463 | 2026-10-21T03:26:58.3538741Z | 非管理 (0) | 証拠 JSON・PNG |
| `coastal-air` | 1 | 54604090 | 0.051 | 272 | 2026-10-21T03:27:19.9770652Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `screen-reflection-ggx` | 1 | 54345372 | 0.051 | 325 | 2026-10-21T03:26:58.3903921Z | 非管理 (0) | 証拠 JSON・PNG |
| `coastal-air-performance` | 1 | 53879473 | 0.05 | 316 | 2026-10-21T03:26:46.1264029Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `shore-foam-fullshore-20261015` | 1 | 50878650 | 0.047 | 119 | 2026-10-22T02:37:34.8721251Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-crest-roll` | 1 | 50676883 | 0.047 | 110 | 2026-10-21T04:07:15.9216892Z | 非管理 (0) | Build出力・obj・bin／録画 GIF・ndjson／証拠 JSON・PNG |
| `vfx-trail-lab` | 1 | 46199686 | 0.043 | 1224 | 2026-10-21T04:07:23.3310373Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `ocean-foam-edge-quality` | 1 | 46196083 | 0.043 | 176 | 2026-10-21T04:07:15.9974986Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `pr34-integration-20261017` | 1 | 44331861 | 0.041 | 286 | 2026-10-21T14:37:37.3329770Z | 非管理 (0) | 証拠 JSON・PNG |
| `surface-lighting-authoring` | 1 | 43604438 | 0.041 | 234 | 2026-10-21T03:12:52.5846594Z | 非管理 (0) | 証拠 JSON・PNG |
| `graphics-showcase` | 1 | 42982337 | 0.04 | 1191 | 2026-10-21T03:26:05.4373620Z | 非管理 (0) | 証拠 JSON・PNG |
| `nsight-cli` | 1 | 37668315 | 0.035 | 290 | 2026-10-21T03:15:58.4404071Z | 非管理 (0) | 証拠 JSON・PNG |
| `dynamic-probe-hitch` | 1 | 34223210 | 0.032 | 192 | 2026-10-21T03:25:30.9870764Z | 非管理 (0) | 証拠 JSON・PNG |
| `ocean-elevated-camera` | 1 | 32407292 | 0.03 | 298 | 2026-10-21T04:07:15.9251954Z | 非管理 (0) | 証拠 JSON・PNG |
| `dynamic-gi-runtime` | 1 | 31028539 | 0.029 | 190 | 2026-10-21T03:12:58.8619301Z | 非管理 (0) | 証拠 JSON・PNG |
| `blender-ayu-20261018` | 1 | 30663015 | 0.029 | 11 | 2026-10-18T00:32:09.7966465Z | 非管理 (0) | 証拠 JSON・PNG |
| `physics-foundation` | 1 | 28486995 | 0.027 | 90 | 2026-10-03T10:10:48.7170959Z | 非管理 (0) | 証拠 JSON・PNG |
| `live-render` | 1 | 27937039 | 0.026 | 136 | 2026-10-05T07:31:44.3883377Z | 非管理 (0) | 証拠 JSON・PNG |
| `meat-etw-pkgs` | 1 | 27043468 | 0.025 | 230 | 2026-10-15T13:50:34.5052538Z | 非管理 (0) | 証拠 JSON・PNG |
| `build-startup` | 1 | 26365242 | 0.025 | 846 | 2026-10-05T05:29:57.8012175Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `llm-authoring-fix-20261017` | 1 | 23327487 | 0.022 | 94 | 2026-10-24T14:37:38.2344692Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `atmosphere-residual` | 1 | 19805066 | 0.018 | 613 | 2026-10-07T10:59:46.8086964Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `reflection-source-cost` | 1 | 19669412 | 0.018 | 245 | 2026-10-21T03:12:31.7550249Z | 非管理 (0) | 証拠 JSON・PNG |
| `river-habits-20261018` | 1 | 17979816 | 0.017 | 22 | 2026-10-18T09:41:17.4940139Z | 非管理 (0) | 証拠 JSON・PNG |
| `renderer-startup` | 1 | 15602985 | 0.015 | 57 | 2026-10-05T06:08:49.9174553Z | 非管理 (0) | 証拠 JSON・PNG |
| `owned-closure-capacity` | 1 | 15472497 | 0.014 | 69 | 2026-10-21T03:27:22.6716144Z | 非管理 (0) | 証拠 JSON・PNG |
| `shadow-aliasing` | 1 | 14141950 | 0.013 | 147 | 2026-10-08T13:51:02.7662199Z | 非管理 (0) | 録画 GIF・ndjson／証拠 JSON・PNG |
| `gpu-water-optimization` | 1 | 13782797 | 0.013 | 36 | 2026-10-21T01:20:37.3719215Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `day1` | 1 | 13228838 | 0.012 | 43 | 2026-09-30T14:23:43.2191908Z | 非管理 (0) | 証拠 JSON・PNG |
| `controller-snapshot-v1` | 1 | 12397473 | 0.012 | 1276 | 2026-10-05T10:27:56.5503351Z | 非管理 (0) | 証拠 JSON・PNG |
| `shore-foam-refine-20261015` | 1 | 11777503 | 0.011 | 29 | 2026-10-22T02:37:35.2159597Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `engine-branch-consolidation` | 1 | 9022794 | 0.008 | 310 | 2026-10-25T01:57:49.1570970Z | 非管理 (0) | 証拠 JSON・PNG |
| `river-minimal-20261018` | 1 | 8899435 | 0.008 | 11 | 2026-10-18T08:55:42.2320993Z | 非管理 (0) | 証拠 JSON・PNG |
| `river-movement-20261018` | 1 | 8789739 | 0.008 | 8 | 2026-10-18T09:14:52.7478226Z | 非管理 (0) | 証拠 JSON・PNG |
| `pr2-integration-20261017` | 1 | 7798396 | 0.007 | 44 | 2026-10-21T01:20:38.3220067Z | 非管理 (0) | 証拠 JSON・PNG |
| `learning-walk` | 1 | 7650049 | 0.007 | 133 | 2026-10-21T04:07:48.6655778Z | 非管理 (0) | 証拠 JSON・PNG |
| `rendering-main-integration` | 1 | 7304770 | 0.007 | 477 | 2026-10-08T06:59:28.3091513Z | 非管理 (0) | 証拠 JSON・PNG |
| `skeletal-play` | 1 | 6259709 | 0.006 | 31 | 2026-10-20T09:02:28.4216988Z | 非管理 (0) | 証拠 JSON・PNG |
| `g5-sdk-play` | 1 | 3677037 | 0.003 | 24 | 2026-10-20T10:28:54.3510072Z | 非管理 (0) | 証拠 JSON・PNG |
| `animation-state-play` | 1 | 3677034 | 0.003 | 24 | 2026-10-20T09:42:55.7243403Z | 非管理 (0) | 証拠 JSON・PNG |
| `g6-sdk-play` | 1 | 3554674 | 0.003 | 33 | 2026-10-20T15:16:02.2782987Z | 非管理 (0) | 証拠 JSON・PNG |
| `dialogue-play` | 1 | 3554673 | 0.003 | 33 | 2026-10-20T14:18:27.9671016Z | 非管理 (0) | 証拠 JSON・PNG |
| `inventory-play` | 1 | 3168049 | 0.003 | 32 | 2026-10-20T12:42:52.1484616Z | 非管理 (0) | 証拠 JSON・PNG |
| `shore-foam-full-coverage-20261015` | 1 | 3006240 | 0.003 | 18 | 2026-10-22T02:37:34.8483503Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `spawn-wave-play` | 1 | 2789725 | 0.003 | 28 | 2026-10-20T11:56:55.9241318Z | 非管理 (0) | 証拠 JSON・PNG |
| `g4-sdk-play` | 1 | 2780401 | 0.003 | 18 | 2026-10-20T07:47:55.5791471Z | 非管理 (0) | 証拠 JSON・PNG |
| `combat-play` | 1 | 2557520 | 0.002 | 27 | 2026-10-20T11:24:18.2772027Z | 非管理 (0) | 証拠 JSON・PNG |
| `gpu-water-speed` | 1 | 2125030 | 0.002 | 12 | 2026-10-16T01:14:00.4180915Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `navigation-npc-play` | 1 | 1882938 | 0.002 | 22 | 2026-10-20T10:54:05.1751687Z | 非管理 (0) | 証拠 JSON・PNG |
| `ocean-foam-mesh-cpu` | 1 | 1296789 | 0.001 | 42 | 2026-10-11T06:06:10.1797073Z | 非管理 (0) | 証拠 JSON・PNG |
| `physics-controller-load` | 1 | 1183109 | 0.001 | 11 | 2026-10-05T14:54:07.1609746Z | 非管理 (0) | 証拠 JSON・PNG |
| `reload-crosshost-observation-20261001-113544` | 1 | 1026477 | 0.001 | 2 | 2026-10-01T11:40:29.0971450Z | 非管理 (0) | 証拠 JSON・PNG |
| `physics-coupled-contact-jobs` | 1 | 861899 | 0.001 | 11 | 2026-10-08T17:58:23.6086011Z | 非管理 (0) | 証拠 JSON・PNG |
| `maintenance` | 1 | 858093 | 0.001 | 6 | 2026-10-04T12:30:42.9770365Z | 非管理 (0) | 証拠 JSON・PNG |
| `ragdoll-coupled-position` | 1 | 851541 | 0.001 | 28 | 2026-10-08T17:58:25.9795461Z | 非管理 (0) | 証拠 JSON・PNG |
| `physics-cost-diagnosis` | 1 | 789724 | 0.001 | 9 | 2026-10-08T17:58:23.2117420Z | 非管理 (0) | 証拠 JSON・PNG |
| `pr3-host-review-20261017` | 1 | 778529 | 0.001 | 37 | 2026-10-21T14:37:37.2677378Z | 非管理 (0) | Build出力・obj・bin／証拠 JSON・PNG |
| `vfx-integration-20261009` | 1 | 721478 | 0.001 | 38 | 2026-10-08T15:53:28.2676526Z | 非管理 (0) | 証拠 JSON・PNG |
| `physics-preparation-cost` | 1 | 704089 | 0.001 | 13 | 2026-10-08T17:58:25.2809028Z | 非管理 (0) | 証拠 JSON・PNG |
| `physics-large-world` | 1 | 614811 | 0.001 | 19 | 2026-10-08T17:58:24.9357974Z | 非管理 (0) | 証拠 JSON・PNG |
| `physics-deferred-snapshots` | 1 | 568947 | 0.001 | 10 | 2026-10-08T17:58:24.1875438Z | 非管理 (0) | 証拠 JSON・PNG |
| `gif-untrack-20261025` | 1 | 487091 | 0 | 5 | 2026-10-25T02:09:51.1931254Z | 非管理 (0) | 証拠 JSON・PNG |
| `ragdoll-ecs-solver-followup` | 1 | 475232 | 0 | 24 | 2026-10-08T17:58:26.6567136Z | 非管理 (0) | 証拠 JSON・PNG |
| `physics-coupled-solve-cost` | 1 | 451742 | 0 | 10 | 2026-10-08T17:58:23.9630999Z | 非管理 (0) | 証拠 JSON・PNG |
| `ragdoll-tick-memory` | 1 | 288408 | 0 | 13 | 2026-10-08T17:58:27.1875792Z | 非管理 (0) | 証拠 JSON・PNG |
| `webgpu-feasibility-20261010` | 1 | 256099 | 0 | 17 | 2026-10-10T10:20:54.9066052Z | 非管理 (0) | 証拠 JSON・PNG |
| `ragdoll-small-kernels` | 1 | 182598 | 0 | 12 | 2026-10-08T17:58:26.9283445Z | 非管理 (0) | 証拠 JSON・PNG |
| `(root files)` | 0 | 152648 | 0 | 84 | 2026-10-25T02:25:48.0284658Z | 非管理 (0) | 証拠 JSON・PNG |
| `maintenance-web-scene-20261021` | 1 | 142097 | 0 | 10 | 2026-10-21T02:23:32.2161524Z | 非管理 (0) | 証拠 JSON・PNG |
| `main-integration-20261011` | 1 | 105148 | 0 | 11 | 2026-10-11T00:47:49.6617620Z | 非管理 (0) | 証拠 JSON・PNG |
| `coastal-reference-quality-20261012` | 1 | 94565 | 0 | 2 | 2026-10-12T14:42:14.8416532Z | 非管理 (0) | その他 |
| `vfx-appearance-shape` | 1 | 58125 | 0 | 2 | 2026-10-09T01:57:37.2262083Z | 非管理 (0) | その他 |
| `maintenance-20261021` | 1 | 41316 | 0 | 3 | 2026-10-20T23:39:01.8952258Z | 非管理 (0) | 証拠 JSON・PNG |
| `ocean-reference-quality` | 1 | 36784 | 0 | 3 | 2026-10-08T06:31:22.5680791Z | 非管理 (0) | 証拠 JSON・PNG |
| `camera-heightfield-lattice` | 1 | 26359 | 0 | 3 | 2026-10-16T01:13:53.0964980Z | 非管理 (0) | その他 |
| `ocean-quality-followup` | 1 | 24104 | 0 | 3 | 2026-10-09T06:52:07.3353112Z | 非管理 (0) | その他 |
| `water-optical-term-reuse` | 1 | 17854 | 0 | 4 | 2026-10-16T01:13:57.5734243Z | 非管理 (0) | その他 |
| `lens-psf` | 1 | 17623 | 0 | 2 | 2026-10-16T01:13:58.3851274Z | 非管理 (0) | その他 |
| `ocean-foam-tail` | 1 | 17261 | 0 | 4 | 2026-10-10T04:04:17.8649028Z | 非管理 (0) | 証拠 JSON・PNG |
| `fine-wave-time-quality` | 1 | 14914 | 0 | 3 | 2026-10-16T01:13:53.1196675Z | 非管理 (0) | その他 |
| `ai-sample-registration` | 1 | 523 | 0 | 1 | 2026-10-09T08:24:23.6365653Z | 非管理 (0) | 証拠 JSON・PNG |
| `lod-crossfade-play` | 1 | 0 | 0 | 0 | 2026-10-22T15:46:31.1514088Z | 非管理 (0) | その他 |
| `nature-terrain-play` | 1 | 0 | 0 | 0 | 2026-10-24T02:03:46.6309427Z | 非管理 (0) | その他 |
| `w4` | 1 | 0 | 0 | 0 | 2026-10-03T02:05:31.4417310Z | 非管理 (0) | その他 |
| `w7` | 1 | 0 | 0 | 0 | 2026-10-03T02:05:31.4612889Z | 非管理 (0) | その他 |
| `nature-grass-quality-play` | 1 | 0 | 0 | 0 | 2026-10-24T20:14:06.1182428Z | 非管理 (0) | その他 |
| `web-surface-play` | 1 | 0 | 0 | 0 | 2026-10-21T03:51:38.9046846Z | 非管理 (0) | その他 |
| `projected-view-depth` | 1 | 0 | 0 | 0 | 2026-10-08T23:33:05.3387618Z | 非管理 (0) | その他 |
| `ssgi-hiz-play` | 1 | 0 | 0 | 0 | 2026-10-23T02:38:04.5870442Z | 非管理 (0) | その他 |
| `gpu-projection-depth` | 1 | 0 | 0 | 0 | 2026-10-08T23:31:54.3855611Z | 非管理 (0) | その他 |
| `ssgi-motion-play` | 1 | 0 | 0 | 0 | 2026-10-23T01:48:17.7633493Z | 非管理 (0) | その他 |
| `ssgi-play` | 1 | 0 | 0 | 0 | 2026-10-22T18:36:11.3528932Z | 非管理 (0) | その他 |
| `ssgi-temporal-play` | 1 | 0 | 0 | 0 | 2026-10-22T23:34:26.0410028Z | 非管理 (0) | その他 |

## 将来の整理候補と根拠（今回は削除しない）

- `worktrees/*`、`physics-next/worktree`、`graphics-showcase-main/source`：worktree全体は削除対象にしない。内部の `.cache`・`bin`・`obj`・`.build` は固定source・tool・packageが揃えば再生成できるが、未commit変更や唯一の製品・失敗原本と分け、使用中でないことを確認する。
- `binary-sdk`・SDK exportや各runのBuild出力：固定入力から再生成できる世代は整理候補。完成SDKはゲームのpin・manifest・配布先との参照を先に確認する。今回の未完成 `EngineSdk-consolidation-v2` も保持した。
- cache・中間生成物：復元可能なpackage/tool取得元と固定versionを確認してから整理する。Slang配布ZIP欠落で今回SDKが停止したため、compiler実体があるだけで配布archiveまで再現可能とは扱わない。
- GIF・producer ndjson：解析後、要約JSON・代表画像・必要な失敗原本が残り、進捗文書の参照を整理できるものは将来の候補。Git管理GIFは履歴と参照の扱いを別途決める。
- JSON・PNG：証拠の最小集合を優先して保持する。拡張子や古さ・容量だけで重複や不要と断定せず、失敗原本・未受理の品質・測定条件を保つ。

上位50以外の深さ2フォルダも機械可読の全件に保存した。再生成可能性は候補の根拠であり、削除の実行許可ではない。
