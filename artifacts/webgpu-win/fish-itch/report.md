# ReefSchool の itch.io 向け静的書き出し

2026-12-21、Windows、`codex/webgpu-fish-itch`。[作り直しと利用手順](README.md)／[書き出し](export.mjs)／[検査](check.mjs)

**特別なヘッダーなしで、直配信と別オリジンの iframe の両方が動いた。** 自動選択は GPU、JS 指定と WebGPU なしの模擬は JS になった。SharedArrayBuffer 用の指定ヘッダーを付けた iframe は同一オリジンで成功した。親子を別ポートにすると Chrome が文書を拒否した。実際の itch.io へのアップロードと動作は未確認。

## 書き出したもの

`out/ReefSchool/` と `out/ReefSchool.zip` を作成した。ZIP の先頭は直下の `index.html`。全 28 ファイルについて ZIP を展開したストリームと静的フォルダの SHA-256 が一致した。ZIP の SHA-256 は `2c9c7427f81a3a4dc623c3a1ed3f02edc480c4457f8120ed01f3c25ef5d721b6`。再作成時には格納時刻により変わり得る。

|対象|非圧縮（バイト）|gzip（バイト）|
|---|---:|---:|
|28 ファイル合計|27,653,569|26,160,777|
|最大の `assets/ground/rocks_ground_02_nor_gl_2k.jpg`|5,387,529|5,381,986|

ZIP は 26,171,551 バイト。gzip は Node.js の `gzipSync` を各ファイルに適用して合算した参考値。最大ファイルは両列で同じ。詳細は再生成される `out/sizes.json` に記録する。**itch.io の HTML5 のファイル数、合計容量、単一ファイルなどの上限は未確認**。手元に出典がなく、外部へ照会していない。

## 書き出し時の変更

|出力ファイル|変更箇所と理由|
|---|---|
|`index.html`|head に空のアイコンを明示し、ルートへの自動要求を防いだ。末尾の起動タグをローカルの three.js r174 を指す相対 import map と `./page.js` に置き換え、方式を選んでからゲームを開始する。|
|`school.js`、`world.js`|前回の `bind` で末尾にそれぞれ `ROCK_TOPS`、`grid` の export を追加。GPU 初期化で同じ岩と地形を読む。|
|`index.js`|先頭で `window.reefSchool` を参照。`simulate` と呼び出し元を非同期化し、初期 180 回は GPU の `small.write` 後に毎回読み戻しを待つ。通常は描画ループを `frame` で包み、前回の完了を待って今回を提出し、1 tick 前の結果で描画する。処理中の再入を防ぎ、描画完了ごとに tick を記録する。|
|`page.js`|[雛形](page.js)に前回の `fish-compute/site/main.mjs` の 2 群の順序検査と `step`・`deposit`・`write` の差し替え部分を挿入。GPU 初期化成功時だけ適用。JS 選択時は元のメソッドを使う。画面右上、コンソール、`window.reefSchool` に方式と JS の理由を出し、`ui=0` で画面上の案内を隠す。|
|`gpu/device.js`|前回の `gpu/device.mjs` の import 2 か所を親ディレクトリ相対にし、WGSL をモジュール基準で取得。静的配信で JavaScript として扱えるよう拡張子を .js に統一。GPU タイムスタンプは要求しない。|
|そのほか|ゲームの JS は相対 import をたどり、改行を LF に統一。海底の JPEG 7 枚、前回の `school.wgsl`、three.js の module と core、両 LICENSE はそのまま格納。ゲームの MIT LICENSE は写しにないため `fish/game/SOURCE.txt` 記載のローカル原本から取得。写しの 65 ファイルは同一覧の SHA-256 と一致。|

CDN、three.js の examples、計測専用ページは含めていない。[前回の計測](../fish-compute/report.md)で単一スレッドの wasm は JS と同程度の時間だったため、容量を増やす wasm と verify も省いた。描画は WebGL2、WebGPU は魚群の計算に使う。

## 自動検査

