# ページの TypeScript（変換と型の検査）

2027-01-02・利用者の指示。

- **困っていた事**：Node は型を消すだけなので、`enum`・`namespace`・コンストラクターの `public x` で止まった。型の間違いは誰も見ていなかった。
- **変換**：`tools/typescript/erasable.mjs`。製品の中の写しだけを書き換える。行の数を変えないので、エラーの行は作者の行のまま。ゲームのフォルダーには書かない。製品に TypeScript 本体（9 MB）は入らない。対象がなければ道具を起動しない。
- **型の検査**：`tools/typescript/check.mjs`。`engine check` だけが行い、`JS_TYPE` で file・行・列を出す。ブラウザと three.js の型は `third_party/typescript-types`。エンジン独自の部品（`engine/*`）の型はまだ無く、何でも通る。
- **つないだ所**：Mac の build・dev・check・release、iPhone のまとめ、Windows の build・dev・check・view-model。
- **試験**：`node eng/verify-js-typescript.mjs`。
- **確認（2027-01-02、Mac）**：`d6fc41a8` から SDK を丸ごと作り、一連の試験 71 段階が合格。導入した SDK で、`enum`・`namespace`・`public x` を使うゲームの `check`（約 6 秒）、間違いの検出、`build`、Mac の `.app`、iPhone 用の `-CheckOnly` を確認。開発中の保存での再読み込みも確認（こちらは DLL の差し替え）。この Mac にある 3,000 個の `.ts` に変換をかけ、壊れた物は 0。本体の ZIP は 63.5 → 65.9 MB。
- longrun の検査も型を見る（古い SDK では飛ばす）。
- **未確認**：Windows（書いただけで、動かしていない）、iPhone の実機、`tsconfig.json` の `paths`。公開中の ZIP にはまだ入っていない。
- C# を足す仕組みは別の案：[ネイティブプラグイン](engine-native-plugin-proposal.md)。
