# 作業指示書：Build の高速化を検討する（2026-11-11）

ユーザー指示「GPU は使えるようにして、ビルド高速化、検討。」の後半。区切り方式で進める。**Codex は 1 区切りずつ行い、報告を書いて止まる。** 区切り 1 は検討だけで、本体を変えない。

## 背景（根拠）

- three.js 比較で、B（SDK）は道具を待つ時間が 3 時間 25 分（A は 25 分）。Build・Cook の繰り返し 139 回で約 1 時間 34 分、最後の検証と ZIP の繰り返しで約 1 時間 21 分（[比較の報告](../artifacts/threejs-comparison/report.md)「手間」）。A はブラウザの再読み込みだけ。
- 統合後（SDK `20261110-195252-e4fba5d`）でも、変更→絵を見るまで（[I2 報告](../artifacts/engine-speed-parts-integration/I2/report.md)）：
  - B の写し：ロジック 14.2 秒、Shader 45.1 秒（うち Cook 35.9 秒、2 products・**cache hit 0**）、起動→PNG 2.9 秒。
  - 新しいゲーム：ロジック 34.9 秒（`GAME_COOK_REUSE_KEY: Scene` で世代再利用が外れ再 Cook）、Shader 37.4 秒。
  - 配布：B の完全 `verify.ps1` 約 16 分、ZIP 検証約 5 分。
- 先に読む：[試行時間の作業指示](engine-sdk-iteration-speed-workorder.md) と報告（`artifacts/engine-sdk-iteration/stage1|stage2|stage2b|stage2c/`。Scene の識別子と Cook 世代を分ける案は stage2b）、Live／明示 Reload（[ゲーム所有 Cook／明示 Reload](instant-game-cook-reload-progress.md)）、`.agents/skills/llmgameengine-build/`。

## 目標（設計の目安）

A のブラウザ再読み込みに近づける。目安：**ロジックだけの変更 → 絵まで 5 秒以内、Shader 1 つの変更 → 絵まで 10 秒以内**、最後の検証は 1 回で済み、失敗した所だけやり直せること。目安に届かない案も、届く分を数字で示す。

## 作業の場所

- 既存の worktree `artifacts/worktrees/engine-iteration`（branch `codex/sdk-iteration` は engine に merge 済み）で、`origin/engine`（`e4fba5d`）から新しい branch `codex/build-speed` を作る（`git switch -c`）。共有の `artifacts/worktrees/engine` には書かない。
- 計測は公開 SDK `20261110-195252-e4fba5d`（`artifacts/engine-sdk/current.json`）で行う。B の写しと、短いパスに作った新しいゲーム。`games/cmp-A-1`、`cmp-B-1`、`sdk-cmp` には書かない。
- 結果は `artifacts/engine-build-speed/stageN/`。

## 守ること

- 検査・診断・baseline・性能予算・配布の検査内容を緩めない。速くするのは「変わっていないものをやり直さない」「待ちを重ねる」形にする。
- GPU を使う間（Cook、起動、撮影）は `artifacts/breaker-swash-r4/gpu.lock` を持つ。他の lock があるときは 30 秒ごとに待つ（消さない）。もう 1 系統（GPU2）が同時に動くので、各時間の測定にその時点の CPU 負荷と lock の状態を記録し、他の Build と重なった値は印を付ける。
- dotnet の全 process に `DOTNET_NOLOGO=1`、`DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`、`DOTNET_GENERATE_ASPNET_CERTIFICATE=false`。Windows・証明書・電源の設定は変えない。
- commit は `codex/build-speed` へ（区切り 1 は報告と計測スクリプトだけ）。commit の題は日本語、末尾に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。

## 区切り 1：内訳を測って、案を出す（本体の変更なし）

