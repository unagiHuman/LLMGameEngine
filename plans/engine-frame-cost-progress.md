# 1 frame の費用：区切り1

2026-11-13。`origin/engine` `c094604` から `codex/frame-cost` を作成。開始時 `codex/60fps-default` は clean。GPU1/FIFO 既定、明示 GPU2、既存の画像・予算・登録上限を維持する。 確認時の `origin/engine` は別作業により `64918d2fbe7712d693681358754a409aa65a8e92` まで8 commit進んでおり、このbranchには取り込んでいない。差分のファイル名上は `AGENTS.md` が重なるため、後の統合時に現在地を調整する必要がある。

## 変更前の内訳

実 GPU は NVIDIA GeForce RTX 4070 Laptop GPU、Vulkan API 1.4.341、driverVersionRaw 2559803392。clock policy・driver・Windows設定は変更していない。

前区切りの同じ軽量 template と、floor に半径0.32の球を25／100個加えた専用 fixture、B の専用コピー。Windows、CoreCLR、GPU1／FIFO、1280×720 window・1920×1080 renderer、30秒、template は最初30 frameを除外。`ENGINE_GPU_PROFILE_DIRECTORY` の最後150 frame中央値を `summarize-engine-profile.cjs` で集計した。profile は記録と同期の負担を含み、通常実行の値と同一ではない。B は独自 loop・1920×1080／view1／HUD の参考値。

|球数|caller loop平均／p95 ms|caller内 scene構築平均 ms|renderer準備 phase中央値 ms|forward GPU pass中央値 ms|
|---:|---:|---:|---:|---:|
|0|16.673／17.993|0.272|0.035|0.068|
|25|16.939／18.049|4.071|0.877|0.140|
|100|22.726／28.931|15.150|3.144|0.314|

0→100個の増分は scene構築約0.149 ms／個、renderer準備 phase 約0.031 ms／個、forward GPU pass 約0.00246 ms／個。この fixture では CPU 側の増加が大きい。ただし phase は複数処理を含み、GPU passのtimestampとcaller時間を単純加算した値ではない。forward passはconsumer copy／Present／OS合成を含まないため、GPU全体の占有率を確定する値でもない。400個の同じ作りは個別 mesh／material が128件の既存登録上限に達し `SCENE_BUILDER_CAPACITY` で停止。失敗原本を保存し、上限は変更していない。

各初回内訳の直前総CPUは 0／25／100／B の順に 37.30／34.84／38.63／33.89%。いずれも GPU lock 保持、他 Build は process 標本で未検出。主な重い process は 0 で `svchost`・`msmpeng`・`vrdemo`、25／100 で `svchost`・`vrdemo`、B で `msmpeng`・`svchost`・`ctfmon`・`bash`。lock 待ちは順に0／60.08／0／0秒で計測時間に含まれない。短い別 Build は標本間に隠れうる。

B は frame 契約検査中央値5.028 ms、frame隔離1.524 ms、deferred submit/fence18.321 ms、GPU `user-composite` 10.340 ms、GPU timestamp span17.379 ms。同期待ちには GPU以外も含む。画像を変えないと証明できる GPU pass の削除・変更は実施せず、Nsight は使用していない。

前区切りの非 profile 記録では、重い template の GPU1 平均は21.055／21.428 ms、GPU2は20.798／21.675 ms。B の GPU1 は25.86／26.10 ms、GPU2 は21.05／20.98 ms。今回の記録は計測条件・CPU負荷が異なるため、これらを置き換えず並記する。前区切りの詳細は `artifacts/engine-60fps-default/stage1/report.md`。

## 検査・生成の再利用

|対象|再利用する条件|変更または不明な場合|
|---|---|---|
|`PrimitiveFactory.Sphere` の生成・頂点／index・内容hash／検証|ID、固定小数の半径、segments、rings が全て一致し、以前の完全生成・検証が成功した private asset|従来どおり生成・検証。寸法と分割範囲の検査は毎回実行。返却 asset の `Mesh` は常に独立配列|
|deferred renderer の per-instance 頂点変換／有限性ループ|renderer が従来から所有する隔離入力で、前回の検証済み頂点 bytes、objectId、World、Cameraの ViewProjection／LightViewProjection／Eye／Orthographic が完全一致し、LOD がない|元の頂点ループ。Scene／Mesh／Material／instance／Camera／Binding／UI などの他の検査は毎回実行|