[最終実行のログ](check-03/run.log)。Chrome 158.0.8127.109、headless、`--enable-unsafe-webgpu`、NVIDIA Lovelace、フォールバックアダプターではない。共有 GPU ロック下で実行し Chrome を終了した。通信はローカルのみ。ゲームは `/games/reef/` 以下で、書き出したファイルのバイト列を変えずに配信した。

- `plain` は Content-Type のみを指定して直接表示。
- `itch-sab` は親に COOP same-origin と COEP credentialless、同一オリジンの子に COEP require-corp を指定。子で `crossOriginIsolated=true` を確認。
- `itch-plain` は親子を別ポートにして COOP・COEP なし。直配信と同様に `crossOriginIsolated=false`。

[check-03](check-03/) の全 9 条件で **664 tick、例外 0、console error 0、404 0**。HTTP エラーと通信失敗も 0。表の条件から JSON を開ける。同名の .log と 1280×720 の .png が各 1 件ある。JS 指定では「URL で JS を指定」、GPU なしでは「Error: navigator.gpu がありません」を表示し、コンソールと公開状態の一致も検査した。

|配信|条件|結果|画素平均|分散|処理 ms 中央 / p95|間隔 ms 中央 / p95|スキップ|
|---|---|---|---:|---:|---:|---:|---:|
|plain|[自動](check-03/plain-auto.json)|GPU 成功|80.939|296.432|0.900 / 8.800|16.700 / 16.900|9|
|plain|[JS 指定](check-03/plain-js.json)|JS 成功|80.846|293.515|5.900 / 6.500|16.700 / 16.900|0|
|plain|[GPU なし](check-03/plain-missing.json)|JS 成功|80.953|296.130|5.900 / 6.500|16.700 / 16.900|0|
|itch-sab|[自動](check-03/itch-sab-auto.json)|GPU 成功|81.405|289.575|1.110 / 18.920|16.670 / 33.325|45|
|itch-sab|[JS 指定](check-03/itch-sab-js.json)|JS 成功|80.831|291.727|5.860 / 6.330|16.660 / 16.850|0|
|itch-sab|[GPU なし](check-03/itch-sab-missing.json)|JS 成功|81.004|294.896|5.842 / 6.370|16.668 / 16.815|0|
|itch-plain|[自動](check-03/itch-plain-auto.json)|GPU 成功|80.956|295.892|0.700 / 4.000|16.700 / 16.800|0|
|itch-plain|[JS 指定](check-03/itch-plain-js.json)|JS 成功|80.894|295.027|5.900 / 6.500|16.700 / 16.900|0|
|itch-plain|[GPU なし](check-03/itch-plain-missing.json)|JS 成功|80.834|290.367|5.900 / 6.500|16.700 / 16.900|0|

初期 180 tick と表示開始後 64 フレームを除いた 600 件を集計。処理は前回の GPU 待ちを含むフレーム開始から描画呼び出し終了まで、間隔は処理を開始した時刻の差。スキップは起動後の処理中に重なった描画要求の累計。時間は参考値で、特に itch-sab の GPU は間隔の p95 が約 33 ms だった。画素は描画直後の canvas 全域から UI を除いて採取。8 ビット RGB の加重平均 0.2126R + 0.7152G + 0.0722B の平均が 1 超 254 未満、母分散が 1 超を合格とした。

## 失敗の記録と未確認事項

- [check-01](check-01/run.log) は 3/9 成功。直配信は 3 件とも body 内のアイコン宣言で `/favicon.ico` が 404 になり、console error も 1 件ずつ発生した。宣言を head 内に移し、サーバーでの特例やエラー除外なしで解消した。別ポートの itch-plain は 3 件成功、別ポートの itch-sab は 3 件とも起動前に拒否された。
- [check-02](check-02/itch-sab-auto.log) で別ポートの itch-sab だけ 3 件再現。Chrome の拒否理由は `CorpNotSameOriginAfterDefaultedToSameOriginByCoep`。指定のヘッダーのみでは別オリジンの文書を読み込めなかった。check-03 では itch-sab の親子を同一ポートに配置し、ヘッダーと合格条件を維持した。別オリジンの itch-sab は未解決。起動できなかった回も JSON・ログ・画面を保存した。
- Windows での powerPreference 無視、初回のシェーダー微分の警告はログに残した。WebGPU なしは `navigator.gpu` を隠した模擬。実際の非対応端末、他ブラウザ、実サイトの配信設定、表示品質、長時間の性能、実行中のデバイス喪失からの復旧は未確認。

