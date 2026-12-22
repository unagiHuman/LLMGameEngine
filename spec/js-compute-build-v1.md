# TypeScript の計算を GPU の compute にする build（v1）

使い方と言語の範囲：[tools/compute/README.md](../tools/compute/README.md)。下で動く WebGL2 の拡張：[js-backend-browser-surface-v1.md](js-backend-browser-surface-v1.md) の `ENGINE_compute`。

## 目的

three.js のページはそのまま書き、計算の重い関数だけを `src/<name>.compute.ts` に TypeScript で書く。build のときに、エンジン用の
GLSL ES 3.10 とブラウザ用の WGSL へ変換する。作者は道具を呼ばず、生成物を持たない。

## 契約

- 入力は `src/**/*.compute.ts`、出力は製品の `src/**/*.compute.js`（`kernels.<関数名>` に GLSL・WGSL・配列と引数の表・元の関数）。
  game のフォルダーには書かない。source に同じ名前の `.compute.js` があれば `JS_COMPUTE_OUTPUT_EXISTS` で止める。
- 変換器（`tools/compute/{run,convert}.mjs` と TypeScript 5.7.3）は SDK だけにあり、製品には入らない。製品に `.compute.ts` も入らない。
- 変換は、できあがった製品自身が libnode で行う（`--compute-convert <game> --compute-tools <dir>`、window も GPU も作らない）。Node.js の
  導入を要求しない。`build-game.ps1` は製品の受領書（file 一覧）を作る前に行い、失敗したら製品を成立させない。
- 開発 session は、読み込みの前に同じ変換を行う。出力の先頭行に入力の hash と変換器の版を書き、同じなら変換しない。変換できない時は
  再読み込みの失敗として扱い、前のページを保つ。
- 変換できない書き方は、黙って違う意味にせず `src/<file>:<行>: JS_COMPUTE_CONVERT: 何が. どう書くか` で止める。
- ページ側の `engine/compute` は一つの file（`js/engine/compute.js`）で、エンジンでは module hook、ブラウザでは import map で解く。
  片方だけで動く使い方（書く buffer を別の引数にも渡す、件数の上限超え、引数の不足）は両方で止める。
- `publish-js-web.ps1` は、製品の `src/`・`node_modules/`・`engine/compute.js` から相対 path だけの静的なフォルダーを作る。

## 黙って違う所（説明書に載せる）

配列の範囲外、同じ要素への同時の書き込み、同じ呼び出しの中で他の反復が書く要素の読み取り、GPU ごとの浮動小数の最後の桁。

## 範囲外

複数 file にまたがる kernel、2D／3D の dispatch、workgroup の共有 memory、texture の読み書き、整数以外の atomic、WebGL2 だけのブラウザ、
C#（Engine.Three）からの利用。