球 cache は最大128件・8 MiB、頂点 receipt は直前の隔離 snapshotのみ・頂点最大16 MiB／instance最大4,096件。instance超過時は元経路、頂点bytes超過時は検査後の新receiptを保持しない（直前receiptと一致する個別meshは当該frameで使いうる）。いずれも元の入力 budget・上限を変更しない。球は成功後にのみ記録し、変更後の同じ不正入力は以前と同じ診断で拒否。deferred receipt は対応する全 frame contract が成功した後に記録し、失敗では前の receipt を保持する。公開された可変 forward 入力には予算検査前の新たなコピーも再利用も行わない。ownerのGPU資源と候補失敗時の状態を変えない。

## 前後の測定

同じゲーム DLL／同じ shader／同じ画面条件で GPU1、基点→候補を各30秒×3組。CPU profiler と GPU query は両方で有効。製品は比較専用の写しに SDK の基点／候補 DLL を固定し、各 DLL と B の Cook を hash 記録した。B の game DLL は両者 `6c975211a45a6de0b5c33ff1e74c68f7dabc354b097a2ef5b16a4fd409709751`、Cook は `3ce47400050a9704e080095dab22f75d09e462553ffa25b68c6fbc209671fe06`。SDK 標準 wrapper の製品ではない直接実行であり、別途 SDK の通常入口を検査する。

|場面・組|基点 loop平均／p95 ms|候補 loop平均／p95 ms|直前総 CPU 基点／候補|
|---|---:|---:|---:|
|軽量1|16.668／18.016|16.667／18.308|16.6%／5.3%|
|軽量2|16.695／17.956|16.667／17.982|20.8%／27.6%|
|軽量3|16.667／17.984|16.667／18.020|29.8%／31.6%|
|球100・1|23.583／30.261|17.166／22.231|40.5%／23.5%|
|球100・2|23.166／29.541|17.398／27.841|33.2%／34.1%|
|球100・3|22.084／28.451|17.017／24.541|31.2%／39.1%|
|B・1|33.85／39.44|32.66／38.37|32.3%／33.7%|
|B・2|25.61／32.43|23.38／30.97|34.0%／14.3%|
|B・3|25.41／32.41|24.37／33.38|20.1%／16.8%|

renderer の `validate-assets-scene-uniforms` と `forward-pass` は最後150 frameの中央値で、次の通り。CPU phase は検査以外も含み、GPU pass は consumer Present を含まない。

|場面・組|準備 phase 基点→候補 ms|forward GPU 基点→候補 ms|
|---|---:|---:|
|軽量1|0.020→0.023|0.461→0.460|
|軽量2|0.028→0.032|0.072→0.068|
|軽量3|0.031→0.026|0.065→0.070|
|球100・1|3.233→3.216|0.389→0.354|
|球100・2|3.742→2.682|0.358→0.341|
|球100・3|2.829→3.688|0.360→0.345|
球100の caller 内 scene構築平均は基点15.496／14.970／14.771 ms、候補7.644／7.596／7.457 ms。球 cache と同一条件の比較だが、他の同時負荷の影響は排除できない。B の `pipeline-frame-contract-validation` 中央値は基点4.569／4.053／3.893 ms、候補1.621／1.380／1.408 ms。B の `user-composite` GPU中央値は基点10.941／6.807／6.817 ms、候補11.428／6.737／6.947 ms。B の1組目は GPU pass 自体が他組より大きく、機器の clock・負荷等の要因は未特定。B の p95 は3組目で候補33.38 msと基点32.41 msを上回った。候補の球100と B の平均は全組16.67 ms以上で、安定60 FPSの達成ではない。