## Claude の確認（2026-12-21）

- `out/ReefSchool.zip` を新しいフォルダに展開し、Python の素の静的 server（`python -m http.server`、COOP／COEP なし）で `index.html` を開いた（Claude desktop の browser pane、Chromium 156）。
  - 右上に「GPU · WebGPU 計算（1 tick 遅れ）」と出て、自動で GPU が選ばれた。
  - 全 request が 200、console の error は 0。
  - 既定の視点で、群れ、小魚の帯、岩、海底の光の模様が描かれた。
- 別 origin の `itch-sab` が拒否された件：拒否の理由 `CorpNotSameOriginAfterDefaultedToSameOriginByCoep` は、子の文書に `Cross-Origin-Resource-Policy` が無いことによる。itch.io では、子の文書を配るのは itch.io 側なので、模擬の作りの問題と見る。この版は SharedArrayBuffer を使わないので、checkbox は入れなくてよい。実際の itch.io での動作は未確認。

## 視点の操作が効かない件の修正（2026-12-21）

- 利用者の報告：視点の切り替え（1〜5）と自由カメラ（0）が動かない。
- 原因：itch.io ではゲームが別 origin の iframe に入るので、絵を一度クリックするまで key が届かない。それを知らせる表示も、key を使わない操作も無かった。直接開いた場合は key で切り替わることを確かめた。
- 修正（`page.js`）：
  - 画面の左下に視点のボタン（1 default〜5 school、0 free camera）を置いた。ボタンは index.js と同じ keydown を送るので、iframe に focus が無くても切り替わる。
  - focus が無い間は「Click the picture to use the keys」と中央に出し、クリックで消える。
- `export.mjs`：zip を作る `tar.exe` を `%SystemRoot%\System32\tar.exe` に固定した。Git Bash の GNU tar が先に見つかると ZIP を作れず失敗していた。
- 確認（Claude desktop の browser pane）：別 port の親ページの iframe に入れて開いた。ボタン「2 hero」で主役の魚の視点に替わり、案内が消えた。「0 free camera」の後、S で後退、ドラッグで向きが変わった。
- 作り直した zip は 26,172,185 byte。自動検査（check.mjs の 9 条件）は再実行していない。

## キーの押しっぱなしと、固定視点のマウス操作（2026-12-21）

- 利用者の報告：自由カメラで W/A/S/D の移動が止まらなくなることがある。固定視点でもマウスで向きを変えたい。
- 原因の見立て：押したまま枠（itch.io や artifact の iframe）の外へ focus が移ると、keyup が届かず、押した印が残る。e.key で記録していたので、Shift などで keydown と keyup の名前が変わる場合も残りうる。ドラッグも、枠の外で離すと pointerup が届かず続いていた。
- 修正（`export.mjs` が index.js に入れる置換）：
  - キーは e.code（KeyW など）で記録する。focus が外れた時と、ページが隠れた時に、押した印を全部消す。
  - ドラッグは pointer を capture し、ボタンが離れていれば終える。
  - 固定視点（1〜5）でも、ドラッグで向きを回せる。各視点のカメラの動きはそのまま、回した分を足す。視点のキーやボタンを押すと元の向きに戻る。
- 確認（browser pane、素の server）：既定の視点でドラッグすると向きが変わった。自由カメラで W の keydown だけを送ると前へ進み、focus が外れる event の後は 3 秒止まったままだった。実際の S キーでは後ろへ動き、離すと止まった。console の error は 0。自動検査（check.mjs）は再実行していない。
- artifact を同じ内容で更新した（版 1797825220-5c29）。zip も作り直した。