1. **内訳：** 上の各操作（ロジック変更、Shader 変更、起動→PNG、完全検証、ZIP 検証）を、段階ごとの秒に分ける。例：restore、C# の compile、作者宣言の export、Cook の各段（Slang、SPIR-V、WGSL、package 書出し）、起動の各段、検証の各条件。各 1 回、warm／cold を明記。
2. **B の Shader 変更が cache hit 0 だった理由**を調べる（2 MiB の予算が渡っていない、cache の key に変更が広く入る、B の Cook の経路が persistent cache を通らない、など）。1 つの Shader を変えたとき、どこまで作り直しが及ぶべきかを書く。
3. **既存の速い経路：** Live／明示 Reload、`-CookedDirectory`、世代の再利用が、SDK のゲームでどこまで使えるか、使えない所はどこが塞いでいるか。
4. **案：** 次の候補などから 3〜5 案。各案に、短くなる秒の見込み（内訳から計算）、変更範囲、危険（保存・互換・旧版保持・検査の抜け）、確認方法。
   - ロジックだけの変更で Cook をやり直さない（Scene の識別子と Cook 世代の分離）。
   - Shader 1 つの変更では、その Shader だけを作り直す。
   - 起動したままの Reload（C# のロジックと Shader）を SDK の通常の試行の入口にする。
   - restore・compile の省略（変更のない project を触らない、incremental）。
   - 最後の検証を分割し、通った条件の結果を入力 hash で再利用する。ZIP 検証と完全検証の重複を除く。
5. 推す順番を決め、最初に実装する 1〜2 案を選ぶ。
6. 報告：`artifacts/engine-build-speed/stage1/report.md`（日本語）。最後のメッセージは `artifacts/engine-build-speed-last-message-1.md` に、最後にだけ書く。**ここで止まる。**

## 区切り 2：実装する（2026-11-11、ユーザーの承認「足して実装へ」）

区切り 1 の報告（`artifacts/engine-build-speed/stage1/report.md`、commit `d43a4bb`）を読んだ。案 1・2 だけでは目安（ロジック 5 秒・Shader 10 秒）に届かないので、Claude の 3 案を足して、次の順に実装する。常駐の Reload は区切り 3 で行う。**各項目の後に、同じ条件で時間を測って書く**（直前の CPU 負荷・重い process・lock を記録し、他の Build と重なった値に印を付ける）。

1. **大きい Shader の cache 上限（案 1）：** 上限超過で毎回作り直しになっていることを、利用者に見える具体的な診断にする（必要な byte 数と、明示する予算の書き方を出す）。B 形式と標準の `cook-game.ps1` の両方から、明示の予算を渡せるようにする。`ShaderCookCacheBudget.Compatibility` の既定値は変えない。`result.CacheHits` が memory hit だけを数えて誤解を招く点も、disk hit と miss と上限超過を分けて報告するように直す。確認：変更あり／なし、cold／warm で全 package の byte と画像と compiler の起動数を比べる。上限超過・破損・予算拒否で旧 owner が保たれること。
2. **SDK の検証を 1 回にする：** 1 回の Build の中で SDK の整合検査が 3 回走っている（wrapper の 2 回と `Engine.BinarySdk.props` の Exec）。検査の内容は弱めず、同じ Build の中で 1 回の結果を使い回す。使い回す条件（同じ実行の中で、参照するファイルが変わっていないことの証明）を明示する。Build をまたいだ再利用は、同じ mtime の改変を見抜けることを示せる場合だけ行い、示せなければ行わない。確認：SDK のファイルの改変（同じ mtime を含む）で検査が失敗すること。
3. **日常の試行用の速い compile：** まず、B の Shader 1 つの compile に 22〜26 秒かかる原因を突き止める（Slang の段、SPIR-V の最適化、specialization の組合せ、どの段が支配的か。短命の process を追うのではなく、段ごとの時間を出す口を使うか足す）。そのうえで、最適化を弱めた**明示の** iteration 設定を公開の option として足す（例：Cook の `-Iteration`／`ShaderCookProfile.Iteration` のような形。名前は既存の慣例に合わせる）。cache の key を分け、製品の配布（Release の Build、`verify`、ZIP）には使えないようにして、使おうとしたら具体的な診断で拒否する。既定は今のまま。確認：iteration と通常の画像の差（B と新しいゲーム）、compile の秒。絵の差が出る場合は、差を書く（基準は緩めない）。
4. **ロジックだけの変更で Cook をやり直さない（案 2）：** 作者の宣言（Plan／Scene）が変わっていないとき、exporter の Build と実行、Shader の再 Cook を飛ばす。Scene の安定した識別子と、その実行だけの `motionIdentity` などを分ける（区切り 2b の案）。packet／reload の scene hash と History の所有権を壊さない。確認：入力 hash を 1 つずつ変える（C# に埋めた Shader 依存、同じ mtime の SDK の変更、同じ名前の instance の削除と再生成）、候補失敗時の History 保持、新旧の成果物と GPU の画像の比較。
5. **報告：** `artifacts/engine-build-speed/stage2/report.md`（日本語）。B の写しと新しいゲームで、ロジック変更→絵、Shader 変更→絵の秒を、区切り 1 と並べて表にする（項目ごとにどれだけ縮んだか）。目安に届かない分は、残りが何の秒かを書く。最後のメッセージは `artifacts/engine-build-speed-last-message-2.md` に、**日本語で**、最後にだけ書く。**ここで止まる。**