全系列でGPU lockを保持。`paired-summary.json` に phase／pass と直前の総 CPU・重い process、各 `*-result.json` に待機と process 標本を保存。標本上、`engine-iteration` 等の別 Build コマンドは検出せず。ただし軽量6回と球100の最初4回は `engine-frame-overlap` の MSBuild 再利用ノードが残存し、別 Build の処理中だったかは標本から判別できないため**Build重複の可能性あり**とする（`paired-build-overlap.json`）。自分が開始した Build と計測は重ねていない。短い別 process は標本間に隠れうる。遅い結果・失敗を測り直して置換していない。

## 検証と残件

一次の非公開 SDK `frame-cost-sdk` は完全検査を通過したが、その後に cache の instance 数を制限した。最終 SDK `artifacts/worktrees/engine-frame-overlap/artifacts/frame-cost-sdk-v2` は完全検査を通過、source revision `c094604`・source fingerprint `fd2933897abd6aa5b26c6a73d1a4fb6eb55f5d386c608f8aafa208b285a71f04`・manifest SHA256 `6b8b5bc4b60e514425f2fa1439b4d13e03cff85753ed1e7e425f72f29998327d`。export は最終進捗文書より前の snapshot、公開していない。

CPU の sphere 回帰は既定・再利用・寸法／分割／ID変更・不正入力・配列所有を確認。隔離SDKの Engine.Assets DLLを直接使った再検査も67項目成功。最終候補と最終 SDK の Vulkan DLLはそれぞれ実 GPU 76項目成功。不変時再利用、変更された変換／頂点／camera の再走査、不正mesh／index／materialの従来診断、4,097 instance の既定DeviceBudgetでの全走査、旧結果・資源保持と二つのrenderer各316/316回収を確認。HUD 4条件とCamera 40 frameのGPU1／GPU2は参照hashに一致。球100個の基点／候補の256×256画像は両方 `b54919dafaf54f9df71085d14d92ee545f58d41ca2afac0c614457af0ba36ab4`。B の固定 tick 120・view1画像は `0f5f696150f14c0508292923a8b9adec59e4902b2d57843b458f8fe476b5fe45` に一致。tidal-cove は16 frameで `d66bb2fad2d688008248d3f673b8d79d7db9184abb561bd257377b4a26dec053` に一致し正常close。最終 SDK の新規ゲームの既定画像は `0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a` に一致。`dev-game.ps1` のC#更新は restart、旧 process は終了code 0 で退役。NativeAOT の初回 game Build は子processの PATH で `vswhere.exe` を解決できず失敗、ログと出力を保持。既存の Visual Studio Installer directory を処理内 PATH に追加した別出力では成功し、球を含む16 frame・renderer 114/114・presenter 21/21・handle 9/9 を確認。NativeAOT の deferred GPU probe は76項目成功し renderer 各316/316 を回収。PrimitiveScene NativeAOTは67項目成功。

`artifacts/engine-frame-cost/stage1/` の raw／`*-result.json` に各CPU・重いprocess・GPU lock owner／待機・実行中標本と結果を保存。自分の Build と測定を重ねず、他ownerのlockを30秒ごとに待つ。前区切りの値と失敗原本は置き換えない。
## Backlog

- 球100個の scene構築は候補でも平均約7.5 ms、renderer準備 phase は約2.7〜3.7 ms残る。builder の作成と mesh／material 検査・資源準備を分解し、入力の一致を証明した場合だけ再利用する次案を検討する。
- B は `user-composite` と GPU fence待ちが大きい。画像・Historyを維持できる不要処理を調べ、必要なら既存権限・unaltered clock で Nsight を使う。今回は pass／clear／barrier／解像度を変えていない。
- 16 MiB 超の頂点 receipt の破棄境界そのもの、実 device loss、他 GPU／Target、長期60 FPS、物理 input-to-photon と自然な画質は未認証。4,097 instance の fallback と各既定画像は上記の範囲で確認した。

## 区切り2（2026-11-13）

`origin/engine` `64918d2` を `--no-ff` で取り込み、AGENTS の両系統を保持した。GPU1／FIFO既定、GPU2明示、128登録上限、budget・画像baselineは維持。Scene snapshotで旧headroom用の頂点事前走査を除去し、変更入力には同じ完全検査を実行する。Camera依存値が変わる場合もheadroomによる省略をやめて全頂点を検査し、同じ私有Mesh／World／Camera依存値が完全一致するときだけ旧成功結果を使う。成功frameだけがreceiptを更新し、失敗時の旧状態と資源を保持する。既存の `CameraHeadroomReuses` は互換のため残すが0。仕様は `spec/render-60fps-priority-v1.md`。

