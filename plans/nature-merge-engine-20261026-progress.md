# natureへのengine取り込み（2026-10-26）

[作業指示](nature-merge-engine-20261026-workorder.md)に従う。作業branchは`codex/nature-quality`、場所は`artifacts/worktrees/nature`。
**2026-10-28にWindows CoreCLRの生成・Build・実行と近遠6camera／短い移動の確認を完了。写実画質と全frame 60FPSは引き続き未受理。**

## mergeと保持判断

- merge commit：`381d5c6a0b0fd73e94326274a37eabf511e9ff9b`。
- 親はnature `600da37fbdb854fd0ccd847a081065225528a958`、engine `3fd19009fa1e77b38f30560712338265a102d270`。`git merge --no-commit engine`で内容を確認してからcommitし、rebaseなし。
- 衝突ファイルは0。`AGENTS.md`と`eng/export-binary-sdk.ps1`は自動mergeされた。
- `AGENTS.md`はengine版を基準に、自然の現在地1行だけnatureのv3版を保持。他の節・行はengine版との差分0。
- `plans/history/nature.md`、`plans/nature-*`、`spec/nature-*`、`assets/showcase/nature-tree-quality*`は取り込み前natureからの差分0。v3の追記・Sampleを保持した。
- 共通exporterはengineの新しいSDK文書・検査・source非配布等を維持し、natureのv3生成wrapperとpresetコピーの2行も保持。片側への全面置換はしていない。
- commitは通常hook経路、日本語・指定の`Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`付き。

## 公開SDKへのv3追加

証拠root：`artifacts/nature-merge-engine-20261026/run-082808/`（以下の相対pathの基点）。

`artifacts/engine-sdk/current.json`の公開id `20261025-230601-3fd1900`、commit `3fd1900`を使用。
元manifest SHA256は`af1a20322ed04e3abd079159d889c19b52b1eeacb37e5b309469fb105a89074c`。
公開SDKのDLLと生成・Build wrapperを読み取りで再利用し、`sdk/`へv3作者presetだけを追加した。エンジンsourceのCompile・直接参照はしていない。

追加修正はv3専用`eng/export-nature-tree-quality-v3-sdk.ps1`。
旧SDKにある任意の`sources/`を保持し、新engineのsource snapshot非配布SDKにも対応するよう、コピーを存在時のみにした。
provenanceはsourceの有無を記録する。Sample C#、Mesh、Shader宣言、検査・予算・baselineは変更していない。

SDK検査成功：既存1,466 payloadをhash確認して保持、v3の15fileを追加、計1,481 payload／33profile、sourcesなし。
新manifest SHA256は`3866815d198585f9c1ba713bb2875cb380bdc346c18bf5145343a840a662f96e`。
証拠は`published-engine.json`、`sdk.provenance.json`、`sdk-summary.json`、`sdk-export.log`。
これは配布payloadの検査であり、新engineでのゲームBuild・描画成功を意味しない。

## 2026-10-26時点の排他待ちと確認計画

着手前に`codex exec`／`dotnet`／`MSBuild`、ゲーム・Pythonプロセスと`nvidia-smi`を確認した。
他セッションのミニゲーム校正はm2からm3へ進み、Build処理を観測。
MLRagdollTestの`d009_train.py --torch-device cuda`（PID 21852）と別の評価描画も動作している。
親のないMSBuild再利用nodeはCPU差分0の待機サーバーと区別した。他セッションのprocessは停止していない。
作業指示§4とAGENTSの排他規則に従い、今回のゲームBuild・GPU描画はまだ開始していない。
観測は`busy-before-verification.json`／`resource-wait.jsonl`へ保存し、生ログはcommitしない。

空き後の手順はローカル証拠rootの`run-validation.ps1`へ用意した。
他のBuild・CUDA学習／評価・ミニゲームexecがなくなったことを2回確認してから、
`eng/verify-nature-tree-quality-v3-sdk.ps1 -Runtimes CoreCLR`で生成・Build・Host31／Scene111条件とWindows self-testを実行する。
新予算で拒否された場合は予算を緩めず、失敗原本を残してSampleの公開宣言で対応可能か判断する。

続けて生成ゲームの作者C#と配布DLLのみを使う`review/Program.cs`をBuildし、旧v3の`matched-finite/current/`と同じ6camera、1920×1080、露出1、Tick0、HistoryなしでCaptureする。
near／farに加え7m近接・側面・中景と24Presentの短い横移動／風を確認し、条件・回収を`matched/conditions.json`へ残す。
旧v3のnear／far／7m近接画像は再閲覧済みで、card面・穴・尖端・草proxyの既知問題を維持。
新画像は未生成のため、merge前後の見た目の一致や画質受理は宣言しない。

Sample C#変更なしのためNativeAOT／WASM／Chromeは今回対象外。今後Sample側のコード変更が必要になれば作業指示の条件どおり追加する。
全suite・他OS／GPU・長期60FPSの確認も実施していない。

## 作業場所と保存

pushなし、`artifacts/worktrees/engine`のファイル変更なし、root checkoutのbranch切替なし。
root checkoutは開始時`codex/tidal-foam-texture`、engineは`3fd1900`のまま。
新しいworktree・subst driveは作っていない。既存の`V:`割当は変更しない。
作業指示書`plans/nature-merge-engine-20261026-workorder.md`は開始時から未追跡で、そのまま保持・stageしない。
SDK／製品／cache／GIF／生計測／待機ログはcommit対象に含めない。

