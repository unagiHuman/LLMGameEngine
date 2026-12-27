# 部品に分けたゲーム（`js-three-parts`）v1

2026-12-27。複数の agent で 1 本のゲームを作る[設計案](../plans/multi-agent-game-workflow-design.md)の段 A。使い方は `eng/binary-sdk/docs/js-parts.md`。

- **実物**：`src/Engine.Js.Game/js/parts.js`（`startParts`）、`tools/parts/parts.mjs`（境目の検査、Node、GPU 不要）、`assets/templates/js-three-parts`、`eng/binary-sdk/check-parts.ps1`（`engine parts`）。
- **表** `src/parts.json`：`uses`（使う部品）、`tells`（出す知らせ）、`gpuMs`・`cpuMs`（1 コマの持ち分）、`frameMs`（既定 16.6）。輪、同じ名前の知らせ、持ち分の超過は拒否。
- **約束** `contracts/<部品>.d.ts`：`export interface` 1 つ。`create()` が返す物は、約束と過不足なく一致する（`update`・`save`・`load`・`dispose` は別）。`index.js` と `fake.js` の両方を調べる。値の型は調べない。
- **連絡**：`uses` は約束の物だけを読み取り専用で見せ、`update` などは見せない。知らせは全部品の `update` の後にまとめて届き、その途中で出た知らせは次のコマに届く。
- **乱数**：部品の名前と `seed` から決まる。`seed` の既定は、遊ぶ時は毎回違い、`--capture`・`--self-test`・部品の試験では同じ。`Math.random` と実時間（`performance.now`・`Date.now`・`THREE.Clock`）は検査で拒否。
- **順番**：使われる部品が先に作られ、先に更新される。`dispose` は逆順。
- **部品の試験**：`?part=<部品>`。使う部品は `fake.js`。`check` の失敗は `console.error` になり、`--self-test` が落ちる。終わると `PARTS_TESTED <部品> checks=N wrong=N`。何も確かめない試験は失敗。
- **持ち場**：`--part X --base main` は、main から分かれた所以後の変更（未コミット・新しい file・改名も含む）が `src/parts/X/` の中だけかを git で調べる。
- **番号**：`PARTS_TABLE`・`FILE`・`IMPORT`・`USES`・`CONTRACT`・`EVENT`・`GLOBAL`・`RANDOM`・`TIME`・`OUTSIDE`・`GIT`・`BASE`・`NODE`・`CREATE`・`CHECK`。

試験は `eng/verify-js-parts.mjs`（約束破り 26 通り、git、実行時、部品の試験）。

## 調べないこと

同じ scene の物（霧、camera）を 2 つの部品が変えること、組み立てた文字列での `import()` や fetch、約束の値の型と意味、面白さ。`export function create` の中で別名に移した `uses`（`const u = uses`）は、実行時にだけ止まる。