球100のcaller内訳の単回測定は、builder 0.005／登録2.049／primitive準備0.067／snapshot2.703／copy0.554 msから、最終候補0.005／1.989／0.060／2.227／0.510 ms。直前CPUは1.04／11.29%、各lock保持で、単回・負荷差あり。GPU1の30秒交互3組では球100のloop平均17.096〜17.252→16.987〜17.068 ms、候補p95 21.009〜22.914 msで2組悪化。共有400の平均16.829〜16.882→16.681〜16.772 ms、p95は3組とも悪化。Bの平均23.230〜23.710→23.540〜24.330 ms、p95は3組とも悪化。25／100／共有400／Bは候補平均が全組16.67 ms超、軽量もp95は18 ms超。最初15 runは別作業のMSBuild再利用nodeが標本に存在し、実際のBuild重複は不明。GPU passも変動し因果効果は未確定。旧区切り値と30 runの全値・CPU／重いprocess・lockは共通rootの `artifacts/engine-frame-cost/stage2/report.md`。

共有mesh／material各1＋instance400は既定上限のまま成功。個別mesh／material／instance各400も新規workloadの明示DeviceBudget（native 256 MiB／input 32 MiB）で成功し、資源4876／4876・残0。上限は変えず `SCENE_BUILDER_CAPACITY` に実在する共有／DeviceBudgetの案内を追加、SDK索引と未登録code拒否ゲート・失敗復旧fixtureが成功。

HUD4条件／Camera40 frameはGPU1／GPU2とも参照hash一致。新規game既定、tidal-cove、球100、B view1の指定hashも一致。CoreCLRのmoving-camera205／scene-frame115／CPU preparation76条件は実GPU付きで成功し、代表ownerの生成／破棄308／308・300／300・316／316、残0。隔離SDK `frame-cost-stage2-sdk-v2` は完全export成功し、その実DLLでも205／115／76条件とGPU資源回収が成功。NativeAOT game16 frame、`dev-game.ps1` のC#交換・旧process正常終了を確認。公開なし。

NsightはBを一度起動したが `CreateInstance: ErrorOutOfHostMemory` でtargetが終了しtrace未取得。管理者権限の要否・原因は未特定で設定変更なし。暫定候補の内訳runはCPU監視障害で直前値不明、rawを保持。入力一致条件を修正した別の最終実装を測り、暫定値を置き換えず記録した。Camera移動時の性能、登録とrenderer準備の残費用、BのGPU詳細、他device／Targetと長期60 FPSはBacklog。作業branchへのcommitのみ、engine merge／push／SDK公開なし。
## 区切り3（2026-11-13）

既に成功した私有MeshとWorldのreceiptに保守的な座標上界を持たせ、Camera変更時、同一入力の証明とfloat演算の安全余裕が成立する場合だけ従来の頂点走査を省く。変更・非identity法線行列・境界近傍・証明不足では従来と同じ全検査と診断へ戻す。上限・予算・登録128、画像基準、B作者shader、GPU1／FIFO既定は変更しない。rendererの任意cache内の上界metadataは既存16 MiB枠内に計上する。

極値2,400例のうち証明成立1,402例は全頂点検査と一致し、998例はfallback。source／隔離SDKの代表確認、GPU資源回収、NativeAOTとdev-game交換、代表画像hash・GPU1／GPU2移動を確認した。別trackのnode観測とCPU counter採取失敗を含む全実測は[区切り3報告](../artifacts/engine-frame-cost/stage3/report.md)に保持。

動くCameraの球100は頂点loop平均3.109〜3.359→1.779〜1.843 ms、Bはframe平均28.25〜28.90→23.21〜24.36 msに短縮。ただし共有400のmoving p95と静止Bの平均・p95は各3組すべて悪化し、原因未確定。全48 runのp95は16.67 ms超で、全frame 60 FPSは未受理。再測定で置換していない。共有400と静止Bのtail原因調査と、進行したorigin/engineとの統合確認をBacklogとする。作業branchのみで、engineへのmerge・push・SDK公開なし。

