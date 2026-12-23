# Mac と iPhone の確認手順（2026-12-23）

対象は `engine` の `141ee2f8` 以降。Mac の前で上から順に行う。Mac の Claude Code に「この手順書のとおりに確認して」と渡してもよい。

この文書は確認だけの手順で、merge、push、SDK の公開の許可ではない。

## 何を確かめるか

| 対象 | 今までの確認 | 今回確かめること |
|---|---|---|
| Mac | 12-23 の 20 時台に、統合後のコード（`4cd904d9`）で確認済み（画像、魚群ゲーム、メモリ）。その後に変わったのは `js-character` の見本と文書だけ | アニメーション付きの見本が動くか。人の手での操作 |
| iPhone | 12-22 に「きつねの森」が 10 分 60 fps。その後のメモリ削減も `mac-port` 上で一部確認済み | **`engine` に統合した後のコード**が動くか。表示用の写し 2 枚（12-23 の変更。iPhone でも有効） |

大事なのは iPhone（手順 3）。時間が無い時は、手順 0、1、3 を先に行う。

このPC（Windows）で先に確かめた点：見本は、読み込み時の `await` を含めて、iPhone 用の 1 本の script にまとめられる。描画と動作は Mac でないと確かめられない。

## 用意する物

- いつもの Mac（M3）と、これまで iOS の作業に使った checkout。`.tools/`（.NET、MoltenVK、`mac-env.sh`）は git に入っていないので、新しく clone せず、その checkout を使う。
- Xcode 26.3（違う版だと `IOS_XCODE_VERSION` で止まる）、Node 24 以降。
- iPhone 16 Pro Max。Mac と対にしてあり、開発者モードが入っていること。cable でつなぎ、lock を外しておく。

署名は Mac に既にある開発用の証明書を使う。Apple の account には何も作らない。

## 手順 0：コードをそろえる

```bash
cd <いつもの checkout>
git status --short
```

自分の変更が出たら、先に commit するか、そのままにして相談する。何も出なければ続ける。

```bash
git fetch origin engine
git switch --detach origin/engine
git log --oneline -1
. .tools/mac-env.sh
xcodebuild -version | head -1
node --version
ls -d .tools/dotnet .tools/dotnet-ios .tools/moltenvk-ios-1.4.2
```

- **合格**：commit が `141ee2f8` かそれより新しい。Xcode 26.3、Node 24 以降、3 つのフォルダーがある。
- `.tools/dotnet-ios` か MoltenVK が無い時は `eng/ios/setup.sh`。これは iOS の workload と MoltenVK を download する。

出力先は新しいフォルダーにする。既にあると `OUTPUT_EXISTS` で止まる。古い物は消さずに名前を変える。

```bash
[ ! -e artifacts/ios/js-game-package ] || mv artifacts/ios/js-game-package artifacts/ios/js-game-package-$(date +%m%d-%H%M)
```

iPhone の見本は `artifacts/ios/js-game-package` という名前だけを読むので、名前は変えない。

## 手順 1：Mac でまとめて、自動の検査を流す

きつねの森（iPhone 用の見本）と、アニメーション付きの見本の 2 つ。GPU を使うので、同時ではなく順に行う。

```bash
eng/ios/build-js-game-package.sh artifacts/ios/js-game-package
eng/ios/build-js-game-package.sh artifacts/ios/character-package --game eng/binary-sdk/examples/js-character/src
```

- **合格**：それぞれ最後に `JS_GAME_PACKAGE` の行が出て、途中に `FAIL` が無い。
- これで、`engine` の Mac での build、shader の変換、iPhone と同じ実行部（JavaScriptCore）での描画までが確かめられる。
- 失敗したら、`<出力先>/check.log` と `<出力先>/shaders-run.log` を残す。
- `character-package` の検査では指の操作に反応しない。見本に指の操作が無いためで、`script` の error が無ければよい。検査の道具がこれを `FAIL` とした時は、その行を記録して手順 2 へ進む。

## 手順 2：Mac の窓で見本を動かす

```bash
artifacts/ios/character-package/run/JsGameTool
```

Mac の窓は、記録の上では Node（libnode）で動く。手順 1 の JavaScriptCore とは別の経路の確認になる。

| 操作 | 見ること |
|---|---|
| 何もしない | 3 人が表示される。1 人は立ち、1 人は歩いて回る |
| WASD | 歩く。足が大きく滑らない |
| Shift を押しながら WASD | 走る |
| Space を軽く、長く | 低く跳ぶ、高く跳ぶ。着地で膝を曲げる |
| 階段、坂、黄色い床 | 登れる。床に乗って一緒に動く |
| 窓の大きさを変える、最小化して戻す | 絵が崩れず、止まらない |
| 閉じるボタン、または Cmd+Q | 普通に終わる |

- 分かっている制限：**マウスで視点は回せない**。click すると `JS_POINTER_LOCK_UNSUPPORTED` が出る。ゲームパッドも Mac では未対応。どちらも不合格に数えない。

速さと画像も残す。

```bash
mkdir -p artifacts/mac/check-1223
artifacts/ios/character-package/run/JsGameTool --stats "$PWD/artifacts/mac/check-1223/stats.json" --seconds 20
artifacts/ios/character-package/run/JsGameTool --capture "$PWD/artifacts/mac/check-1223/character.png" --frames 120 --size 1280x720
```

