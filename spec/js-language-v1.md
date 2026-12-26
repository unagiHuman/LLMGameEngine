# js-three：多言語対応 v1

目的：普通の web の書き方のまま、どの言語でも Chrome と同じに見えること。その上に、文章の表と、はみ出しの検出を置く。

## 1. 表示（`ui.js`、`linebreak.js`、`HtmlTextRasterizer`）

- 折り返し：タイ語・ラオ語・クメール語・ビルマ語は `Intl.Segmenter` の語の切れ目で折る。
- 右から左：`dir`（`auto` を含む）と `direction` を継承する。flex・grid・表・箇条書き・絶対配置・`inline-start` などの論理方向を反転し、行の中は語ごとの向きの段で並べる。
- 字体：`lang` から簡体字・繁体字・韓国語の字体を選ぶ。入っていない PC では Yu Gothic UI を使う。
- セレクター `:lang()`、`:dir()`。ボタンの文字は折り返す。行より長い文字は、中央寄せでも行頭から始まる。
- `getComputedStyle` は Chrome と同じ形で返す。色は `rgb()`、大きさ・余白・位置は配置後の px、指定のない物は初期値。

## 2. 文章の表（`js/engine/language.js`）

- `new Language({en: {...}, ja: {...}}, {language, name, storage})`。言語は、指定 → `?lang=` → 保存した選択 → `navigator.languages` → 表の先頭の順に決める。文字の種類（`zh-TW` は `zh-Hant`）を推定して合わせる。
- `t(key, values)`：`{名前}` の差し込み、`Intl.PluralRules` による数の形、`Intl.NumberFormat` と `DateTimeFormat`。足りない文章は先頭の言語で補い、1 回だけ名指しする。
- `put`、`data-text`、`data-text-<属性>`、`fill`、`use`、`onChange`、`list`、`direction`、`check()`。
- `misfits()`：今の画面で、切れる・箱や窓からはみ出す・他の文字に重なる文字の一覧。1.5 px 以下は数えない。巻ける箱の中は対象外。

## 3. `engine languages`（`view-languages.ps1`）

ゲームを言語ごとに起動し、表の不足・はみ出し・絵を返す。本体側の合図は `?language-check=[押す要素]`。保存先は道具専用で、遊ぶ人の選択を変えない。最大 3 本を同時に動かす。

## 4. 確認

- `node eng/verify-js-language.mjs`：言語の選択、文章、数、切り替え、表の検査、語の切れ目。
- 見本 `src/Samples.ThreeJs/js/pages/languages`：7 言語。exe と Chrome で文章の和と検出結果を比べる。ドイツ語の設定画面には、わざと収まらないボタンを置いてある。

## 5. 限界

- 右から左で反転しない物：段組み、つまみ、`<select>`、文字の入力欄、巻き棒。
- Canvas 2D は `lang` で字体を選ばない。`font-style: italic` は自前の字体だけで効く。
- ビルマ語の折り返しは、試した 1 例で Chrome より 1 行少ない。
- C# 版（`Engine.Three`）の文字の折り返しは変えていない。
- Mac と iPhone の実機は未確認。