同時に GPU2 既定化（template と presenter）または見た目の部品（SDK の export と文書）が動いている。SDK の wrapper や export の変更は小さく分けて commit し、後で統合しやすくする。同じ行を大きく書き換えない。

## 区切り 2b：残りを設計を決めて実装する（2026-11-11、Claude の指示）

区切り 2 の途中報告（`artifacts/engine-build-speed/stage2/report.md`、commit `32e61bf`／`4b62dbd`／`524506e`）を読んだ。cache の予算と診断は良い（B の Shader 変更 50.7→18.8 秒）。原因の計測も良い（21.5 秒のうち 20.96 秒が下流。`-O0` は 0.47 秒）。止まった 3 項目は、次の設計で進める。検査を省く暫定実装を入れなかった判断は正しい。

1. **SDK の検証（項目 2）：** 「3 回の検査と同じ保証を、同じ Build の間ずっと」は求めない。3 回の検査も、検査と検査の間や最後の検査の後の差替えは防げていない。この検査の目的は、壊れた SDK や組合せの違う SDK で Build しないこと（事故の防止）で、Build の最中の意図的な改竄は対象外。次の形にする。
   - 1 回の Build の最初の入口（wrapper）で、今と同じ全量の検査（manifest、payload の hash、余分なファイルの拒否）を **毎回の Build で必ず 1 回**行う。
   - その結果を、その Build の実行だけで有効な receipt（SDK の root、manifest の hash、全ファイルの一覧と size・mtime、実行ごとの nonce を環境変数で子 process へ渡す）にする。
   - 内側の検査（2 回目の wrapper と `Engine.BinarySdk.props` の Exec）は receipt があれば、ファイルの列挙（追加・削除を検出）と size・mtime の比較だけを行い、違いがあれば全量の検査へ落ちる。receipt が無い・nonce が違う・SDK の root が違うときも全量の検査を行う。
   - Build の最中に同じ size・同じ mtime で内容だけ変わる場合は内側の検査では検出しないと文書に明記する（次の Build の全量検査で検出される）。確認：Build の間の追加・削除・size や mtime の変化が検出される、receipt の偽造（nonce 違い）で全量へ落ちる、次の Build で同じ mtime の改変が検出される。Build をまたいだ再利用はしない。
2. **速い compile（項目 3）：** 目印を **Shader の byte の中**に入れる。package の schema を変えずに、B の独自の経路でも目印が残るようにするため。
   - SPIR-V は debug 節の `OpModuleProcessed "engine.shader-iteration"` を足す（iteration の出力だけに、`spirv` の検証を通る形で）。WGSL は先頭の決まった comment、または同じ目的の別の持ち方を決める。
   - 公開 option（標準の `cook-game.ps1 -ShaderIteration` と、C# の Cook の設定。既定は off）。最適化の level は Slang の `-O0` と `-O1` を測って選ぶ。cache の key は分ける。
   - Release の Build・NativeAOT の publish・`verify`・ZIP の入口で、package 内の全 Shader を走査して目印があれば具体的な診断（例：`GAME_SHADER_ITERATION_NOT_RELEASABLE`）で拒否する。実行時は、目印のある Shader を読んだら起動ログに診断を 1 行出す。B の独自 package も、この走査で拒否できることを実際に試す。
   - 確認：通常と iteration の画像の差（B と新しいゲーム）と GPU 時間、compile の秒、Shader 変更→絵の秒。差が出た場合は差を書く（baseline を緩めない）。Release の入口の拒否を実際に確かめる。
3. **ロジックの変更（項目 4）：** Scene の識別子の分離は **この区切りではしない**。区切り 1 のとおり Cook 自体はすでに全部 hit で compiler 起動 0 なので、Scene を分離しても減るのは最大で `surface-game` の 1.8 秒ほど。History の所有権を壊す危険に見合わない。代わりに次を行う。
   - 新しいゲームの logic Build（約 35 秒）で、まだ内訳の無い秒（wrapper・hash・コピー・process 起動）を段ごとに測る。
   - exporter の Build を前の世代の obj で incremental にする（`.render.work/exporter` を世代ごとに新しくしない。実行そのものは毎回行い、Plan／Scene の権威として残す）。
   - 測った内訳で大きい所を、検査を弱めない範囲で減らす。