- **合格**：`stats.json` の `errors` が 0、`frameIntervalMs` の中央値が約 16.7 ms。画像に 3 人が写る。

## 手順 3：iPhone で「きつねの森」を動かす

この見本は指で操作できる。`js-character` は指の操作が無いので、iPhone では使わない。

まず build だけを行う。

```bash
eng/ios/run-probe.sh artifacts/ios/js-app --app js --build-only
```

- **合格**：最後に `.app` の path が出る。

次に iPhone へ入れて、自動の検査を流す。既に入っている「きつねの森」は上書きされる。検査中は iPhone に触らない。

```bash
eng/ios/run-probe.sh artifacts/ios/js-app --app js
```

- **合格**：`PROBE PASS` と、`PROBE back:` の行（`paused False, same game True`）が出て、`FAIL` が無い。途中で設定アプリが開いて戻るのは、検査の一部。

続けて 10 分の計測。充電したまま、画面を触らない。

```bash
eng/ios/run-probe.sh artifacts/ios/js-soak --app js --soak 600
```

| 項目 | 前回（12-22） | 今回の合格の目安 |
|---|---|---|
| コマの間隔、中央値 | 16.67 ms | 同じ |
| 20 ms を超えたコマ | 0 | 0、または数コマで続かない |
| メモリ | 302 MiB | 前回以下で、増え続けない |
| 温度、メモリ警告、ページの error | Nominal、0、0 | 同じ |

前回は 7.5 分ごろから主スレッドの時間が 7.7 → 16.4 ms に増え、戻らなかった（表示待ちと推定）。今回は表示用の写しが 3 枚から 2 枚になったので、**この数字がどう変わったかを必ず記録する**。コマ落ちや `GPU_SHARED_SLOTS_BUSY` が出たら不合格。

最後に、自分の指で 2〜3 分遊ぶ。

| 操作 | 見ること |
|---|---|
| 左の親指で移動、右で視点とジャンプ | 遅れや引っかかりが無い |
| 音 | 聞こえる。途切れない |
| home へ出て戻る | 同じ所から続く |
| 本体を反対の横向きにする | 絵が崩れない |

## 手順 4（任意）：C# の小さいゲームを iPhone で動かす

画像効果の作業用の面の使い回しは、Mac だけで確認済みで、iPhone では未確認。

```bash
[ ! -e artifacts/ios/game-package ] || mv artifacts/ios/game-package artifacts/ios/game-package-$(date +%m%d-%H%M)
eng/ios/build-game-package.sh artifacts/ios/game-package
eng/ios/run-probe.sh artifacts/ios/game-app --app game
```

- **合格**：`PROBE PASS` と `PROBE back:`。メモリが、Mac での変化（437 → 333 MB）と同じ向きに減っている。

## うまくいかない時

| 出た物 | 意味と対処 |
|---|---|
| `IOS_XCODE_VERSION` | Xcode の版が違う。無理に変えず、版を記録して相談する |
| `IOS_WORKLOAD_MISSING` | `eng/ios/setup.sh` を行う |
| `NATIVE_LOCK_MISSING`、NU1004 | package の lock が合わない。**`--update-lock` は付けず**、error を記録する。統合での漏れの可能性がある |
| `IOS_DEVICE` | iPhone が見つからないか複数ある。`xcrun devicectl list devices` で確かめ、`--device <名前>` を付ける |
| 署名の error | 証明書か profile の期限切れの可能性。Xcode で確かめる |
| `WEBGL2_SHADER_NOT_PACKAGED` | まとめる時に使われなかった材質がある。出た名前を記録する |
| 絵がおかしい、または遅い（iPhone） | まず記録だけする。原因の切り分けは後で行う |

直さずに、まず記録する。確認の途中で engine のコードを変えると、何を確かめたのかが分からなくなるため。

## 結果の書き方

`plans/engine-mac-port-progress.md`（Mac）と `plans/engine-ios-port-progress.md`（iPhone）の末尾に、次の表を足す。`artifacts/` は git の対象外なので、数字は文書に書く。

```
## 2026-12-__：統合後の確認（engine の commit：________）

機種、OS：
| 手順 | 結果（合格・不合格・未実施） | 数字や気づいた点 |
|---|---|---|
| 1 きつねの森をまとめる | | |
| 1 js-character をまとめる | | |
| 2 Mac の窓 | | コマの間隔 中央値／p99： |
| 3 iPhone の自動の検査 | | |
| 3 iPhone の 10 分 | | 中央値、20 ms 超、メモリ、主スレッド（前半／後半）： |
| 3 iPhone を指で操作 | | |
| 4 C# のゲーム（任意） | | メモリ： |
```

行わなかった手順は「未実施」と書き、合格に数えない。

## 終わったら

```bash
git switch -
```

`git switch -` で元の branch に戻る。結果の文書は、その前に branch を作って commit する。push と `engine` への統合は、結果を見てから決める。

## 今回の対象外

- C# 版の `game-three`：Mac では Windows だけを受け付ける検査で止まる、という記録がある。確認ではなく対応の作業が要る。
- 魚群ゲーム：写しが作業した Mac の `artifacts/ios/fish` にだけある。統合後の確認をするなら、手順 3 が合格してから別に行う。
- Mac と iPhone のゲームパッド、iPhone の `localStorage`、TestFlight での配布。
- Android、Quest、Linux。