## 区切り4（2026-11-13）

`origin/engine` 1788f3fをmergeし、保守的頂点境界を回転・一様／非一様scaleの法線へ拡張した。新しいWorldから毎回証明し、法線長の閾値付近・特異に近い行列など証明不能時は従来の全頂点検査と診断へ戻す。rendererの同じ私有mesh pairで1 frame内に済んだbyte比較の重複も除いた。計測用observerでは静止Bのreceipt発行が約0.299→0.004 ms／frame。登録128・既存予算・画像基準・B作者shaderは維持。

極値の回転／scale 2,400例で証明164例は従来の全頂点validatorと一致し、2,236例はfallback。source／隔離SDKのmoving-camera各290、scene-frame各136、CPU／GPU各80条件成功。最初の実GPU suiteは旧テストの走査期待で失敗し、原本を保持して検証器を修正した。

静止・移動Camera、球100／共有400／毎frame回転400／Bの48 runを各3組測定。動くBは平均27.19〜27.68→22.04〜23.36 msだが、移動共有400、回転400の静止・移動、静止Bのp95は各3組とも悪化。区切り3追跡の動く共有400候補はp95 47.84〜48.31 msで、40 ms超の長いframeではpresenter copy fence待ちが大半。原因は未確定で、失敗・遅い値を置換していない。全48 runのp95は16.67 ms超で全frame60 FPSは未受理。診断24 runはCPUと重いprocess名・lockを記録したが、実行中のコマンドライン採取が権限エラーで並行buildは不明。後半は権限を確保した。詳細・全run・負荷と残件は[区切り4報告](../artifacts/engine-frame-cost/stage4/report.md)。

Backlog：共有400と静止Bのtail悪化とpresenter copy fenceの発生条件、可視抽出費用、安全に証明できる行列範囲の拡張。性能上の受入判断が必要で、現時点で統合は勧めない。作業branchのみ、engine merge・push・SDK公開なし。

追加確認：既定・tidal・球100・B view1のhash、HUD 4条件とCamera移動40 frameのGPU1／GPU2が一致。隔離SDKのNativeAOT 16 frameとdev-gameの実C#交換、資源回収、明示DeviceBudget400を確認。画像・実行の10 runは全成功。詳細・原本は区切り4報告を参照。

## 区切り5（2026-11-13）

`8ec495b` と `98df829` の計測専用コピーで、GPU1／FIFOのCPU loop、入力受付からPresent戻り、表示engineから機器へのpixel出力とqueue完了を同じpresent IDで採取した。6条件・各3組の予定36回のうち35回を実測し、静止共有400基点の1回はCPU process counterの不足で計測開始前に失敗。原本を保持し、同じ回を測り直していない。各回のCPU負荷・重いprocess・GPU lock、別系node観測は共通rootの `artifacts/engine-frame-cost/stage5/report.md` に記録。

動く共有400と回転400では、取得できた連続区間の33.3 ms以上が候補で減った。静止共有400は出力時刻がほぼ欠測し、静止回転400も大半が欠測した。静止・動くBでは欠測や対象数が異なり、33.3 ms以上の件数だけでは見た目の増減を判断できない。表示時刻はpixelが表示機器へ出た段階であり、実際に見えた時刻そのものではない。queue完了と表示出力の差も多数観測したため、前者を実表示として扱わない。静止Bの長いcopy fence待ちでは前frameからの出力間隔50 ms・次16.7 msを観測したが、速いCPU提出とvsync境界の仮説や待ちの原因は未確定。

製品実装・既定・入力経路・画像・既存検査と予算は変更していない。source／新しい隔離SDKで実GPUの各290／136／80条件、極値と失敗保持、指定画像hash・HUD4／camera40 frame、NativeAOT16 Present・資源回収、dev-gameのC#交換を確認。SDKのsource revisionは `98df829`、公開なし。全条件で表示取りこぼしが増えないとは証明できず、このcommitのengine統合は勧めない。全frame60 FPS・画質も未受理。