## 2026-10-27 再開時の排他待ち

ユーザーの再開指示を受け、`codex/nature-quality`の状態と待機スクリプト、旧v3画像・撮影条件を再確認した。
`artifacts/worktrees/engine`は進んでいたが、今回の対象はmerge済みの`3fd1900`とその公開SDKを固定している。
他セッションの`d009_train.py --torch-device cuda`（PID 2668）はRTX 4070 Laptop GPUを保持して実行中だった。
8秒間のCPU時間は約3.53秒増加し、`nvidia-smi pmon`でもGPU演算を観測した。単に終了済みの待機processとは扱えない。
6つの学習環境processも存在した。これらのprocessの停止や変更はしていない。

指定の`run-validation.ps1`を起動し、空きを待った。今回のCoreCLR生成・Build・実行、180 Present、6camera・短い移動のCaptureは**未開始**で、結果画像も未生成。
旧画像の再確認は新旧比較の完了を意味しない。GPUの利用が終わった後、スクリプトを再開し、結果と目視比較をこの文書へ追記する。
予算・検査・Sample C#の変更はない。push・既存engine作業フォルダ変更・root branch切替・新規subst作成もない。

## 2026-10-28 CoreCLR検証と画像比較

開始前に別の`codex exec`、`dotnet`／`MSBuild`／`slangc`、Python CUDA演算がないことをprocess一覧と`nvidia-smi`で確認した。GPUに表示された他のprocessはWindows／通常のデスクトップであり、Python CUDAはなかった。
`run-validation.ps1`から`eng/verify-nature-tree-quality-v3-sdk.ps1 -Runtimes CoreCLR`を実行。固定公開SDK `3fd1900`＋v3 presetを、sourceなし・新規package／CLI cacheから生成・Build・実行した。
Buildは警告0・エラー0、Host 31／Scene 111条件成功、gameのC# 9file・Engine ProjectReference 0・7配布DLL参照を確認。予算による拒否は発生せず、Sample C#・予算・検査・baselineの変更はない。

RTX 4070 Laptop GPUでWindows self-testは180 Present成功。renderer 544生成／544回収、presenter 23／23、handle 9／9、通常readback 0。草の配置・選別、風と影、無効候補での旧状態保持も検証scriptの条件を通過した。`consumer/report.json`、`consumer/CoreCLR-verification.json`、`consumer/CoreCLR-verification.json.scene.json`、`windows/CoreCLR/window.json`を証拠rootに保存した。

撮影補助projectの初回Buildは、生成ゲームで使う`AllowUnsafeBlocks`が補助projectに欠け、`CS0227`で失敗した。失敗原本`review-build.log`は保持。補助projectとローカルの撮影scriptに同じ設定を加え、補助projectのみ再Buildして警告0・エラー0となった。検証対象のgame、engine、判定値は変更していない。指定script全体の初回終了コードはこの補助Build失敗により1であり、その後の補助Build・撮影を個別に再開した。成功済みのCoreCLR検証を再実行していない。

同じRTX・CoreCLR、1920×1080、露出1、Tick0、Historyなしで、旧`matched-finite/current/`と同じcamera／樹木28・座標を使用。6cameraの形・葉房・草・陰影を旧画像とそれぞれ目視比較し、変更点は見つからなかった。PNGのSHA256も6組すべて同一であり、差の原因調査は不要。camera座標・角度・対象樹木・草／樹木pixel数も旧記録と一致した。これは対象条件での一致であり、他camera／環境での全画素一致や写実品質の受理を意味しない。

今回の各画像（基点は`artifacts/nature-merge-engine-20261026/run-082808/`）：

| camera | 今回の画像 |
|---|---|
| near | [matched/near.png](../artifacts/nature-merge-engine-20261026/run-082808/matched/near.png) |
| middle | [matched/middle.png](../artifacts/nature-merge-engine-20261026/run-082808/matched/middle.png) |
| far | [matched/far.png](../artifacts/nature-merge-engine-20261026/run-082808/matched/far.png) |
| window-move | [matched/window-move.png](../artifacts/nature-merge-engine-20261026/run-082808/matched/window-move.png) |
| tree-close | [matched/tree-close.png](../artifacts/nature-merge-engine-20261026/run-082808/matched/tree-close.png) |
| tree-side | [matched/tree-side.png](../artifacts/nature-merge-engine-20261026/run-082808/matched/tree-side.png) |

短い横移動と風は24 Presentし、途中`matched/move-00.png`／`move-06.png`／`move-12.png`／`move-18.png`を旧v3とそれぞれ目視比較、4組とも同一hash。連続録画や全frameの時間品質検査ではない。撮影renderer 542生成／542回収、handle 9／9。各画像hashと条件の照合は`comparison-summary.json`、実撮影条件は`matched/conditions.json`。

近景の広いcard面・尖端・穴と上部の疎らさ、草proxy・根元反復、subpixel／時間品質の既知課題は残る。NativeAOT／WASM／Chrome、他OS／GPU、長期性能・全frame 60FPSは今回未確認。新規substは作成せず、既存`V:`は変更していない。push・engine作業フォルダ変更・root checkoutのbranch切替は行っていない。