4. 報告：`artifacts/engine-build-speed/stage2b/report.md`（日本語）。区切り 1、区切り 2 と並べて、B の写しと新しいゲームのロジック変更→絵、Shader 変更→絵の秒を表にする。目安（5 秒・10 秒）に届かない分は、残りが何の秒かと、届かせるのに何が要るかを書く。最後のメッセージは `artifacts/engine-build-speed-last-message-2b.md` に、日本語で、最後にだけ書く。**ここで止まる。**

## 区切り 3：常駐 host と明示 Reload を普段の入口にする（2026-11-11、Claude の指示）

区切り 2b の報告（`artifacts/engine-build-speed/stage2b/report.md`、`6561e33` まで）を読んだ。SDK 検査の receipt と、配布を拒否する試行 Shader は良い。ただし、変更から絵までの秒は目安（ロジック 5 秒・Shader 10 秒）に届いていない。残りの大半は、毎回の起動と製品の組み立てにある。そこで、試行のたびに process を起動し直さない経路を作る。

1. **入口：** 標準のゲームに、常駐の host を普段の試行の入口として足す（例：`dev-game.ps1`。名前は既存の慣例に合わせる）。host は起動したまま、明示の 1 回の指示（stdin か、決まった command／ファイル）で Cook と Reload を行い、次の絵を撮る。ファイル監視の自動 Reload は入れない。既存の [ゲーム所有 Cook／明示 Reload](../spec/game-cook-reload-v1.md) の契約の上に作り、別の Reload の経路を増やさない。
2. **変更の種類ごとの扱い：**
   - Shader／材質／Scene の宣言の変更：host を止めず、Cook して候補の世代へ Reload する。試行は既定で区切り 2b の iteration Shader を使える形にする。
   - C# のロジックの変更：host の process を維持して hot reload するのは **この区切りの範囲外**。実 rebuild と再起動で、保存と camera を復元する既存の経路を使う。そのうえで、再起動の経路に残る秒を減らす。
   - どちらに当たるかは host が入力の hash で判定して、Reload できない変更は具体的な診断で rebuild の経路へ回す。黙って古いコードで動かさない。
3. **ロジックの Build に残る秒：** 区切り 2b の内訳の大きい所を、試行の経路に限って減らす。製品一覧／receipt 7.6 秒、先頭の SDK 検査 4.5 秒、ゲームの compile 8.1 秒。試行の経路では製品の一覧を作らない・書き出す量を減らす（Release／NativeAOT／ZIP の経路は今のまま。全量検査を弱めない）。SDK の全量検査は、毎回の Build で 1 回という区切り 2b の保証を変えない。
4. **守ること：** 候補の Cook や Reload が失敗したら、旧世代のまま動き続け、History を壊さない。資源は回収する。iteration の世代が配布へ行かないのは区切り 2b のまま。作者の宣言と GPU の結果は既存の検査を通す。
5. **確認：** 新しいゲームと B の写し（`games/cmp-B-1` には書かない。今までどおりコピーを使う）で、次を区切り 1・2・2b と並べる。
   - Shader 変更→絵の秒（host を起動したまま、1 回目と 2 回目）
   - 材質／Scene の宣言の変更→絵の秒
   - ロジック変更→絵の秒（再起動の経路）
   - 失敗する変更で旧世代が保たれること、続けて正しい変更で復帰すること
   - 同じ変更を常駐の経路と通常の Build の経路で行ったときの画像の一致
   - host を長めに動かして、20 回の Reload で資源と GPU メモリが増え続けないこと
   時間には CPU 負荷、GPU lock の状態、別の Build との重なりを、これまでの区切りと同じ形で書く。GPU を開く process は `artifacts/breaker-swash-r4/gpu.lock` を持つ。
6. **報告：** `artifacts/engine-build-speed/stage3/report.md`（日本語）。目安に届かない分は、残りが何の秒かと、次に何が要るかを書く。最後のメッセージは `artifacts/engine-build-speed-last-message-3.md` に、日本語で、最後にだけ書く。**ここで止まる。** merge、push、SDK の公開はしない。
