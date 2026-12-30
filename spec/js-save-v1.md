# セーブ（three.js のゲーム・v1）

`js/engine/save.js` の `Save`。使い方は `docs/js-backend.md` の "A saved game"。中身は `localStorage` に置く。iPhone の `localStorage` も同じ回に加えた（`JsScreenGameOptions.StorageFolder`）。

## 決めたこと

- ゲームが持っている物をそのまま `keep` に渡す。保存用の形へ移し替える code は書かせない。読む時は、画面にいる元の object へ戻す（他の所が覚えている参照が生きたまま）。
- 「元の場所」：`keep` した時に、どの場所にどの object があったかを覚える。保存の時、同じ場所に同じ object があれば中身だけ、場所が変わっていれば元の場所、後から来た物なら「新しい」と書く。
  - 読む時、「新しい」平らな物は作り直し、元からの物には書き込む。これで、定数の表を指す `player.weapon = ITEMS.bow` を読んでも、表の中身を書き換えない。
- 1 つの object は 1 か所だけが中身を持ち、他はそこを指す。持つ所は、`keep` した物そのもの、元の場所、`make` のある一覧の要素、最初に見つかった所の順。輪になったら、外から指す所で開く。
- 増減する物は `make` と `drop`。全部を捨てて全部を作る。差分は取らない。
- 作り直せない物は `null` にして名前を出し、残りは必ず保存し、必ず読む。止めると、倒した敵を指しているだけでセーブできなくなるため（でたらめな状態の確認で見つかった）。
- 読むのに失敗したら、読む前の状態へ戻して false。書くのに失敗したら、前のスロットはそのまま。
- 読めないスロットの上に書く時は、中身を `<鍵>.aside` に移す（1 つだけ）。
- 項目の過不足：セーブに無い項目は、`keep` した時にあったものはその時の値、無かったものは消す。保存の前にゲームが消した項目は「消えた」と書く。`make` が返した物の項目だけは、セーブに無くても残す（消えた印も付けない）。

## 形

`localStorage[ゲーム名/save/スロット]` ＝ 見出しの JSON 1 行（`save`＝形の版、`version`、`at`、`size`、`info`）＋改行＋本文の JSON（`{名前: 値}`）。一覧は見出しだけを読む。
JSON に無い物は `{"$": 種類, ...}`：`object`・`body`・`class`・`own`（`toJSON`／`fromJSON`）・`map`・`set`・`list`・`plain`・`date`・`typed`・`undefined`・`number`・`bigint`・`Vector3` など・`table`・`ref`（`$id` を指す）・`gone`・`part`。
印は `$id`・`$new`・`$at`（`[名前, 元の場所]`）。

## 無いもの

- 材質・光の強さ・`InstancedMesh` の個々・動きの途中・音の途中。値として `keep` すれば残る。
- `localStorage` を超える大きさ（`indexedDB` は無い）、端末の間の移動、暗号化。セーブの中身は書き換えられる。
- 物理の内部（接触の続き）。体の位置と速さは戻るが、その後の動きは少し違うことがある。

## 確認

- `node eng/verify-js-save.mjs`（数秒）：各種の値、増減、定数、class、cannon-es の形、古い版、壊れたスロット、容量、読む途中の失敗、エンジンの部品、でたらめに組んだ状態 3,000 通り（往復して同じ形）。開発の時は別の乱数で 20 万通り、食い違い 0。
- `node eng/verify-js-network-apple.mjs`：iPhone・Mac の host で保存し、2 回目の起動で読む（Windows では V8 が代わり。実機は未確認）。
- 見本の頁 `src/Samples.ThreeJs/js/pages/savegame`：exe（SoftStep の球 6 個つき）と Chrome で、保存した時と、起動し直して読んだ時の状態の hash が一致。絵の違いは 1 画素で、描く順番（material の番号）を揃えると 0。
未登録分を待つ途中の write でも、登録済みの値の変更と、未解決で null のままの参照を元の番号で保存する。
